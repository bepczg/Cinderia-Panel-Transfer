using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Mirror;
using Rogue;
using Rogue.Units;
using Steamworks;
using UnityEngine;

namespace CinderiaWalletTransfer
{
    internal sealed class SteamTransfer : IDisposable
    {
        private const int Channel = 176;
        private static readonly PropertyInfo RoomSnapshot = typeof(GameNetworkState).GetProperty("Network房间会话快照");
        private static readonly FieldInfo RoomId = RoomSnapshot == null ? null : RoomSnapshot.PropertyType.GetField("房间Id");
        private const BindingFlags LobbyFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly PropertyInfo GuestLobby = FindLobby("本机作为队友所在大厅Id") ?? FindLobby("反馈用当前大厅号");

        private static PropertyInfo FindLobby(string name)
        {
            var property = typeof(SteamLobbyCoordinator).GetProperty(name, LobbyFlags);
            return property != null && property.PropertyType == typeof(ulong) && property.GetGetMethod(true) != null
                ? property : null;
        }

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("联机转账", typeof(GameNetworkState), "Network房间会话快照", RoomSnapshot)
                & check.Require("联机转账", RoomSnapshot == null ? "房间会话快照" : RoomSnapshot.PropertyType.Name, "房间Id", RoomId != null)
                & check.Require("联机转账", typeof(SteamLobbyCoordinator), "本机作为队友所在大厅Id / 反馈用当前大厅号", GuestLobby)
                & LocalWallet.CheckMembers(check);
        }

        private readonly IntPtr[] buffer = new IntPtr[8];
        private readonly LocalWallet wallet;
        private readonly TransferHandshake handshake = new TransferHandshake();
        private readonly Action<string> log;
        private GameNetworkState network;
        private uint netId;
        private ulong localToken;
        private ulong localSteamId, peerSteamId;
        private uint peerNetId;
        private float discoverAt, nextHello;
        private EResult sendResult = EResult.k_EResultOK;
        private string lastConnection;
        private Callback<SteamNetworkingMessagesSessionRequest_t> requests;
        private TransferSession session;

        internal bool Available { get { return wallet.Available && peerSteamId != 0 && handshake.PeerToken != 0 && Room > 0 && session != null; } }
        internal bool Pending { get { return session != null && session.Pending; } }
        internal int Room { get; private set; }
        private string ConnectionStatus
        {
            get
            {
                if (Available)
                    return "已连接队友";
                if (peerSteamId != 0)
                    return "已识别同房队友，等待插件握手";
                return "等待识别同房队友";
            }
        }
        internal uint PeerNetId { get { return peerNetId; } }
        internal event Action<Transfer, bool> Settled;
        internal event Action Failed;
        private readonly Func<Currency, bool> canSend;
        private readonly Func<Currency, bool> canReceive;

        internal SteamTransfer(Action<Exception> report, Func<Currency, bool> canSend, Func<Currency, bool> canReceive, Action<string> log)
        {
            wallet = new LocalWallet(report);
            this.canSend = canSend;
            this.canReceive = canReceive;
            this.log = log;
        }

        internal bool Begin(Currency currency, int amount)
        {
            if (!Available)
            {
                log("发送端未发出请求：" + (wallet.Available ? ConnectionStatus : "原版余额不可用"));
                return false;
            }
            return session.Begin(peerSteamId, Room, currency, amount, Time.realtimeSinceStartup);
        }

