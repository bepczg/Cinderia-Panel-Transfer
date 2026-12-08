using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Mirror;
using Rogue;
using Rogue.Units;
using UI;

namespace CinderiaTeammatePanel
{
    internal static class GameSnapshots
    {
        private static readonly 玩家魔卡快照[] EmptyCards = new 玩家魔卡快照[0];
        private static readonly HostWalletFeed HostWallet = new HostWalletFeed();
        private static readonly OpeningSnapshotFeed Opening = new OpeningSnapshotFeed();
        private static readonly PropertyInfo SharedHeatActive = typeof(Game).GetProperty("联机热度快照生效",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
#if DEBUG
        internal static bool SoloEquipmentPreview = false;
        private static readonly FieldInfo LocalTemporaryUpgrade = typeof(MagicCard).GetField("临时升级",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
#endif

        internal static void Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            Opening.Available = OpeningSnapshotFeed.Check(check);
            HostWallet.Available = HostWalletFeed.Check(check);
            check.Require("原版联机热度限制显示", typeof(Game), "联机热度快照生效", SharedHeatActive);
        }

        internal static bool IsOnline
        {
            get { return NetworkClient.active || NetworkServer.active; }
        }

#if DEBUG
        internal static PanelState Read(bool previewEnabled)
#else
        internal static PanelState Read()
#endif
        {
            if (!IsOnline)
            {
                HostWallet.Reset();
                Opening.Reset();
#if DEBUG
                if (previewEnabled)
                    return ReadLocalPreview();
#endif
                return PanelState.WaitingForRun;
            }

            var localPlayer = NetworkClient.localPlayer;
            var networkState = GameNetworkState.Inst;
            if (!NetworkClient.active || !localPlayer || !networkState || !Game.Inst || !Game.局内)
            {
                HostWallet.Reset();
                Opening.Reset();
                return PanelState.WaitingForRun;
            }

            var local = Game.Inst.Character;
            uint localId = local && local.isLocalPlayer && local.netId != 0 ? local.netId : localPlayer.netId;
            Opening.Refresh(networkState, local, localId);
            var balances = networkState.获取当前玩家信息快照列表();
            HostWallet.Refresh(networkState, local, localId, balances);

            var teammates = ReadTeammates(localId, networkState);

            if (teammates.Count == 0)
                return PanelState.WaitingForTeammate;

            float passiveLimit = SharedHeatActive != null && (bool)SharedHeatActive.GetValue(null, null)
                ? UI_热度界面.获取数值("能力限制") : -1f;
            foreach (var teammate in teammates)
            {
                teammate.PassiveLimit = passiveLimit;
                var snapshot = balances.FirstOrDefault(info => info.netId == teammate.NetworkId);
                if (snapshot.netId != 0)
                    teammate.Wallet = new WalletAmounts(snapshot.钱, snapshot.道具碎片);
            }
            return new PanelState(teammates)
            {
                LocalWallet = local ? (WalletAmounts?)new WalletAmounts(local.Money, local.碎片) : null
            };
        }

        private static List<Teammate> ReadTeammates(uint localId, GameNetworkState network)
        {
            var teammates = new List<Teammate>();
            var roster = network.玩家netId列表;
            var players = network.玩家实例列表;
            for (int index = 0; index < roster.Count; index++)
            {
                uint netId = roster[index];
                if (netId == 0 || netId == localId)
                    continue;
                int slot = index + 1;
                var character = players.FirstOrDefault(player => player && player.netId == netId);
                玩家魔卡状态快照 snapshot;
                if (network.尝试获取玩家魔卡状态快照(slot, out snapshot) && snapshot.netId == netId)
                    teammates.Add(ReadTeammate(snapshot, character));
                else
                    teammates.Add(ReadTeammate(new 玩家魔卡状态快照 { netId = netId, 联机槽位 = slot }, character));
            }
            return teammates;
        }

#if DEBUG
        private static PanelState ReadLocalPreview()
        {
            if (!Game.Inst || !Game.局内)
                return PanelState.WaitingForSoloRun;

            var manager = MagicCard_Manager.Inst;
            if (!manager || manager.道具列表 == null || manager.装备栏列表 == null || manager.已拾取魔卡 == null || manager.道具栏位 <= 0)
                return PanelState.WaitingForSoloRun;

            return new PanelState(new List<Teammate> { ReadLocalBuild(manager) });
        }

#endif

        internal static Teammate ReadLocalCurses(MagicCard_Manager manager)
        {
            var cards = new List<CardRow>();
            for (int index = 0; index < manager.侵蚀症状列表.Count; index++)
            {
                var curse = manager.侵蚀症状列表[index];
                if (!curse || curse.data == null)
                    continue;
                var row = ReadCard(curse.data.id, curse.data, index, manager.道具栏位, false);
                row.NetworkUid = unchecked((uint)curse.GetInstanceID());
                row.CurseSuppressed = NativeCurseColumn.IsSuppressed(curse);
                cards.Add(row);
            }
            return new Teammate(0, "", manager.道具栏位, cards)
                { NetworkId = unchecked((uint)manager.GetInstanceID()) };
        }

#if DEBUG
        private static Teammate ReadLocalBuild(MagicCard_Manager manager)
        {
            int capacity = manager.道具栏位;
            var cards = new List<CardRow>();
            var character = Game.Inst.Character;
            string role = character && character.data != null ? character.data.id : null;
            foreach (var card in manager.已拾取魔卡)
            {
                if (!card || card.data == null || string.IsNullOrWhiteSpace(card.data.id) || card.data.id == "剧情模式+")
                    continue;

                bool equipment = card.data.kind == "道具";
                var displayed = equipment ? card.显示data ?? card.data : card.data;
                int runeSlot = manager.通用符文列表.IndexOf(card);
                int slot = equipment ? card.index : manager.装备栏列表.IndexOf(card);
                bool temporary = runeSlot >= 0 && LocalTemporaryUpgrade != null && (bool)LocalTemporaryUpgrade.GetValue(card);
                var row = ReadCard(displayed.id, displayed, slot, capacity, temporary, runeSlot);
                row.LocalCard = card;
                row.OriginalData = card.data;
                if (equipment)
                    row.Equipment = EquipmentReadout.FromLocal(card, displayed);
                row.Role = role;
                cards.Add(row);
            }

            return new Teammate(0, "自己的构筑", capacity, cards, true)
            {
                Character = character, Role = role, PassiveLimit = UI_热度界面.获取数值("能力限制")
            };
        }

#endif

        private static Teammate ReadTeammate(玩家魔卡状态快照 snapshot, Character character)
        {
            var cards = new List<CardRow>();
            foreach (var card in snapshot.魔卡列表 ?? EmptyCards)
            {
                if (!string.IsNullOrWhiteSpace(card.cardId))
                {
                    var definition = Game.Excel.GetMagicCard(card.cardId);
                    var displayed = definition;
                    if (card.临时强化 && definition != null &&
                        (definition.kind == "道具" || definition.kind == "侵蚀" || IsRune(definition.kind)))
                        displayed = MagicCard.获取强化后(definition) ?? definition;
                    EquipmentReadout equipment = displayed != null && displayed.kind == "道具"
                        ? EquipmentReadout.FromSnapshot(displayed, card.buff数据串) : null;
                    if (equipment != null)
                        displayed = equipment.DisplayedCard;
                    var row = ReadCard(card.cardId, displayed, card.index, snapshot.道具栏位, card.临时强化);
                    row.OriginalData = definition;
                    row.Equipment = equipment;
                    row.Role = snapshot.角色Id;
                    row.NetworkUid = card.cardUid;
                    cards.Add(row);
                }
            }

            string roleId = snapshot.角色Id;
            if (string.IsNullOrEmpty(roleId) && character && character.data != null)
                roleId = character.data.id;
            var role = string.IsNullOrEmpty(roleId) ? null : Game.Excel.GetUnit(roleId);
            var roleName = 联机玩家显示名.取角色名(roleId, role == null ? "队友" : role.name);
            if (!string.IsNullOrEmpty(roleName))
                roleName = Game.获取多语言_其他(roleName);

            return new Teammate(snapshot.联机槽位, string.IsNullOrWhiteSpace(roleName) ? "队友" : roleName,
                cards.Count == 0 ? 0 : snapshot.道具栏位, cards)
                { Character = character, Role = roleId, NetworkId = snapshot.netId, HasBuild = cards.Count != 0 };
        }

        private static CardRow ReadCard(string cardId, Rogue.Data.MagicCard data, int index, int equipmentCapacity, bool temporary,
            int runeSlot = -1)
        {
            if (data != null)
                cardId = data.id;
            var name = data == null ? cardId : Game.获取多语言_MagicCard名称(cardId);
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("MagicCard_", StringComparison.Ordinal))
                name = data != null && !string.IsNullOrWhiteSpace(data.name) ? data.name : cardId;

            var category = CardCategory.Other;
            int slot = -1;
            int actionSlot = -1;
            int level = 0;
            if (data != null)
            {
                switch (data.kind)
                {
                    case "道具":
                        category = CardCategory.Equipment;
                        slot = index >= 0 && index < equipmentCapacity ? index : -1;
                        level = MagicCard.获取道具等级(data);
                        break;
                    case "侵蚀":
                        category = CardCategory.Curse;
                        slot = index;
                        break;
                    case "技能":
                        level = 1;
                        category = CardCategory.Active;
                        actionSlot = index >= 2 && index <= 4 ? index : -1;
                        break;
                    case "左键":
                    case "右键":
                    case "求援":
                    case "冲刺":
                    case "上弹":
                        category = CardCategory.Active;
                        actionSlot = BaseActionSlot(data.kind);
                        break;
                }
                if (runeSlot >= 0 || IsRune(data.kind))
                {
                    category = CardCategory.Passive;
                    slot = runeSlot >= 0 ? runeSlot : index;
                    level = temporary || data.id.EndsWith("+", StringComparison.Ordinal) ? 2 : 1;
                }
            }

            return new CardRow(name, category, slot, level, temporary,
                data == null ? null : data.icon, data == null ? 0 : data.ItemLv) { Data = data, ActionSlot = actionSlot, Level = level };
        }

