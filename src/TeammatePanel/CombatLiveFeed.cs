using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Mirror;
using Rogue;
using Rogue.Skills;
using Rogue.Items;
using Steamworks;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class CombatLiveFeed : IDisposable
    {
        private const int Channel = 175;
        private const uint HeartbeatMagic = 0x31484C43;
        private const int HeartbeatLength = sizeof(uint) + sizeof(ulong) + sizeof(uint);
        private const float HelloInterval = 0.65f;
        private const float DiscoverInterval = 0.5f;
        private const float SampleInterval = 1f / 30f;
        private const float RegularInterval = 0.1f;
        private const float HeartbeatInterval = 0.75f;
        private const float StaleAfter = 2.5f;
        private static readonly BindingFlags HiddenMembers = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo CardUids = typeof(MagicCard_Manager).GetField("联机魔卡Uid表", HiddenMembers);
        private static readonly FieldInfo ShowCooldownIcon = typeof(MagicCard).GetField("显示冷却图标", HiddenMembers);
        private static readonly PropertyInfo LobbyId = typeof(SteamLobbyCoordinator).GetProperty("反馈用当前大厅号",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo CardUid = typeof(MagicCard_Manager).GetMethod("获取或分配联机魔卡Uid", HiddenMembers);
        private static readonly PropertyInfo RoomSnapshot = typeof(GameNetworkState).GetProperty("Network房间会话快照");
        private static readonly FieldInfo RoomId = RoomSnapshot == null ? null : RoomSnapshot.PropertyType.GetField("房间Id");
        private static CombatLiveFeed readyObserver;
        private static readonly MethodInfo HeadReady = AccessTools.Method(typeof(UI_主界面), "头顶技能亮一下", new[] { typeof(MagicCard) });
        private static readonly MethodInfo SkillTick = AccessTools.Method(typeof(Skill), "LogicUpdate", Type.EmptyTypes);

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            check.Require("Steam 大厅队友识别", typeof(SteamLobbyCoordinator), "反馈用当前大厅号", LobbyId);
            check.Require("联机房间动效", typeof(GameNetworkState), "Network房间会话快照", RoomSnapshot);
            check.Require("联机房间动效", RoomSnapshot == null ? "房间会话快照" : RoomSnapshot.PropertyType.Name, "房间Id", RoomId != null);
            return check.Require("队友实时构筑", typeof(MagicCard_Manager), "联机魔卡Uid表", CardUids)
                & check.Require("队友实时构筑", typeof(MagicCard_Manager), "获取或分配联机魔卡Uid", CardUid);
        }

        internal static bool CheckReadiness(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("魔卡与支援就绪提示", typeof(UI_主界面), "头顶技能亮一下", HeadReady)
                & check.Require("魔卡与支援就绪提示", typeof(Skill), "LogicUpdate", SkillTick)
                & check.Require("魔卡与支援就绪提示", typeof(MagicCard), "显示冷却图标", ShowCooldownIcon);
        }

        private readonly Dictionary<ulong, Peer> peers = new Dictionary<ulong, Peer>();
        private readonly List<ulong> departed = new List<ulong>();
        private readonly HashSet<ulong> present = new HashSet<ulong>();
        private readonly IntPtr[] received = new IntPtr[8];
        private readonly Action<string> report;
        private readonly LiveTimerSampler timers = new LiveTimerSampler();
        private readonly Dictionary<uint, EquipmentDisplay> observedEquipment = new Dictionary<uint, EquipmentDisplay>();
        private uint nextEquipmentSequence;
        private bool observedEquipmentInRoom;
        private int observedRoom;
        internal bool Available = true;
        internal uint DepartedPlayer { get; private set; }
        private Harmony readyHook;
        private CombatFrame sampled = new CombatFrame();
        private CombatFrame published = new CombatFrame();
        private Callback<SteamNetworkingMessagesSessionRequest_t> sessionRequests;
        private GameNetworkState network;
        private uint localId;
        private ulong localSteamId;
        private ulong sessionToken;
        private uint nextSequence;
        private uint nextReadySequence;
        private float nextDiscovery;
        private float nextSample;
        private float nextSend;
        private float nextHeartbeat;
        private bool newPeer;
        private string reportedState;

        internal CombatLiveFeed() { }
        internal CombatLiveFeed(Action<string> report) { this.report = report; }

        internal void ObserveSkillReady()
        {
            var method = HeadReady;
            if (method == null)
                throw new MissingMethodException(typeof(UI_主界面).Name, "头顶技能亮一下");
            readyHook = new Harmony("cinderia.coop.teammate-panel.skill-ready");
            readyHook.Patch(method, postfix: new HarmonyMethod(typeof(CombatLiveFeed), "OnNativeSkillReady"));
            readyHook.Patch(SkillTick,
                prefix: new HarmonyMethod(typeof(CombatLiveFeed), "BeforeRecharge"),
                postfix: new HarmonyMethod(typeof(CombatLiveFeed), "AfterRecharge"));
            readyObserver = this;
        }

        private static void OnNativeSkillReady(UI_主界面 __instance, MagicCard __0)
        {
            var observer = readyObserver;
            if (observer == null || __instance != UI_主界面.Inst)
                return;
            try
            {
                if (CanRelayReady(__0) && __0.充能上限 <= 1)
                    observer.SendSkillReady(__0);
            }
            catch (Exception error)
            {
                if (observer.report != null)
                    observer.report("Could not notify the teammate of skill readiness: " + error.Message);
            }
        }

        private struct RechargeState
        {
            internal MagicCard Card;
            internal int CardCharges;
            internal int SkillCharges;
        }

        private static bool CanRelayReady(MagicCard card)
        {
            if (!card || card.data == null || card.index < 2 || card.index >= SkillDisplay.SlotCount
                || (card.data.kind != "技能" && card.data.kind != "求援"))
                return false;
            return ShowCooldownIcon != null && (bool)ShowCooldownIcon.GetValue(card)
                && card.cooldown > 0f && !float.IsInfinity(card.cooldown);
        }

        private static void BeforeRecharge(Skill __instance, out RechargeState __state)
        {
            __state = default(RechargeState);
            var observer = readyObserver;
            if (observer == null || observer.peers.Count == 0 || !Game.Inst || __instance.unit != Game.Inst.Character)
                return;
            __state = CaptureRecharge(__instance);
        }

        private static RechargeState CaptureRecharge(Skill skill)
        {
            var card = skill.magicCard;
            if (!card || card.index < 2 || skill.充能次数 >= skill.充能上限 || card.充能上限 <= 1 || !CanRelayReady(card))
                return default(RechargeState);
            return new RechargeState { Card = card, CardCharges = card.充能次数, SkillCharges = skill.充能次数 };
        }

        private static bool ChargeCompleted(Skill skill, RechargeState before)
        {
            return before.Card && skill.充能次数 > before.SkillCharges && before.Card.充能次数 > before.CardCharges;
        }

        private static void AfterRecharge(Skill __instance, RechargeState __state)
        {
            var observer = readyObserver;
            if (observer == null)
                return;
            try
            {
                if (ChargeCompleted(__instance, __state))
                    observer.SendSkillReady(__state.Card);
            }
            catch (Exception error)
            {
                if (observer.report != null)
                    observer.report("Could not notify the teammate of a completed charge: " + error.Message);
            }
        }

        private void SendSkillReady(MagicCard card)
        {
            if (network == null || network != GameNetworkState.Inst || !NetworkClient.active || !NetworkClient.ready
                || !Game.Inst || !Game.局内 || peers.Count == 0 || !card
                || card.index < 2 || card.index >= SkillDisplay.SlotCount)
                return;
            var player = Game.Inst.Character;
            var manager = MagicCard_Manager.Inst;
            if (!player || player.netId != localId || player.hp <= 0f || !manager
                || card.index >= manager.装备栏列表.Count || manager.装备栏列表[card.index] != card)
                return;
            int room = CurrentReadyRoom;
            var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
            if (room <= 0 || uids == null)
                return;
            uint uid = GetCardUid(manager, uids, card);
            if (uid == 0)
                return;
            var notice = new SkillReadyNotice { Sequence = ++nextReadySequence, Room = room, CardUid = uid, Slot = (byte)card.index };
            var bytes = notice.Encode(sessionToken);
            foreach (var peer in peers)
                if (peer.Value.Compatible)
                    SendPacket(peer.Key, bytes, false);
        }

        internal int CurrentReadyRoom
        {
            get { return network != null && RoomId != null ? (int)RoomId.GetValue(RoomSnapshot.GetValue(network, null)) : 0; }
        }

        internal CardRow TakeReadySkill(Teammate teammate, int room, float now)
        {
            List<CardRow> cards;
            if (!teammate.Cards.TryGetValue(CardCategory.Active, out cards))
                return null;
            foreach (var peer in peers.Values)
                if (peer.NetId == teammate.NetworkId)
                    return peer.TakeReadySkill(cards, room, now);
            return null;
        }

        internal void Update()
        {
            var identity = NetworkClient.localPlayer;
            var state = GameNetworkState.Inst;
            if (!Available || CardUids == null || !NetworkClient.active || !NetworkClient.ready
                || !identity || !state || !Game.Inst || !Game.局内 || !SteamManager.Initialized)
            {
                Reset();
                return;
            }
            var local = Game.Inst.Character;
            uint playerId = local && local.netId != 0 ? local.netId : identity.netId;
            if (playerId == 0)
                return;
            if (network != state || localId != playerId)
                Start(state, playerId);

            float now = Time.realtimeSinceStartup;
            if (now >= nextDiscovery)
            {
                DiscoverPeers();
                foreach (var entry in peers)
                    if (!entry.Value.Compatible && now >= entry.Value.NextHello)
                    {
                        SendPacket(entry.Key, CombatFrame.EncodeHello(localId, sessionToken, 0, CombatWire.Timers), true);
                        entry.Value.NextHello = now + HelloInterval;
                    }
                nextDiscovery = now + DiscoverInterval;
            }
            Receive(now);
            ReportConnection(now);
            if (peers.Count == 0 || now < nextSample)
                return;
            nextSample = now + SampleInterval;

            var manager = MagicCard_Manager.Inst;
            var hud = UI_主界面.Inst;
            sampled.Items.Clear();
            sampled.Passives.Clear();
            sampled.SuppressedCurses.Clear();
            timers.Begin();
            sampled.EnhancedEquipmentSlots = 0;
            Array.Clear(sampled.Skills, 0, sampled.Skills.Length);
            if (local && local.netId == localId && manager && HudLayout.BattleHudVisible(hud))
            {
                if (hud.m_左侧道具栏相关 != null && HudLayout.IsShown(hud.m_左侧道具栏相关.m_道具栏))
                    ReadEquipment(manager, hud.m_左侧道具栏相关, sampled);
                ReadPassives(manager, hud.m_左下符文槽, sampled.Passives);
#if !NO_SKILL_SYNC
                if (HudLayout.IsShown(hud.m_技能面板))
                    ReadSkills(manager, hud.m_技能面板, sampled.Skills, timers, now);
#endif
                var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
                if (uids != null && manager.侵蚀症状列表 != null)
                    foreach (var card in manager.侵蚀症状列表)
                    {
                        if (sampled.SuppressedCurses.Count >= CombatFrame.MaxItems)
                            break;
                        if (!card || !NativeCurseColumn.IsSuppressed(card))
                            continue;
                        uint uid = GetCardUid(manager, uids, card);
                        if (uid != 0) sampled.SuppressedCurses.Add(uid);
                    }
            }
            AnchorSenderTimers(now);
            timers.End();
            SendEquipmentTransitions();
            Publish(now);
        }

        private void AnchorSenderTimers(float now)
        {
            foreach (uint uid in new List<uint>(sampled.Items.Keys))
            {
                var next = sampled.Items[uid];
                next.Timer = timers.Track(uid, 0, LiveTimer.FromGauge(next.Cooldown, next.CooldownText), now);
                sampled.Items[uid] = next;
            }
            foreach (uint uid in new List<uint>(sampled.Passives.Keys))
            {
                var next = sampled.Passives[uid];
                next.Timer = timers.Track(uid, 1, LiveTimer.FromGauge(next.Mask, next.Text), now);
                sampled.Passives[uid] = next;
            }
        }

        internal void ApplySuppression(Teammate teammate)
        {
            List<CardRow> curses;
            if (!teammate.Cards.TryGetValue(CardCategory.Curse, out curses))
                return;
            CombatFrame frame = null;
            foreach (var peer in peers.Values)
                if (peer.NetId == teammate.NetworkId && peer.Frame != null && Time.realtimeSinceStartup - peer.ReceivedAt <= StaleAfter)
                    frame = peer.Frame;
            foreach (var card in curses)
                card.CurseSuppressed = frame != null && frame.SuppressedCurses.Contains(card.NetworkUid);
        }

        internal string Status(uint netId, bool awaitingNativeBuild)
        {
            if (!Available)
                return "";
            if (DepartedPlayer != 0 && DepartedPlayer == netId)
                return "队友已掉线";
            foreach (var peer in peers.Values)
            {
                if (peer.NetId != netId)
                    continue;
                if (peer.Token != 0 && !peer.Compatible)
                    return "双方插件版本不一致";
                if (peer.Frame != null)
                    return Time.realtimeSinceStartup - peer.ReceivedAt > StaleAfter ? "队友已掉线" : awaitingNativeBuild ? "队友加载中" : "";
                if (peer.Token == 0 && Time.realtimeSinceStartup - peer.DiscoveredAt >= 5f)
                    return "队友未安装插件";
                break;
            }
            return "队友加载中";
        }

        private void SendEquipmentTransitions()
        {
            int room = CurrentReadyRoom;
            bool sameRoom = observedEquipmentInRoom && room == observedRoom;
            foreach (var row in sampled.Items)
            {
                EquipmentDisplay previous;
                bool existed = observedEquipment.TryGetValue(row.Key, out previous);
                if (!sameRoom)
                    continue;
                var started = (row.Value.Indicators & ~previous.Indicators) & EquipmentDisplay.Animations;
                bool acquisition = (row.Value.Visuals & ~previous.Visuals & EquipmentVisuals.Acquisition) != 0;
                if ((!existed && !acquisition && (started & EquipmentIndicators.PickedUp) == 0) ||
                    (started == 0 && !acquisition))
                    continue;
                SendEquipmentNotice(row.Key, started, acquisition, null);
            }
            observedEquipment.Clear();
            foreach (var row in sampled.Items)
                observedEquipment.Add(row.Key, row.Value);
            observedRoom = room;
            observedEquipmentInRoom = true;
        }

        internal void SendEquipmentParticle(UI_左侧道具 slot, EquipmentEffectState effect)
        {
            var manager = MagicCard_Manager.Inst;
            var hud = UI_主界面.Inst;
            if (sessionToken == 0 || peers.Count == 0 || !manager || hud == null || hud.m_左侧道具栏相关 == null
                || manager.道具列表 == null || CardUids == null)
                return;
            int index = hud.m_左侧道具栏相关.所有背包.IndexOf(slot);
            if (index < 0)
                return;
            var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
            if (uids == null)
                return;
            foreach (var card in manager.道具列表)
                if (card && card.index == index)
                {
                    SendEquipmentNotice(GetCardUid(manager, uids, card), 0, false, new[] { effect });
                    return;
                }
        }

        private void SendEquipmentNotice(uint uid, EquipmentIndicators indicators, bool acquisition, EquipmentEffectState[] effects)
        {
            int room = CurrentReadyRoom;
            if (uid == 0 || room <= 0)
                return;
            var notice = new EquipmentNotice { CardUid = uid, Room = room, Sequence = ++nextEquipmentSequence,
                Indicators = indicators, Acquisition = acquisition, Effects = effects };
            byte[] bytes = null;
            foreach (var peer in peers)
                if (peer.Value.Compatible)
                    SendPacket(peer.Key, bytes ?? (bytes = notice.Encode(sessionToken)), false);
        }

        internal void TakeEquipmentNotices(Teammate teammate, Action<EquipmentNotice> receive)
        {
            foreach (var peer in peers.Values)
                if (peer.NetId == teammate.NetworkId)
                    peer.TakeEquipmentNotices(CurrentReadyRoom, Time.realtimeSinceStartup, receive);
        }

        internal EquipmentDisplay? GetDisplay(Teammate teammate, CardRow card)
        {
            if (card == null || card.NetworkUid == 0 || network == null)
                return null;
            float now = Time.realtimeSinceStartup;
            foreach (var peer in peers.Values)
            {
                EquipmentDisplay display;
                if (peer.NetId == teammate.NetworkId && peer.TryGetDisplay(card.NetworkUid, now, out display))
                    return display;
            }
            return null;
        }

        internal ulong GetEnhancedEquipmentSlots(Teammate teammate)
        {
            float now = Time.realtimeSinceStartup;
            foreach (var peer in peers.Values)
                if (peer.NetId == teammate.NetworkId && peer.Frame != null && now - peer.ReceivedAt <= StaleAfter)
                    return peer.Frame.EnhancedEquipmentSlots;
            return 0;
        }

        internal SkillDisplay? GetSkill(Teammate teammate, CardRow card, int slot)
        {
            if (card == null || card.NetworkUid == 0 || network == null)
                return null;
            float now = Time.realtimeSinceStartup;
            foreach (var peer in peers.Values)
            {
                SkillDisplay display;
                if (peer.NetId == teammate.NetworkId && peer.TryGetSkill(slot, card.NetworkUid, now, out display))
                    return display;
            }
            return null;
        }

        internal PassiveCooldown GetPassiveCooldown(Teammate teammate, CardRow card)
        {
            if (card != null && card.NetworkUid != 0)
            {
                float now = Time.realtimeSinceStartup;
                foreach (var peer in peers.Values)
                {
                    PassiveCooldown display;
                    if (peer.NetId == teammate.NetworkId && peer.Frame != null && now - peer.ReceivedAt <= StaleAfter
                        && peer.Frame.Passives.TryGetValue(card.NetworkUid, out display))
                        return display;
                }
            }
            return default(PassiveCooldown);
        }

        private void Start(GameNetworkState state, uint netId)
        {
            Reset();
            network = state;
            localId = netId;
            localSteamId = SteamUser.GetSteamID().m_SteamID;
            sessionToken = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            if (sessionToken == 0)
                sessionToken = 1;
            if (sessionRequests == null)
                sessionRequests = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        }

        private void DiscoverPeers()
        {
            int remotePlayers = 0;
            foreach (uint id in network.玩家netId列表)
                if (id != 0 && id != localId)
                    remotePlayers++;
            present.Clear();
            for (int slot = 0; slot < network.玩家netId列表.Count; slot++)
            {
                uint netId = network.玩家netId列表[slot];
                if (netId == 0 || netId == localId)
                    continue;
                ulong steamId = slot < network.玩家SteamId列表.Count ? network.玩家SteamId列表[slot] : 0;
                if (steamId == 0 && remotePlayers == 1)
                    steamId = FindLobbyPeer();
                if (steamId == 0 || steamId == localSteamId)
                    continue;
                present.Add(steamId);
                if (DepartedPlayer == netId) DepartedPlayer = 0;
                Peer peer;
                if (!peers.TryGetValue(steamId, out peer) || peer.NetId != netId)
                    peers[steamId] = new Peer(netId, 0);
            }
            departed.Clear();
            foreach (ulong steamId in peers.Keys)
                if (!present.Contains(steamId))
                    departed.Add(steamId);
            foreach (ulong steamId in departed)
            {
                DepartedPlayer = peers[steamId].NetId;
                peers.Remove(steamId);
            }
        }

        private ulong FindLobbyPeer()
        {
            if (LobbyId == null)
                return 0;
            var lobby = new CSteamID((ulong)LobbyId.GetValue(null, null));
            if (lobby.m_SteamID == 0 || SteamMatchmaking.GetNumLobbyMembers(lobby) != 2)
                return 0;
            return OtherLobbyMember(localSteamId, SteamMatchmaking.GetLobbyMemberByIndex(lobby, 0).m_SteamID,
                SteamMatchmaking.GetLobbyMemberByIndex(lobby, 1).m_SteamID);
        }

        internal static ulong OtherLobbyMember(ulong local, ulong first, ulong second)
        {
            if (local == 0 || first == second)
                return 0;
            return first == local ? second : second == local ? first : 0;
        }

        private void ReportConnection(float now)
        {
            bool connected = false, receiving = false;
            foreach (var peer in peers.Values)
            {
                connected |= peer.Token != 0;
                receiving |= peer.Frame != null && peer.Frame.HasDisplay && now - peer.ReceivedAt <= StaleAfter;
            }
            string status = receiving ? "实时构筑：已收到队友数据" : connected ? "实时构筑：已连接，等待队友界面数据"
                : peers.Count != 0 ? "实时构筑：等待对方完成握手" : "实时构筑：等待原版联机玩家名单";
            if (status != reportedState && report != null)
                report(status);
            reportedState = status;
        }

        private void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
        {
            if (!NetworkClient.ready || network == null || peers.Count == 0)
                return;
            var from = request.m_identityRemote;
            if (peers.ContainsKey(from.GetSteamID64()))
                SteamNetworkingMessages.AcceptSessionWithUser(ref from);
        }

        private void Receive(float now)
        {
            if (peers.Count == 0)
                return;
            int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, received, received.Length);
            for (int index = 0; index < count; index++)
            {
                IntPtr pointer = received[index];
                try
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(pointer);
                    ulong steamId = message.m_identityPeer.GetSteamID64();
                    Peer peer;
                    if (!peers.TryGetValue(steamId, out peer)
                        || (message.m_cbSize != HeartbeatLength && !CombatFrame.ValidLength(message.m_cbSize)))
                        continue;
                    var bytes = new byte[message.m_cbSize];
                    Marshal.Copy(message.m_pData, bytes, 0, bytes.Length);
                    if (CombatFrame.IsHello(bytes))
                    {
                        ulong previous = peer.Token;
                        CombatWire previousWire = peer.Wire;
                        CombatWire wire;
                        ulong reply = peer.ReceiveHello(bytes, sessionToken, out wire);
                        if (reply != 0)
                            SendPacket(steamId, CombatFrame.EncodeHello(localId, sessionToken, reply, wire), true);
                        newPeer |= previous != peer.Token || previousWire != peer.Wire;
                    }
                    else if (EquipmentNotice.IsPacket(bytes))
                    {
                        if (peer.Compatible) peer.ReceiveEquipmentNotice(bytes, CurrentReadyRoom, now);
                    }
                    else if (SkillReadyNotice.IsPacket(bytes))
                    {
                        if (readyObserver == this && peer.Compatible)
                            peer.ReceiveSkillReady(bytes, CurrentReadyRoom, now);
                    }
                    else if (bytes.Length == HeartbeatLength && BitConverter.ToUInt32(bytes, 0) == HeartbeatMagic)
                        peer.ReceiveHeartbeat(bytes, now);
                    else
                        peer.Receive(bytes, now);
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(pointer);
                }
            }
        }

        private void Publish(float now)
        {
            bool important;
            bool changed = sampled.HasChangeSince(published, out important);
            if (!newPeer && !important && (!changed || now < nextSend))
            {
                if (now >= nextHeartbeat && nextSequence != 0)
                {
                    var heartbeat = new byte[HeartbeatLength];
                    Buffer.BlockCopy(BitConverter.GetBytes(HeartbeatMagic), 0, heartbeat, 0, sizeof(uint));
                    Buffer.BlockCopy(BitConverter.GetBytes(sessionToken), 0, heartbeat, sizeof(uint), sizeof(ulong));
                    Buffer.BlockCopy(BitConverter.GetBytes(nextSequence), 0, heartbeat, sizeof(uint) + sizeof(ulong), sizeof(uint));
                    foreach (var peer in peers)
                        if (peer.Value.Compatible)
                            SendPacket(peer.Key, heartbeat, false);
                    nextHeartbeat = now + HeartbeatInterval;
                }
                return;
            }
            newPeer = false;
            sampled.Token = sessionToken;
            sampled.Sequence = ++nextSequence;
            byte[] bytes = null;
            foreach (var peer in peers)
                if (peer.Value.Compatible)
                    SendPacket(peer.Key, bytes ?? (bytes = sampled.Encode(CombatWire.Timers)), true);
            var reuse = published;
            published = sampled;
            sampled = reuse;
            nextSend = now + RegularInterval;
            nextHeartbeat = now + HeartbeatInterval;
        }

        private static void SendPacket(ulong steamId, byte[] bytes, bool reliable)
        {
            int flags = (reliable ? Constants.k_nSteamNetworkingSend_ReliableNoNagle
                : Constants.k_nSteamNetworkingSend_UnreliableNoNagle) | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession;
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var target = new SteamNetworkingIdentity();
                target.SetSteamID64(steamId);
                SteamNetworkingMessages.SendMessageToUser(ref target, pinned.AddrOfPinnedObject(), (uint)bytes.Length, flags, Channel);
            }
            finally { pinned.Free(); }
        }

        internal static void ReadEquipment(MagicCard_Manager manager, UI_左侧道具栏相关 bag, CombatFrame frame)
        {
            EquipmentEffects.Prune();
            frame.Items.Clear();
            frame.EnhancedEquipmentSlots = 0;
            var slots = bag.所有背包;
            if (slots == null)
                return;

            for (int index = 0; index < slots.Count && index < CombatFrame.MaxItems; index++)
                if (slots[index] != null && !slots[index].isDisposed && slots[index].m_格子类型.selectedPage == "强化格")
                    frame.EnhancedEquipmentSlots |= 1ul << index;

            var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
            if (uids == null || manager.道具列表 == null)
                return;
            foreach (var card in manager.道具列表)
            {
                if (frame.Items.Count >= CombatFrame.MaxItems)
                    break;
                // BuffUtils.TryGet道具UI addresses the registered inventory slots by MagicCard.index.
                if (!card || card.index < 0 || card.index >= slots.Count)
                    continue;
                var slot = slots[card.index];
                if (slot == null || slot.isDisposed)
                    continue;
                uint uid = GetCardUid(manager, uids, card);
                if (uid == 0)
                    continue;
                var display = EquipmentDisplay.Read(slot);
                try
                {
                    if (EquipmentReadout.IsRegularDismantle(card.data))
                        display.Salvage = 道具.道具价值_分解(card);
                }
                catch (Exception) { display.Salvage = -1; }
                frame.Items[uid] = display;
            }
        }

        internal static void ReadSkills(MagicCard_Manager manager, UI_技能面板 panel, SkillDisplay[] displays, LiveTimerSampler timers, float now)
        {
            var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
            var cards = manager.装备栏列表;
            if (uids == null || cards == null)
                return;
            int count = Mathf.Min(displays.Length, cards.Count);
            for (int index = 0; index < count; index++)
            {
                var card = cards[index];
                var button = SkillDisplay.NativeButton(panel, index);
                if (!card || button == null || button.isDisposed)
                    continue;
                uint uid = GetCardUid(manager, uids, card);
                if (uid != 0)
                {
                    var display = SkillDisplay.Read(button, uid);
                    if (timers != null) display.ReadTimer(card, timers, now);
                    displays[index] = display;
                }
            }
        }

        internal static void ReadPassives(MagicCard_Manager manager, UI_左下符文组 group, Dictionary<uint, PassiveCooldown> displays)
        {
            if (group == null || group.isDisposed || group != UI_左下符文组.Inst)
                return;
            var slots = UI_左下符文组.左下角符文槽列表;
            var cards = manager.通用符文列表;
            var uids = CardUids.GetValue(manager) as Dictionary<MagicCard, uint>;
            if (slots == null || cards == null || uids == null)
                return;
            for (int index = 0; index < cards.Count && index < slots.Count && displays.Count < CombatFrame.MaxItems; index++)
            {
                var card = cards[index];
                var button = slots[index];
                if (!card || button == null || button.isDisposed || button.m_有没有符文.selectedPage != "True"
                    || button.m_符文在CD.selectedPage != "True")
                    continue;
                uint uid = GetCardUid(manager, uids, card);
                if (uid != 0)
                    displays[uid] = PassiveCooldown.Read(button);
            }
        }

        private static uint GetCardUid(MagicCard_Manager manager, Dictionary<MagicCard, uint> uids, MagicCard card)
        {
            uint uid;
            if (uids.TryGetValue(card, out uid))
                return uid;
            return CardUid == null ? 0u : (uint)CardUid.Invoke(manager, new object[] { card });
        }

        internal void Reset()
        {
            if (sessionToken == 0)
                return;
            network = null;
            sessionToken = 0;
            nextSequence = 0;
            nextReadySequence = nextEquipmentSequence = 0;
            DepartedPlayer = 0;
            observedEquipment.Clear();
            observedEquipmentInRoom = false;
            timers.Reset();
            nextDiscovery = nextSample = nextSend = nextHeartbeat = 0f;
            newPeer = false;
            reportedState = null;
            peers.Clear();
            sampled.Items.Clear();
            published.Items.Clear();
            sampled.Passives.Clear();
            published.Passives.Clear();
            Array.Clear(sampled.Skills, 0, sampled.Skills.Length);
            Array.Clear(published.Skills, 0, published.Skills.Length);
        }

        public void Dispose()
        {
            try { Reset(); }
            finally
            {
                if (sessionRequests != null)
                    sessionRequests.Dispose();
                sessionRequests = null;
                RemoveReadyHook();
            }
        }

        internal void RemoveReadyHook()
        {
            if (readyObserver == this) readyObserver = null;
            if (readyHook != null) readyHook.UnpatchSelf();
            readyHook = null;
        }

        internal sealed class Peer
        {
            internal readonly uint NetId;
            internal ulong Token { get; private set; }
            internal CombatWire Wire { get; private set; }
            internal float NextHello;
            internal readonly float DiscoveredAt = Time.realtimeSinceStartup;
            private uint version;
            internal bool Compatible { get { return Token != 0 && Wire == CombatWire.Timers && version == CombatFrame.VersionCode; } }
            private readonly Queue<EquipmentNotice> equipmentNotices = new Queue<EquipmentNotice>();
            private uint lastEquipmentSequence;
            internal CombatFrame Frame { get; private set; }
            internal float ReceivedAt { get; private set; }
            private readonly Queue<SkillReadyNotice> readySkills = new Queue<SkillReadyNotice>();
            private uint lastReadySequence;

            internal Peer(uint netId, ulong token)
            {
                NetId = netId;
                Token = token;
            }

            internal ulong ReceiveHello(byte[] bytes, ulong localToken, out CombatWire wire)
            {
                ulong token, echo;
                uint remoteVersion;
                if (!CombatFrame.TryReadHello(bytes, NetId, out token, out echo, out wire, out remoteVersion))
                    return 0;
                if (echo == 0)
                    return token;
                if (echo != localToken)
                    return 0;
                if (token == Token)
                {
                    if (wire <= Wire)
                        return 0;
                    Wire = wire;
                    version = remoteVersion;
                    return token;
                }
                Token = token;
                Wire = wire;
                version = remoteVersion;
                Frame = null;
                equipmentNotices.Clear();
                lastEquipmentSequence = 0;
                ReceivedAt = 0;
                readySkills.Clear();
                lastReadySequence = 0;
                return token;
            }

            internal void Receive(byte[] bytes, float now)
            {
                CombatFrame frame;
                if (Compatible && CombatFrame.TryDecode(bytes, Token, Frame == null ? 0u : Frame.Sequence, out frame))
                {
                    frame.AnchorTimers(Frame, now);
                    Frame = frame;
                    ReceivedAt = now;
                }
            }

            internal void ReceiveHeartbeat(byte[] bytes, float now)
            {
                if (Compatible && Frame != null && BitConverter.ToUInt64(bytes, sizeof(uint)) == Token
                    && BitConverter.ToUInt32(bytes, sizeof(uint) + sizeof(ulong)) == Frame.Sequence)
                    ReceivedAt = now;
            }

            internal bool TryGetDisplay(uint uid, float now, out EquipmentDisplay display)
            {
                display = default(EquipmentDisplay);
                return Frame != null && now - ReceivedAt <= StaleAfter && Frame.Items.TryGetValue(uid, out display);
            }

            internal bool TryGetSkill(int slot, uint uid, float now, out SkillDisplay display)
            {
                display = default(SkillDisplay);
                if (Frame == null || now - ReceivedAt > StaleAfter || slot < 0 || slot >= Frame.Skills.Length || uid == 0)
                    return false;
                display = Frame.Skills[slot];
                return display.Uid == uid;
            }

            internal void ReceiveEquipmentNotice(byte[] bytes, int room, float now)
            {
                EquipmentNotice notice;
                if (!EquipmentNotice.TryRead(bytes, Token, room, out notice) || notice.Sequence <= lastEquipmentSequence)
                    return;
                lastEquipmentSequence = notice.Sequence;
                notice.ReceivedAt = now;
                if (equipmentNotices.Count == 16) equipmentNotices.Dequeue();
                equipmentNotices.Enqueue(notice);
            }

            internal void TakeEquipmentNotices(int room, float now, Action<EquipmentNotice> receive)
            {
                while (equipmentNotices.Count != 0)
                {
                    var notice = equipmentNotices.Dequeue();
                    if (notice.Room == room && now - notice.ReceivedAt <= .4f)
                        receive(notice);
                }
            }

            internal void ReceiveSkillReady(byte[] bytes, int room, float now)
            {
                SkillReadyNotice notice;
                if (!SkillReadyNotice.TryRead(bytes, Token, room, out notice) || notice.Sequence <= lastReadySequence)
                    return;
                lastReadySequence = notice.Sequence;
                notice.ReceivedAt = now;
                if (readySkills.Count >= SkillDisplay.SlotCount)
                    readySkills.Dequeue();
                readySkills.Enqueue(notice);
            }

            internal CardRow TakeReadySkill(List<CardRow> cards, int room, float now)
            {
                while (readySkills.Count != 0)
                {
                    var notice = readySkills.Peek();
                    if (notice.Room != room || now - notice.ReceivedAt > .4f)
                    {
                        readySkills.Dequeue();
                        continue;
                    }
                    foreach (var card in cards)
                    {
                        if (card.NetworkUid != notice.CardUid || card.ActionSlot != notice.Slot)
                            continue;
                        readySkills.Dequeue();
                        return card;
                    }
                    // The native card snapshot can arrive shortly after the ready message.
                    break;
                }
                return null;
            }
        }
    }
}