        internal void Update()
        {
            float now = Time.realtimeSinceStartup;
            wallet.Character = null;
            Room = 0;
            if (SteamManager.Initialized && RoomId != null && NetworkClient.ready && Game.Inst && Game.局内)
            {
                var state = GameNetworkState.Inst;
                var player = Game.Inst.Character;
                if (state && player && player.netId != 0)
                {
                    if (state != network || player.netId != netId)
                        Start(state, player.netId);
                    wallet.Character = player;
                    Room = (int)RoomId.GetValue(RoomSnapshot.GetValue(network, null));
                    if (now >= discoverAt)
                    {
                        FindPeer();
                        discoverAt = now + 0.35f;
                    }
                    Pump(now);
                    if (peerSteamId != 0 && handshake.PeerToken == 0 && now >= nextHello)
                    {
                        SendBytes(TransferHandshake.Encode(netId, localToken, 0));
                        nextHello = now + 0.75f;
                    }
                    session.Update(now, handshake.PeerToken == 0 ? 0 : peerSteamId, Room);
                    WriteConnection();
                    return;
                }
            }
            if (session != null)
                session.Update(now, 0, 0);
            SetPeer(0, 0);
            discoverAt = 0;
        }

        private void Start(GameNetworkState state, uint player)
        {
            network = state;
            netId = player;
            localSteamId = SteamUser.GetSteamID().m_SteamID;
            localToken = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            if (localToken == 0)
                localToken = 1;
            SetPeer(0, 0);
            discoverAt = nextHello = 0f;
            lastConnection = null;
            session = new TransferSession(wallet, Send, canSend, (transfer, gain) =>
            {
                if (Settled != null)
                    Settled(transfer, gain);
            }, canReceive, () =>
            {
                if (Failed != null)
                    Failed();
            }, log);
            if (requests == null)
                requests = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(Accept);
        }

        private void FindPeer()
        {
            ulong foundSteam = 0;
            uint foundNetId = 0;
            for (int i = 0; i < network.玩家netId列表.Count; i++)
            {
                uint otherNetId = network.玩家netId列表[i];
                if (otherNetId == netId || otherNetId == 0)
                    continue;
                if (foundNetId != 0)
                {
                    SetPeer(0, 0);
                    return;
                }
                foundNetId = otherNetId;
                if (i < network.玩家SteamId列表.Count)
                    foundSteam = network.玩家SteamId列表[i];
            }
            // The stock roster can leave the host's Steam ID empty on the guest.
            // Only pair the native lobby owner with a single active remote slot.
            if (foundNetId != 0 && foundSteam == 0 && !NetworkServer.active && GuestLobby != null)
            {
                var lobby = (ulong)GuestLobby.GetValue(null, null);
                if (lobby != 0)
                {
                    foundSteam = SteamMatchmaking.GetLobbyOwner(new CSteamID(lobby)).m_SteamID;
                    if (foundSteam != 0 && foundSteam != localSteamId && peerSteamId != foundSteam)
                        log("原版名单缺少房主 Steam 身份，已从当前组队大厅补全");
                }
            }
            SetPeer(foundSteam == localSteamId ? 0 : foundSteam, foundNetId);
        }

        private void SetPeer(ulong steamId, uint playerId)
        {
            if (peerSteamId == steamId && peerNetId == playerId)
                return;
            peerSteamId = steamId;
            peerNetId = playerId;
            handshake.Reset();
            nextHello = 0;
        }

        private void WriteConnection()
        {
            if (ConnectionStatus != lastConnection && Room > 0)
            {
                lastConnection = ConnectionStatus;
                log("转账连接：" + lastConnection);
            }
        }

        private void Accept(SteamNetworkingMessagesSessionRequest_t request)
        {
            var from = request.m_identityRemote;
            if (peerSteamId != 0 && from.GetSteamID64() == peerSteamId && NetworkClient.ready)
                SteamNetworkingMessages.AcceptSessionWithUser(ref from);
        }

