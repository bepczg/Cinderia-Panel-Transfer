using System;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using FairyGUI;
using Rogue;
using Rogue.Buffs;
using Rogue.Items;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class EquipmentTooltip : IDisposable
    {
        private const float Margin = 10f;
        private const BindingFlags PrivateMembers = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo BasicDisplayOnly =
            typeof(UI_道具悬浮窗_背包中).GetField("仅刷新基础显示信息", PrivateMembers);
        private static readonly MethodInfo SetGemDetails = typeof(UI_道具悬浮窗_背包中).GetMethod("刷新宝石属性",
            PrivateMembers, null, new[] { typeof(属性宝石.镶嵌效果) }, null);

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            bool basic = check.Require("队友装备说明", typeof(UI_道具悬浮窗_背包中), "仅刷新基础显示信息", BasicDisplayOnly);
            check.Require("队友装备镶嵌说明", typeof(UI_道具悬浮窗_背包中), "刷新宝石属性", SetGemDetails);
            return basic;
        }

        private readonly UI_主界面 owner;
        private readonly UI_道具悬浮窗_背包中 panel;
        private readonly string dismantleTemplate;
        private CardRow previous;
        private int previousSalvage = -1;

        internal GObject Backdrop { get { return panel.m_底框; } }

        internal EquipmentTooltip(UI_主界面 hud)
        {
            owner = hud;
            panel = UI_道具悬浮窗_背包中.CreateInstance();
            panel.touchable = false;
            panel.sortingOrder = HudLayout.TooltipOrder;
            panel.SetPivot(0f, 0f, false);
            panel.alpha = 0f;
            panel.visible = false;
            if (panel.m_状态.HasPage("悬停状态"))
                panel.m_状态.selectedPage = "悬停状态";
            if (panel.m_按键提示.HasPage("键盘"))
                panel.m_按键提示.selectedPage = "键盘";
            dismantleTemplate = Game.获取多语言_Fairy("Fairy_b5lhv7jqiltnp4-n29_sq3z_text", panel.m_分解文字.text);
            owner.AddChild(panel);
        }

        internal void Show(CardRow card, Rect column, int salvage)
        {
            panel.visible = true;
            if (card != previous)
            {
                if (BasicDisplayOnly == null)
                    throw new MissingFieldException(panel.GetType().Name, "仅刷新基础显示信息");

                BasicDisplayOnly.SetValue(panel, true);
                panel.显示信息(null, card.Data, "默认", card.Temporary);
                if (SetGemDetails != null)
                {
                    var gems = card.Equipment == null ? default(属性宝石.镶嵌效果) : card.Equipment.Gems;
                    SetGemDetails.Invoke(panel, new object[] { gems });
                }
                previousSalvage = int.MinValue;
                previous = card;
            }
#if DEBUG
            if (salvage < 0 && card.LocalCard && EquipmentReadout.IsRegularDismantle(card.OriginalData ?? card.Data))
                salvage = 道具.道具价值_分解(card.LocalCard);
#endif
            if (previousSalvage != salvage)
            {
                SetFooter(salvage);
                previousSalvage = salvage;
            }
            Place(column);
        }

        internal void FadeOut()
        {
            if (previous != null)
            {
                panel.隐藏信息();
                previous = null;
            }
            if (panel.alpha <= 0f)
                panel.visible = false;
        }

        internal void Hide()
        {
            FadeOut();
            panel.alpha = 0f;
            panel.visible = false;
        }

        private void SetFooter(int salvage)
        {
            var footer = panel.m_分解文字;
            panel.m_可拖拽提示.visible = false;
            panel.m_手柄换位按钮.visible = false;
            panel.m_换位文字.visible = false;
            panel.m_手柄丢弃按钮.visible = false;
            panel.m_丢弃文字.visible = false;
            panel.m_手柄分解按钮.visible = false;
            panel.m_键盘丢弃按钮.visible = false;
            panel.m_键盘分解按钮.visible = false;
            panel.m_无法丢弃分解.visible = false;
            panel.m_键盘无法丢弃.visible = false;
            panel.m_手柄无法丢弃按钮.visible = false;

            string text = salvage >= 0 ? FormatDismantle(salvage) : "";
            footer.autoSize = AutoSizeType.Height;
            footer.width = Mathf.Max(1f, panel.m_底框.width - (panel.m_道具名.x - panel.m_底框.x) * 2f);
            footer.x = panel.m_道具名.x;
            footer.text = text;
            footer.visible = text.Length > 0;
        }

        private string FormatDismantle(int amount)
        {
            string number = amount.ToString(CultureInfo.InvariantCulture);
            var icon = Regex.Match(dismantleTemplate ?? "", @"<img\b[^>]*>", RegexOptions.IgnoreCase);
            return "分解 （+" + number + (icon.Success ? " " + icon.Value : " 碎片") + "）";
        }

        private void Place(Rect column)
        {
            float width = Mathf.Max(1f, panel.width);
            float height = Mathf.Max(panel.height, panel.m_底框.y + panel.m_底框.height);
            if (panel.m_分解文字.visible)
                height = Mathf.Max(height, panel.m_分解文字.y + panel.m_分解文字.textHeight);

            var stockColumn = owner.m_左侧道具栏相关;
            float stockScale = 1f;
            if (stockColumn != null && !stockColumn.isDisposed && stockColumn.onStage)
            {
                // Read the HUD transform, not the changing footprint of the last inspected item.
                Vector2 left = owner.displayObject.GlobalToLocal(stockColumn.displayObject.LocalToGlobal(Vector2.zero));
                Vector2 right = owner.displayObject.GlobalToLocal(stockColumn.displayObject.LocalToGlobal(new Vector2(100f, 0f)));
                stockScale = Vector2.Distance(left, right) / 100f;
            }
            float edge = Mathf.Min(owner.width - Margin, column.xMin - Margin);
            float fitWidth = (edge - Margin) / width;
            float fitHeight = (owner.height - Margin * 2f) / Mathf.Max(1f, height);
            float scale = Mathf.Max(0.01f, Mathf.Min(stockScale, Mathf.Min(fitWidth, fitHeight)));
            panel.SetScale(scale, scale);
            panel.SetXY(Mathf.Max(Margin, edge - width * scale),
                Mathf.Clamp(column.yMin, Margin, Mathf.Max(Margin, owner.height - height * scale - Margin)));
        }

        public void Dispose()
        {
            if (!panel.isDisposed)
                panel.Dispose();
        }
    }
}
