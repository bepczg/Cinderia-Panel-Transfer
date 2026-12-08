using System.Collections.Generic;
using System.Reflection;
using Mirror;
using Rogue;
using Rogue.Buffs;
using Rogue.Units;
using UI;

namespace CinderiaTeammatePanel
{
    internal sealed class OpeningSnapshotFeed
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo Manager = typeof(Character).GetField("_magicCardManager", Instance);
        private static readonly FieldInfo Buffs = typeof(Unit).GetField("buffs", Instance);
        private static readonly PropertyInfo Initialized = typeof(MagicCard_Manager).GetProperty("魔卡初始化完成", Instance);
        private static readonly MethodInfo ReportToHost = typeof(Character).GetMethod("Cmd上报玩家当前信息快照", Instance,
            null, new[] { typeof(玩家当前信息快照), typeof(玩家魔卡状态快照) }, null);
        internal bool Available = true;
        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("首关提前发送构筑", typeof(Character), "_magicCardManager", Manager)
                & check.Require("首关提前发送构筑", typeof(Unit), "buffs", Buffs)
                & check.Require("首关提前发送构筑", typeof(MagicCard_Manager), "魔卡初始化完成", Initialized)
                & check.Require("首关提前发送构筑", typeof(Character), "Cmd上报玩家当前信息快照", ReportToHost);
        }

        private readonly HashSet<uint> reportedTo = new HashSet<uint>();
        private readonly List<uint> readyPeers = new List<uint>();
        private GameNetworkState session;
        private Character owner;

        internal void Refresh(GameNetworkState network, Character local, uint localId)
        {
            if (!Available) return;
            if (session != network || owner != local)
            {
                Reset();
                session = network;
                owner = local;
            }
            if (!local || localId == 0 || local.netId != localId || !local.isLocalPlayer || !NetworkClient.ready
                || !NetworkClient.isConnected || !HudLayout.BattleHudVisible(UI_主界面.Inst))
                return;

            var roster = network.玩家netId列表;
            int localSlot = roster.IndexOf(localId) + 1;
            if (localSlot == 0 || (!local.isServer && ReportToHost == null))
                return;

            reportedTo.RemoveWhere(id => !roster.Contains(id));
            readyPeers.Clear();
            if (local.isServer)
            {
                var identity = network.netIdentity;
                if (identity == null)
                    return;
                foreach (var observer in identity.observers.Values)
                {
                    if (!observer.isReady || !observer.identity)
                        continue;
                    uint peerId = observer.identity.netId;
                    if (peerId != 0 && peerId != localId && roster.Contains(peerId))
                        readyPeers.Add(peerId);
                }
            }
            else
            {
                foreach (uint id in roster)
                    if (id != 0 && id != localId)
                        readyPeers.Add(id);
            }
            if (readyPeers.TrueForAll(reportedTo.Contains))
                return;

            var manager = Manager == null ? null : (MagicCard_Manager)Manager.GetValue(local);
            if (!manager || Buffs == null || !(Buffs.GetValue(local) as Buff_Manager)
                || Initialized == null || !(bool)Initialized.GetValue(manager, null))
                return;
            var build = GameNetworkState.创建玩家魔卡状态快照(local);
            if (build.netId != localId || build.联机槽位 != localSlot || build.魔卡列表 == null || build.魔卡列表.Length == 0)
                return;

            var info = GameNetworkState.创建玩家当前信息快照(local);
            if (info.netId != localId || info.联机槽位 != localSlot)
                return;
            // Use the normal snapshot RPCs without starting the full run-save upload that accompanies a native report.
            if (local.isServer)
            {
                network.Host记录玩家当前信息(info);
                network.Host记录玩家魔卡状态(build);
            }
            else
                ReportToHost.Invoke(local, new object[] { info, build });
            reportedTo.UnionWith(readyPeers);
        }

        internal void Reset()
        {
            reportedTo.Clear();
            readyPeers.Clear();
            session = null;
            owner = null;
        }
    }
}