        private static bool IsRune(string kind)
        {
            return !string.IsNullOrEmpty(kind) && (kind.Contains("符文") || kind == "余烬"
                || kind == "能力" || kind.StartsWith("被动", StringComparison.Ordinal));
        }

        private static int BaseActionSlot(string kind)
        {
            switch (kind)
            {
                case "左键": return 0;
                case "右键": return 1;
                case "求援": return 5;
                case "冲刺": return 6;
                case "上弹": return 7;
                default: return -1;
            }
        }
    }

    internal enum CardCategory
    {
        Equipment,
        Active,
        Passive,
        Ember,
        Other,
        Curse
    }

    internal sealed class PanelState
    {
        internal static readonly PanelState WaitingForRun = new PanelState("进入联机对局后即可查看队友构筑。");
#if DEBUG
        internal static readonly PanelState WaitingForSoloRun = new PanelState("进入单人对局后，右栏会显示自己的装备。");
#endif
        internal static readonly PanelState WaitingForTeammate = new PanelState("等队友进入当前房间。若队友掉线，归队后会重新读取构筑。");
        internal static readonly PanelState WaitingForSnapshot = new PanelState("队友已进房，正在等构筑数据同步。");
        internal static readonly PanelState Unavailable = new PanelState("暂时读不到构筑。若刚更新游戏，请查看 BepInEx 日志。");