        private void Pump(float now)
        {
            int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, buffer, buffer.Length);
            for (int i = 0; i < count; i++)
            {
                IntPtr pointer = buffer[i];
                try
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(pointer);
                    if (peerSteamId == 0 || message.m_identityPeer.GetSteamID64() != peerSteamId
                        || (message.m_cbSize != Packet.Size && message.m_cbSize != TransferHandshake.Size))
                        continue;
                    var bytes = new byte[message.m_cbSize];
                    Marshal.Copy(message.m_pData, bytes, 0, bytes.Length);
                    if (bytes.Length == TransferHandshake.Size)
                    {
                        ulong reply = handshake.Receive(bytes, peerNetId, localToken);
                        if (reply != 0)
                            SendBytes(TransferHandshake.Encode(netId, localToken, reply));
                        continue;
                    }
                    Packet packet;
                    if (Packet.Decode(bytes, handshake.PeerToken, localToken, out packet))
                        session.Receive(peerSteamId, packet, Room, now);
                }
                finally { SteamNetworkingMessage_t.Release(pointer); }
            }
        }

        private void Send(ulong steamId, Packet packet)
        {
            if (steamId == 0 || steamId != peerSteamId || handshake.PeerToken == 0)
                return;
            packet.From = localToken;
            packet.To = handshake.PeerToken;
            SendBytes(packet.Encode());
        }

        private void SendBytes(byte[] bytes)
        {
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var identity = new SteamNetworkingIdentity();
                identity.SetSteamID64(peerSteamId);
                var result = SteamNetworkingMessages.SendMessageToUser(ref identity, pin.AddrOfPinnedObject(), (uint)bytes.Length,
                    Constants.k_nSteamNetworkingSend_ReliableNoNagle | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, Channel);
                if (result != sendResult && result != EResult.k_EResultOK)
                    log("转账 Steam 发送结果：" + result);
                sendResult = result;
            }
            finally { pin.Free(); }
        }

        public void Dispose()
        {
            if (requests != null)
                requests.Dispose();
        }
    }

    internal sealed class LocalWallet : IWallet
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo Money = typeof(Character).GetField("_money", Instance);
        private static readonly PropertyInfo Cap = typeof(Character).GetProperty("金币上限", Instance);
        private static readonly MethodInfo Publish = typeof(Character).GetMethod("上报玩家当前信息快照", Instance);
        private static readonly FieldInfo Interaction = typeof(I可交互).GetField("锁",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo Downed = typeof(Character).GetProperty("联机倒地中", Instance);
        internal static bool CheckMembers(CinderiaCompatibility.CompatibilityNotice check)
        {
            const string feature = "联机转账";
            return check.Require(feature, typeof(Character), "_money", Money)
                & check.Require(feature, typeof(Character), "金币上限", Cap)
                & check.Require(feature, typeof(Character), "上报玩家当前信息快照", Publish)
                & check.Require(feature, typeof(I可交互), "锁", Interaction)
                & check.Require(feature, typeof(Character), "联机倒地中", Downed);
        }

        private readonly Action<Exception> report;
        internal Character Character;
        internal bool Available
        {
            get { return Money != null && Cap != null && Publish != null && Interaction != null && Downed != null && Character; }
        }

        internal LocalWallet(Action<Exception> report) { this.report = report; }

        public Refusal Check(Currency currency, int delta, bool idle)
        {
            if (!Available)
                return Refusal.Room;
            if (idle && ((bool)Interaction.GetValue(null) || (bool)Downed.GetValue(Character, null)))
                return Refusal.Busy;
            long value = (currency == Currency.Coins ? Character.Money : Character.碎片) + (long)delta;
            int maximum = currency == Currency.Coins ? (int)Cap.GetValue(Character, null) : int.MaxValue;
            return value < 0 ? Refusal.Funds : (delta > 0 && value > maximum ? Refusal.Capacity : Refusal.None);
        }

        public Refusal Change(Currency currency, int delta, bool idle)
        {
            var refusal = Check(currency, delta, idle);
            if (refusal != Refusal.None)
                return refusal;
            // Gifts move spendable coins without invoking the native pickup or Piggy Bank gain.
            if (currency == Currency.Coins)
                Money.SetValue(Character, Character.Money + delta);
            else
                Character.碎片 += delta;
            try
            {
                if (NetworkClient.ready)
                    Publish.Invoke(Character, null);
            }
            catch (Exception error) { report(error); }
            return Refusal.None;
        }
    }
}
