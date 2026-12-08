using System;
using System.Globalization;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class MagicCardTooltip : IDisposable
    {
        private readonly UI_主界面 owner;
        private readonly UI_二选一选择按钮 panel;
        private readonly UI_技能升级选项[] upgrades;
        private readonly float backdropHeight;
        private readonly float upgradeGap;
        private Rect content;
        private CardRow previous;

        internal MagicCardTooltip(UI_主界面 owner)
        {
            this.owner = owner;
            panel = UI_二选一选择按钮.CreateInstance();
            panel.touchable = false;
            panel.SetPivot(0f, 0f, false);
            panel.m_位置.selectedPage = "悬浮窗";
            panel.m_是否有点击框.selectedPage = "无";
            panel.m_交换位置提示.selectedPage = "无";
            panel.m_强化框.visible = false;
            panel.m_Text1.autoSize = AutoSizeType.Height;
            backdropHeight = panel.m_n171.height;
            upgrades = new[] { panel.m_强化1, panel.m_强化2, panel.m_强化3 };
            upgradeGap = upgrades[0].x - (panel.m_n171.x + panel.m_n171.width * panel.m_n171.scaleX);
            panel.sortingOrder = HudLayout.TooltipOrder;
            owner.AddChild(panel);
            Hide();
        }

        internal void Show(CardRow card, Rect anchor)
        {
            if (!ReferenceEquals(previous, card))
            {
                panel.visible = true;
                Bind(card);
                previous = card;
            }
            var original = owner.m_技能栏魔卡悬浮窗;
            float scale = original == null || original.isDisposed || original.width <= 0f ? 1f :
                HudLayout.Bounds(owner, original).width / original.width;
            scale = Mathf.Min(scale, owner.width * 0.78f / content.width);
            CardTooltip.Place(owner, panel, anchor, content, Mathf.Max(0.01f, scale));
            Fade(true);
        }

        private void Bind(CardRow card)
        {
            var data = card.Data;
            panel.m_Name.text = card.Name;
            panel.m_等级.selectedPage = card.Level.ToString(CultureInfo.InvariantCulture);
            panel.m_悬浮窗等级.text = "Lv." + card.Level.ToString(CultureInfo.InvariantCulture);
            panel.m_Text1.text = CardTooltip.GetDescription(card, false);
            var backdrop = panel.m_n171;
            float requiredHeight = panel.m_Text1.y + panel.m_Text1.textHeight + 14f - backdrop.y;
            backdrop.height = Mathf.Max(backdropHeight, requiredHeight / backdrop.scaleY);
            Sprite sprite = null;
            if (!string.IsNullOrEmpty(card.IconKey))
                Game.Icons.魔卡图标.TryGetValue(card.IconKey, out sprite);
            Tool.SetLoaderSprite(panel.m_Icon, sprite);
            string cooldown = BaseCooldown(data);
            panel.m_cd.text = cooldown;
            panel.m_cd图标.visible = cooldown.Length > 0;

            for (int i = 0; i < upgrades.Length; i++)
            {
                var option = upgrades[i];
                var selected = card.Upgrades != null && i < card.Upgrades.Count ? card.Upgrades[i] : null;
                option.visible = selected != null;
                option.touchable = false;
                if (selected == null)
                    continue;
                option.m_状态.selectedPage = "已被选择";
                option.m_左右.selectedPage = "左";
                option.m_名字颜色.selectedPage = "黄色";
                option.m_介绍颜色.selectedPage = "黄色";
                option.m_名字.text = selected.Name;
                option.m_介绍.text = CardTooltip.GetDescription(selected, false);
                option.x = backdrop.x - option.width * option.scaleX - upgradeGap;
            }

            content = GetContentBounds();
        }

        private Rect GetContentBounds()
        {
            var backdrop = panel.m_n171;
            var bounds = backdrop.TransformRect(new Rect(0f, 0f, backdrop.width, backdrop.height), panel);
            for (int i = 0; i < panel.numChildren; i++)
            {
                var child = panel.GetChildAt(i);
                if (!child.visible || !child.onStage || child is GGroup || child is GGraph)
                    continue;
                bounds = HudLayout.Union(bounds, child.TransformRect(new Rect(0f, 0f, child.width, child.height), panel));
            }
            return bounds;
        }

        private static string BaseCooldown(Rogue.Data.MagicCard card)
        {
            const string format = "0.#";
            if (card.CardCD > 0)
                return card.CardCD.ToString(format, CultureInfo.CurrentCulture) + Game.获取多语言_其他("秒");
            if (card.skills == null || card.skills.Length == 0 || string.IsNullOrEmpty(card.skills[0]))
                return "";
            var skill = Game.Excel.GetSkill(card.skills[0]);
            if (skill == null || string.IsNullOrEmpty(skill.cd))
                return "";

            float seconds;
            if (float.TryParse(skill.cd, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds > 0f)
                return seconds.ToString(format, CultureInfo.CurrentCulture) + Game.获取多语言_其他("秒");

            const string roomCooldown = "按房间计数,";
            if (skill.cd.StartsWith(roomCooldown, StringComparison.Ordinal))
            {
                int rooms;
                var parameters = skill.cd.Split(',');
                if (int.TryParse(parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out rooms) && rooms > 0)
                    return rooms.ToString(CultureInfo.CurrentCulture) + " " + Game.获取多语言_其他("房间");
            }
            return "";
        }

        internal void Fade(bool show)
        {
            panel.alpha = Mathf.MoveTowards(panel.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 15f);
            panel.visible = show || panel.alpha > 0f;
        }

        internal void Hide()
        {
            panel.alpha = 0f;
            panel.visible = false;
        }

        public void Dispose()
        {
            if (!panel.isDisposed)
                panel.Dispose();
        }
    }
}
