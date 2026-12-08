using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Mirror;
using Rogue;
using Rogue.Units;
using Sirenix.Serialization;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class HostWalletFeed
    {
        private const float RefreshInterval = 1f;
        private const int MaxDecodedBytes = 16 * 1024 * 1024;
        private static readonly Type SaveType = typeof(联机存档管理器).Assembly.GetType("Rogue.联机存档条目");
        private static readonly MethodInfo GetAcceptedSave = SaveType == null ? null :
            typeof(联机存档管理器).GetMethod("Host尝试获取", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(int), SaveType.MakeByRefType() }, null);
        private static readonly FieldInfo SavedSlot = SaveType == null ? null : SaveType.GetField("槽位");
        private static readonly FieldInfo SavedNetId = SaveType == null ? null : SaveType.GetField("上交时NetId");
        private static readonly FieldInfo SavedMarker = SaveType == null ? null : SaveType.GetField("标记");
        private static readonly FieldInfo SavedBytes = SaveType == null ? null : SaveType.GetField("压缩数据");
        private static readonly PropertyInfo RoomState = typeof(GameNetworkState).GetProperty("Network房间会话快照");
        private static readonly FieldInfo RoomId = RoomState == null ? null : RoomState.PropertyType.GetField("房间Id");
        internal bool Available = true;
        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            const string feature = "房主补发结算余额";
            return check.Require(feature, "Rogue.联机存档条目", "(类型)", SaveType != null)
                & check.Require(feature, typeof(联机存档管理器), "Host尝试获取", GetAcceptedSave)
                & check.Require(feature, "联机存档条目", "槽位", SavedSlot != null)
                & check.Require(feature, "联机存档条目", "上交时NetId", SavedNetId != null)
                & check.Require(feature, "联机存档条目", "标记", SavedMarker != null)
                & check.Require(feature, "联机存档条目", "压缩数据", SavedBytes != null)
                & check.Require(feature, typeof(GameNetworkState), "Network房间会话快照", RoomState)
                & check.Require(feature, RoomState == null ? "房间会话快照" : RoomState.PropertyType.Name, "房间Id", RoomId != null);
        }

        private readonly Dictionary<uint, int> observed = new Dictionary<uint, int>();
        private Dictionary<NetworkConnectionToClient, NetworkIdentity> previousObservers = new Dictionary<NetworkConnectionToClient, NetworkIdentity>();
        private Dictionary<NetworkConnectionToClient, NetworkIdentity> currentObservers = new Dictionary<NetworkConnectionToClient, NetworkIdentity>();
        private GameNetworkState owner;
        private int room;
        private float nextRefresh;

        internal void Refresh(GameNetworkState network, Character local, uint localId, List<玩家当前信息快照> players)
        {
            if (!Available || !NetworkServer.active || RoomId == null)
            {
                Reset();
                return;
            }
            int currentRoom = (int)RoomId.GetValue(RoomState.GetValue(network, null));
            if (currentRoom <= 0)
            {
                Reset();
                return;
            }
            if (owner != network || room != currentRoom)
            {
                Reset();
                owner = network;
                room = currentRoom;
            }
            float now = Time.realtimeSinceStartup;
            if (now < nextRefresh)
                return;
            nextRefresh = now + RefreshInterval;

            // The native RPC only reaches ready observers. A reconnect needs the same balances once again.
            var identity = network.netIdentity;
            bool replay = ObserveReadyPlayers(identity == null ? null : identity.observers.Values);
            int localIndex = -1;
            for (int i = 0; i < players.Count; i++)
            {
                var info = players[i];
                WalletAmounts amounts;
                bool changed = false;
                if (info.netId == localId)
                {
                    localIndex = i;
                    if (local && local.netId == localId)
                        changed = ApplyBalance(ref info, new WalletAmounts(local.Money, local.碎片));
                }
                else if (TryTakeAcceptedBalance(info.netId, network.玩家netId列表.IndexOf(info.netId), currentRoom, out amounts))
                    changed = ApplyBalance(ref info, amounts);

                if (changed || replay)
                {
                    // Use the game's existing player-info broadcast and preserve its other fields.
                    network.Host记录玩家当前信息(info);
                    players[i] = info;
                }
            }
            if (localIndex < 0 && local && localId != 0 && local.netId == localId)
            {
                var info = GameNetworkState.创建玩家当前信息快照(local);
                network.Host记录玩家当前信息(info);
                players.Add(info);
            }
        }

        internal bool ObserveReadyPlayers(IEnumerable<NetworkConnectionToClient> observers)
        {
            bool hasNewPlayer = false;
            currentObservers.Clear();
            if (observers != null)
            {
                foreach (var connection in observers)
                {
                    var player = connection.identity;
                    if (!connection.isReady || !player || player.netId == 0)
                        continue;

                    currentObservers[connection] = player;
                    NetworkIdentity knownPlayer;
                    if (!previousObservers.TryGetValue(connection, out knownPlayer) || knownPlayer != player)
                        hasNewPlayer = true;
                }
            }
            var previous = previousObservers;
            previousObservers = currentObservers;
            currentObservers = previous;
            return hasNewPlayer;
        }

        internal static bool ApplyBalance(ref 玩家当前信息快照 info, WalletAmounts amounts)
        {
            if (info.钱 == amounts.Coins && info.道具碎片 == amounts.Fragments)
                return false;
            info.钱 = amounts.Coins;
            info.道具碎片 = amounts.Fragments;
            return true;
        }

        private bool TryTakeAcceptedBalance(uint netId, int slotIndex, int currentRoom, out WalletAmounts amounts)
        {
            amounts = default(WalletAmounts);
            if (GetAcceptedSave == null || SavedSlot == null || SavedNetId == null || SavedMarker == null || SavedBytes == null
                || slotIndex < 0 || netId == 0)
                return false;
            var args = new object[] { slotIndex, null };
            if (!(bool)GetAcceptedSave.Invoke(null, args))
                return false;
            var entry = args[1];
            if (entry == null)
                return false;
            var marker = (联机存档标记)SavedMarker.GetValue(entry);
            if (!MatchesOwner((uint)SavedNetId.GetValue(entry), (int)SavedSlot.GetValue(entry), marker, netId, slotIndex, currentRoom))
                return false;

            int previous;
            if (observed.TryGetValue(netId, out previous) && previous >= marker.序号)
                return false;
            observed[netId] = marker.序号;
            return TryReadBalance((byte[])SavedBytes.GetValue(entry), marker.原始字节数, out amounts);
        }

        private static bool MatchesOwner(uint savedNetId, int savedSlot, 联机存档标记 marker, uint netId, int slotIndex, int currentRoom)
        {
            return currentRoom > 0 && marker.序号 > 0 && savedNetId == netId && savedSlot == slotIndex
                && marker.房间Id == currentRoom && marker.格式版本 == 联机存档管理器.格式版本;
        }

        internal static bool TryReadBalance(byte[] compressed, int length, out WalletAmounts amounts)
        {
            amounts = default(WalletAmounts);
            if (compressed == null || length <= 0 || length > MaxDecodedBytes)
                return false;
            try
            {
                var bytes = new byte[length];
                using (var stream = new MemoryStream(compressed, false))
                using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
                {
                    int offset = 0;
                    while (offset < length)
                    {
                        int count = gzip.Read(bytes, offset, length - offset);
                        if (count == 0)
                            return false;
                        offset += count;
                    }
                    if (gzip.ReadByte() != -1)
                        return false;
                }
                return TryReadResourceFields(bytes, out amounts);
            }
            catch (InvalidDataException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static bool TryReadResourceFields(byte[] bytes, out WalletAmounts amounts)
        {
            amounts = default(WalletAmounts);
            using (var stream = new MemoryStream(bytes, false))
            using (var reader = new BinaryDataReader(stream, new DeserializationContext()))
            {
                // Inspect two primitive fields in the native binary format without restoring PlayerData.
                Type type;
                if (!reader.EnterNode(out type) || !EnterField(reader, "角色存档") || !EnterField(reader, "局内资源"))
                    return false;
                int coins = 0;
                int fragments = 0;
                bool gotCoins = false;
                bool gotFragments = false;
                string name;
                EntryType kind;
                while ((!gotCoins || !gotFragments) && IsField(kind = reader.PeekEntry(out name)))
                {
                    if (kind == EntryType.Integer && name == "money")
                        gotCoins = reader.ReadInt32(out coins);
                    else if (kind == EntryType.Integer && name == "碎片")
                        gotFragments = reader.ReadInt32(out fragments);
                    else
                        reader.SkipEntry();
                }
                if (!gotCoins || !gotFragments)
                    return false;
                amounts = new WalletAmounts(coins, fragments);
                return true;
            }
        }

        private static bool EnterField(BinaryDataReader reader, string field)
        {
            string name;
            EntryType kind;
            while (IsField(kind = reader.PeekEntry(out name)))
            {
                if (name == field)
                {
                    Type type;
                    return kind == EntryType.StartOfNode && reader.EnterNode(out type);
                }
                reader.SkipEntry();
            }
            return false;
        }

        private static bool IsField(EntryType kind)
        {
            return kind != EntryType.EndOfNode && kind != EntryType.EndOfArray && kind != EntryType.EndOfStream
                && kind != EntryType.Invalid;
        }

        internal void Reset()
        {
            owner = null;
            room = 0;
            nextRefresh = 0f;
            observed.Clear();
            previousObservers.Clear();
            currentObservers.Clear();
        }
    }
}
