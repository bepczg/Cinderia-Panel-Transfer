using System;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Rogue;
using Rogue.Buffs;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    [Flags]
    internal enum SkillIndicators : byte
    {
        None = 0, Cooling = 1, Stored = 2, RechargeNeedle = 4, Sealed = 8,
        Highlighted = 16, RepeatWindow = 32, NoResource = 64, Free = 128
    }

    internal struct SkillDisplay
    {
        internal const int SlotCount = 6;
        internal const int MaxSize = sizeof(uint) + sizeof(byte) + 4 * sizeof(ushort)
            + 5 * (sizeof(byte) + EquipmentDisplay.MaxTextBytes);
        internal uint Uid;
        internal SkillIndicators Indicators;
        internal ushort Cooldown;
        internal ushort Recharge;
        internal ushort Repeat;
        internal LiveTimer CooldownTimer, RechargeTimer, RepeatTimer;
        internal bool Enlightened;
        internal string Seconds;
        internal string Charges;
        internal string CastCount;
        internal string Cost;
        internal string AlternateCost;

        internal static UI_技能按钮本体 NativeButton(UI_技能面板 panel, int index)
        {
            // The native skill list omits left and right attacks. The equipped card list includes them.
            switch (index)
            {
                case 0: return panel.m_左键;
                case 1: return panel.m_右键;
                case 2: return panel.m_技能键1;
                case 3: return panel.m_技能键2;
                case 4: return panel.m_技能键3;
                case 5: return panel.m_求援键;
                default: return null;
            }
        }

        internal void ReadTimer(Rogue.MagicCard card, LiveTimerSampler timers, float now)
        {
            var skill = card.第一个skill;
            if (!skill || (skill.data != null && !string.IsNullOrEmpty(skill.data.cd)
                && skill.data.cd.IndexOf("按房间计数", StringComparison.Ordinal) >= 0))
                return;
            float duration = skill.本次冷却总时长 ?? card.cooldown;
            float rate = skill.暂停转cd ? 0f : Time.timeScale;
            if (Has(SkillIndicators.Cooling))
                CooldownTimer = timers.Track(Uid, 2, LiveTimer.Create(Cooldown * duration / 1000f, duration, rate), now);
            if (Has(SkillIndicators.RechargeNeedle) && Recharge < 1000)
                RechargeTimer = timers.Track(Uid, 3, LiveTimer.Create((1000 - Recharge) * card.cooldown / 1000f,
                    card.cooldown, skill.禁止充能 ? 0f : rate), now, Charges);
            if (Has(SkillIndicators.RepeatWindow))
                RepeatTimer = timers.Track(Uid, 4, NativeSkillWindow.Read(card, now), now, CastCount);
        }

        internal void AnchorTimers(SkillDisplay previous, float now)
        {
            CooldownTimer = CooldownTimer.OnReceipt(previous.CooldownTimer, now);
            RechargeTimer = RechargeTimer.OnReceipt(previous.RechargeTimer, now);
            RepeatTimer = RepeatTimer.OnReceipt(previous.RepeatTimer, now);
        }

        internal void ApplyClock(UI_技能按钮本体 button, float now)
        {
            ApplyProgress(button,
                CooldownTimer.Revision == 0 ? Cooldown / 1000f : CooldownTimer.Fraction(now),
                RechargeTimer.Revision == 0 ? Recharge / 1000f : 1f - RechargeTimer.Fraction(now),
                RepeatTimer.Revision == 0 ? Repeat / 1000f : RepeatTimer.Fraction(now));
            button.m_剩余CD.text = CooldownTimer.Text(now, Seconds) ?? "";
        }

        internal static SkillDisplay Read(UI_技能按钮本体 button, uint uid)
        {
            bool cooling = button.m_技能在CD.selectedPage == "True";
            bool stored = button.m_有没有充能.selectedPage == "True";
            bool repeat = button.m_是否在连续施法倒计时.selectedPage == "True";
            string resource = button.m_没蓝.selectedPage;
            return new SkillDisplay
            {
                Uid = uid,
                Indicators = (cooling ? SkillIndicators.Cooling : SkillIndicators.None)
                    | (stored ? SkillIndicators.Stored : SkillIndicators.None)
                    | (stored && button.m_转动白线.visible ? SkillIndicators.RechargeNeedle : SkillIndicators.None)
                    | (button.m_是否被禁用.selectedPage == "True" ? SkillIndicators.Sealed : SkillIndicators.None)
                    | (button.m_技能提示.selectedPage == "On" ? SkillIndicators.Highlighted : SkillIndicators.None)
                    | (repeat ? SkillIndicators.RepeatWindow : SkillIndicators.None)
                    | (resource == "True" ? SkillIndicators.NoResource : SkillIndicators.None)
                    | (resource == "Free" ? SkillIndicators.Free : SkillIndicators.None),
                Cooldown = cooling ? ReadProgress(button.m_魔法CD遮罩) : (ushort)0,
                Enlightened = EquipmentEffects.ReadEnlightenment(button),
                Recharge = stored ? Quantize(button.m_技能充能.m_bar.fillAmount) : (ushort)0,
                Repeat = repeat ? ReadProgress(button.m_连续施法倒计时) : (ushort)0,
                Seconds = cooling ? EquipmentDisplay.CleanText(button.m_剩余CD.text) : "",
                Charges = stored ? EquipmentDisplay.CleanText(button.m_技能充能.m_count.text) : "",
                CastCount = EquipmentDisplay.CleanText(button.m_连续段数.text),
                Cost = EquipmentDisplay.CleanText(button.m_能力消耗.text),
                AlternateCost = EquipmentDisplay.CleanText(button.m_能力消耗0.text)
            };
        }

        internal void Apply(UI_技能按钮本体 button)
        {
            bool hasNeedle = Has(SkillIndicators.RechargeNeedle);
            button.m_技能在CD.selectedPage = Has(SkillIndicators.Cooling) ? "True" : "False";
            button.m_有没有充能.selectedPage = Has(SkillIndicators.Stored) ? "True" : "False";
            button.m_是否被禁用.selectedPage = Has(SkillIndicators.Sealed) ? "True" : "False";
            button.m_技能提示.selectedPage = Has(SkillIndicators.Highlighted) ? "On" : "Off";
            button.m_是否在连续施法倒计时.selectedPage = Has(SkillIndicators.RepeatWindow) ? "True" : "False";
            button.m_没蓝.selectedPage = Has(SkillIndicators.Free) ? "Free" : Has(SkillIndicators.NoResource) ? "True" : "False";
            ApplyProgress(button, Cooldown / 1000f, Recharge / 1000f, Repeat / 1000f);
            button.m_转动白线.visible = hasNeedle;
            button.m_原点白线.visible = hasNeedle;
            button.m_剩余CD.text = Seconds ?? "";
            button.m_技能充能.m_count.text = Charges ?? "";
            button.m_连续段数.text = CastCount ?? "";
            button.m_能力消耗.text = Cost ?? "";
            button.m_能力消耗0.text = AlternateCost ?? "";
        }

        internal static void ApplyProgress(UI_技能按钮本体 button, float cooldown, float recharge, float repeat)
        {
            WriteProgress(button.m_魔法CD遮罩, cooldown);
            WriteProgress(button.m_连续施法倒计时, repeat);
            WriteProgress(button.m_连续施法倒计时手柄, repeat);
            button.m_技能充能.m_bar.fillAmount = recharge;
            button.m_转动白线.rotation = recharge * 360f;
        }

        internal bool Has(SkillIndicators indicator)
        {
            return (Indicators & indicator) != 0;
        }

        private static ushort ReadProgress(GProgressBar bar)
        {
            return bar.max > bar.min ? Quantize((float)((bar.value - bar.min) / (bar.max - bar.min))) : (ushort)0;
        }

        private static ushort Quantize(float fraction)
        {
            return float.IsNaN(fraction) ? (ushort)0 : (ushort)Mathf.RoundToInt(Mathf.Clamp01(fraction) * 1000f);
        }

        private static void WriteProgress(GProgressBar bar, float fraction)
        {
            // These stock masks use a range of zero to one.
            bar.min = 0;
            bar.max = 1;
            bar.value = fraction;
        }

        internal bool ImportantChange(SkillDisplay previous)
        {
            return Uid != previous.Uid || Indicators != previous.Indicators || Enlightened != previous.Enlightened || Charges != previous.Charges
                || CooldownTimer.Revision != previous.CooldownTimer.Revision
                || RechargeTimer.Revision != previous.RechargeTimer.Revision || RepeatTimer.Revision != previous.RepeatTimer.Revision
                || CastCount != previous.CastCount || Cost != previous.Cost || AlternateCost != previous.AlternateCost;
        }

        internal bool Changed(SkillDisplay previous)
        {
            return ImportantChange(previous) || (CooldownTimer.Revision == 0 && (Cooldown != previous.Cooldown || Seconds != previous.Seconds))
                || (RechargeTimer.Revision == 0 && Recharge != previous.Recharge)
                || (RepeatTimer.Revision == 0 && Repeat != previous.Repeat);
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Uid);
            writer.Write((byte)Indicators);
            writer.Write(CooldownTimer.Revision == 0 ? Cooldown : (ushort)0);
            writer.Write(RechargeTimer.Revision == 0 ? Recharge : (ushort)0);
            writer.Write(RepeatTimer.Revision == 0 ? Repeat : (ushort)0);
            CooldownTimer.Write(writer);
            RechargeTimer.Write(writer);
            RepeatTimer.Write(writer);
            CombatFrame.WriteText(writer, CooldownTimer.Revision == 0 || string.IsNullOrEmpty(Seconds) ? Seconds :
                (Seconds.Contains(".") || Seconds.Contains(",") ? "0.0" : "0"));
            CombatFrame.WriteText(writer, Charges);
            CombatFrame.WriteText(writer, CastCount);
            CombatFrame.WriteText(writer, Cost);
            CombatFrame.WriteText(writer, AlternateCost);
        }

        internal static SkillDisplay Read(BinaryReader reader)
        {
            var result = new SkillDisplay
            {
                Uid = reader.ReadUInt32(),
                Indicators = (SkillIndicators)reader.ReadByte(),
                Cooldown = reader.ReadUInt16(),
                Recharge = reader.ReadUInt16(),
                Repeat = reader.ReadUInt16(),
                CooldownTimer = LiveTimer.Read(reader), RechargeTimer = LiveTimer.Read(reader), RepeatTimer = LiveTimer.Read(reader),
                Seconds = CombatFrame.ReadText(reader),
                Charges = CombatFrame.ReadText(reader),
                CastCount = CombatFrame.ReadText(reader),
                Cost = CombatFrame.ReadText(reader),
                AlternateCost = CombatFrame.ReadText(reader)
            };
            if (result.Uid == 0 || result.Cooldown > 1000 || result.Recharge > 1000 || result.Repeat > 1000)
                throw new InvalidDataException();
            return result;
        }
    }
    internal static class NativeSkillWindow
    {
        private static System.Reflection.MethodInfo NativeWriter
        {
            get { return AccessTools.Method(typeof(Buff), "时间显示在主动技能上", Type.EmptyTypes); }
        }
        private static readonly ConditionalWeakTable<MagicCard, Window> windows = new ConditionalWeakTable<MagicCard, Window>();
        private static Harmony harmony;

        private sealed class Window
        {
            internal float At, Remaining, Duration;
        }

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("主动技能窗口计时", typeof(Buff), "时间显示在主动技能上", NativeWriter);
        }

        internal static void Install()
        {
            harmony = new Harmony("cinderia.coop.teammate-panel.skill-window");
            harmony.Patch(NativeWriter, postfix: new HarmonyMethod(typeof(NativeSkillWindow), "Observe"));
        }

        internal static void Remove()
        {
            if (harmony != null)
                harmony.UnpatchSelf();
            harmony = null;
        }

        private static void Observe(Buff __instance)
        {
            var card = __instance.fromMagicCard;
            if (!card || __instance.data == null || !__instance.data.HasKeyword("buff时间显示在技能框上发亮")
                || __instance.每层buff持续时间 == null || __instance.每层buff持续时间.Count == 0)
                return;
            var window = windows.GetValue(card, key => new Window());
            window.At = Time.realtimeSinceStartup;
            window.Remaining = __instance.每层buff持续时间[0];
            window.Duration = __instance.最新加入的持续时间;
        }

        internal static LiveTimer Read(MagicCard card, float now)
        {
            Window window;
            return windows.TryGetValue(card, out window) && now - window.At < .25f
                ? LiveTimer.Create(window.Remaining, window.Duration, Time.timeScale) : default(LiveTimer);
        }
    }

}