        internal readonly string Message;
        internal readonly List<Teammate> Teammates;
        internal WalletAmounts? LocalWallet;

        private PanelState(string message)
        {
            Message = message;
        }

        internal PanelState(List<Teammate> teammates)
        {
            Teammates = teammates;
        }
    }

    internal sealed class Teammate
    {
        internal readonly int Slot;
        internal readonly string Name;
        internal readonly int EquipmentCapacity;
        internal readonly int EquippedCount;
#if DEBUG
        internal readonly bool IsPreview;
#endif
        internal bool HasBuild = true;
        internal readonly bool HasBrokenAstrolabe;
        internal readonly Dictionary<CardCategory, List<CardRow>> Cards;
        internal Character Character;
        internal string Role;
        internal uint NetworkId;
        internal WalletAmounts? Wallet;
        internal float PassiveLimit = -1f;

        internal Teammate(int slot, string name, int equipmentCapacity, List<CardRow> cards
#if DEBUG
            , bool isPreview = false
#endif
            )
        {
            Slot = slot;
            Name = name;
            EquipmentCapacity = equipmentCapacity;
#if DEBUG
            IsPreview = isPreview;
#endif
            AttachSkillUpgrades(cards);
            Cards = cards.GroupBy(card => card.Category).ToDictionary(group => group.Key, group => group.ToList());
            List<CardRow> passives;
            if (Cards.TryGetValue(CardCategory.Passive, out passives))
                Cards[CardCategory.Passive] = passives.OrderBy(card => card.Slot < 0 ? int.MaxValue : card.Slot).ToList();
            List<CardRow> equipment;
            if (Cards.TryGetValue(CardCategory.Equipment, out equipment))
            {
                EquippedCount = equipment.Count(card => card.Slot >= 0);
                HasBrokenAstrolabe = equipment.Where(card => card.Slot >= 0)
                    .Select(card => card.OriginalData ?? card.Data)
                    .Any(data => data != null && data.id.StartsWith("破碎星盘", StringComparison.Ordinal));
                Cards[CardCategory.Equipment] = equipment
                    .OrderBy(card => card.Slot < 0 ? int.MaxValue : card.Slot)
                    .ToList();
            }
            List<CardRow> curses;
            if (Cards.TryGetValue(CardCategory.Curse, out curses))
            {
                curses = curses.OrderBy(card => card.Slot < 0 ? int.MaxValue : card.Slot).ToList();
                Cards[CardCategory.Curse] = curses;
            }
        }

