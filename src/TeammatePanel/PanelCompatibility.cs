using System;
using CinderiaCompatibility;

namespace CinderiaTeammatePanel
{
    internal static class PanelCompatibility
    {
        internal static void Start(CompatibilityNotice check, CombatLiveFeed feed, EquipmentColumn equipment, ControllerBrowse controller)
        {
            GameSnapshots.Check(check);
            CardTooltip.Check(check);
            feed.Available = CombatLiveFeed.Check(check);
            equipment.TooltipsEnabled = EquipmentTooltip.Check(check);
            controller.Available = ControllerBrowse.Check(check);
#if !NO_SKILL_SYNC
            if (NativeSkillWindow.Check(check))
                Install(check, "主动技能窗口计时", "Buff", "时间显示在主动技能上", NativeSkillWindow.Install, NativeSkillWindow.Remove);
            if (feed.Available && CombatLiveFeed.CheckReadiness(check))
                Install(check, "魔卡与支援就绪提示", "UI_主界面", "头顶技能亮一下 / Skill.LogicUpdate",
                    feed.ObserveSkillReady, feed.RemoveReadyHook);
#endif
            if (EquipmentEffects.Check(check))
                Install(check, "装备粒子同步", "GlobalFairyEffect", "PlayEffect",
                    () => { EquipmentEffects.PlayOnce = feed.SendEquipmentParticle; EquipmentEffects.Install(); }, EquipmentEffects.Remove);
            if (NativeCurseColumn.Check(check))
                Install(check, "侵蚀泡泡与无效化状态", "无效侵蚀", "LogicUpdate",
                    NativeCurseColumn.InstallBubbleVisibility, NativeCurseColumn.RemoveBubbleVisibility);
            check.Complete();
        }

        private static void Install(CompatibilityNotice check, string feature, string type, string method, Action install, Action remove)
        {
            try { install(); }
            catch (Exception)
            {
                remove();
                check.Require(feature, type, method, false);
            }
        }
    }
}