        private static void AttachSkillUpgrades(List<CardRow> cards)
        {
            foreach (var skill in cards.Where(card => card.Category == CardCategory.Active && card.Data != null && card.Data.kind == "技能"))
            {
                string baseId = MagicCard_Manager.获取主动技能基础id(skill.Data);
                if (string.IsNullOrEmpty(baseId))
                    continue;
                skill.Upgrades = cards.Where(card => card.Category == CardCategory.Other && card.Data != null
                    && card.Data.kind == "其他" && MagicCard_Manager.获取主动技能基础id(card.Data) == baseId)
                    .OrderBy(card => card.Data.id, StringComparer.Ordinal).ToList();
                skill.Level = Math.Min(4, 1 + skill.Upgrades.Count);
            }
        }
    }

    internal struct WalletAmounts
    {
        internal readonly int Coins;
        internal readonly int Fragments;

        internal WalletAmounts(int coins, int fragments)
        {
            Coins = coins;
            Fragments = fragments;
        }
    }

    internal sealed class CardRow
    {
        internal readonly string Name;
        internal readonly CardCategory Category;
        internal readonly int Slot;
        internal readonly string IconKey;
        internal readonly int NativeLevel;
        internal readonly bool Temporary;
        internal Rogue.Data.MagicCard Data;
        internal Rogue.Data.MagicCard OriginalData;
#if DEBUG
        internal MagicCard LocalCard;
#endif
        internal List<CardRow> Upgrades;
        internal string Role;
        internal uint NetworkUid;
        internal EquipmentReadout Equipment;
        internal int ActionSlot = -1;
        internal int Level;
        internal bool CurseSuppressed;

        internal bool CursePurified
        {
            get { return Category == CardCategory.Curse && Data != null && Data.id.EndsWith("+", StringComparison.Ordinal); }
        }

        internal string CurseFamily
        {
            get { return CursePurified ? Data.id.Substring(0, Data.id.Length - 1) : Data.id; }
        }

        internal string Detail
        {
            get
            {
                string level = Level > 0 ? "Lv. " + Level.ToString(CultureInfo.InvariantCulture) : "";
                return Temporary ? (level.Length == 0 ? "临时强化" : level + "  ·  临时强化") : level;
            }
        }

        internal CardRow(string name, CardCategory category, int slot, int level, bool temporary, string iconKey, int nativeLevel)
        {
            Name = name;
            Category = category;
            Slot = slot;
            IconKey = iconKey;
            NativeLevel = nativeLevel;
            Temporary = temporary;
            Level = level;
        }
    }
}
