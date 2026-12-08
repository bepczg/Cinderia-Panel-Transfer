using System;
using System.Collections.Generic;
using System.Globalization;
using FairyGUI;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CinderiaTeammatePanel
{
    internal sealed class WalletHud : IDisposable
    {
        private const float Margin = 12f;
        private const float AboveHealthGap = 8f;
        private const float StatusClearance = 4f;
        private const float CurseInset = 16f;
        private const float CurseTopGap = 8f;
        private const float WalletRowClearance = 35f;
        private const float HudClearance = 6f;
        private UI_主界面 owner;
        private GComponent container;
        private Row mine;
        private Row peer;
        private CurseHud curses;
        private NativeCurseColumn localCurses;
        private BossDistanceHud bossDistance;
        private UI_资源显示面板 native;
        private bool nativeWasVisible;
        private UI_状态条 status;
        private GObject[] statusBars;

        internal GObject EquipmentTooltipBackdrop { get; set; }

        internal void Show(UI_主界面 hud, PanelState state, Teammate teammate, bool allowHover, Rect? equipment,
            List<Rect> occupied, ControllerBrowse controller, float teammateHudOffset)
        {
            if (!HudLayout.BattleHudVisible(hud)
#if DEBUG
                || teammate.IsPreview
#endif
                || !state.LocalWallet.HasValue ||
                hud.m_状态条 == null || !HudLayout.IsShown(hud.m_状态条.m_hpBar))
            {
                Hide();
                return;
            }
            if (owner != hud || container == null || container.isDisposed)
            {
                Dispose();
                owner = hud;
                container = new GComponent { touchable = false };
                HudLayout.AddWalletLayer(hud, container);
                mine = new Row(container, false);
                peer = new Row(container, true);
                curses = new CurseHud(hud, container);
                localCurses = new NativeCurseColumn(hud, container);
                bossDistance = new BossDistanceHud(hud);
            }
            if (status != hud.m_状态条)
            {
                status = hud.m_状态条;
                statusBars = new GObject[] { status.m_子弹条, status.m_备用子弹, status.m_装弹条,
                    status.m_小蓝护盾条, status.m_mpBar, status.m_小绿召唤条, status.m_小紫条, status.m_小蓝三格盾 };
            }

            var health = HudLayout.Bounds(hud, status.m_hpBar);
            float scale = Mathf.Clamp(health.height / 45f, 0.9f, 1.2f);
            container.visible = true;
            mine.Set(state.LocalWallet.Value, scale);
            float x = ClampX(health.center.x - mine.Width * .5f, mine.Width);
            float top = health.yMin - AboveHealthGap;
            foreach (var bar in statusBars)
                top = ClearStatus(hud, bar, x, mine.Width, top);
            top = ClearStatus(hud, hud.m_buff栏, x, mine.Width, top);
            mine.Widget.SetXY(x, Mathf.Max(Margin, top - mine.Height));

            var teammateStatus = HudLayout.StatusForSlot(hud, teammate.Slot);
            var erosion = hud.m_侵蚀度 == null ? null : hud.m_侵蚀度.m_侵蚀图标;
            Vector2 pointer = allowHover ? hud.displayObject.GlobalToLocal(Stage.inst.touchPosition) : Vector2.zero;
            var mouse = allowHover ? Mouse.current : null;
            float wheel = mouse == null ? 0f : mouse.scroll.ReadValue().y;
            var ownSlot = HudLayout.FirstEquipmentSlot(hud);
            Rect ownGear = ownSlot == null ? default(Rect) : HudLayout.Bounds(hud, ownSlot);
            float curseRight = hud.width - ownGear.xMax - CurseInset * scale;
            float curseTop = ownGear.yMin + (CurseTopGap + WalletRowClearance) * scale;
            float localTop = curseTop;
            peer.Widget.visible = teammateStatus != null && teammate.Wallet.HasValue;
            if (teammateStatus != null)
            {
                var statusBounds = HudLayout.Bounds(hud, teammateStatus);
                var latency = HudLayout.LatencyBounds(hud, teammateStatus, statusBounds);
                var portrait = teammateStatus.m_玩家编号菱形底;
                bossDistance.Show(erosion, latency, portrait == null ? statusBounds : HudLayout.Bounds(hud, portrait), 0.65f * scale);
                if (peer.Widget.visible)
                    peer.Set(teammate.Wallet.Value, scale);
                float walletLeft = ClampX(latency.xMin, peer.Width);
                float walletTop = Mathf.Clamp(latency.yMax + StatusClearance * scale, Margin,
                    hud.height - Margin - peer.Height);
                if (equipment.HasValue && ownGear.width > 0f)
                {
                    var gear = equipment.Value;
                    curseRight = gear.xMin - CurseInset * scale;
                    curseTop = Mathf.Max(gear.yMin, HudLayout.StatusBounds(hud, teammateStatus).yMax) + CurseTopGap * scale;
                    if (peer.Widget.visible)
                    {
                        curseTop += WalletRowClearance * scale;
                        float gap = HudClearance * scale;
                        float firstColumnLeft = curseRight - CurseHud.IconSize * scale;
                        if (walletLeft + peer.Width + gap > firstColumnLeft && walletLeft < curseRight + gap)
                            curseTop = Mathf.Max(curseTop, walletTop + peer.Height + gap);
                        List<CardRow> cards;
                        if (teammate.Cards.TryGetValue(CardCategory.Curse, out cards))
                        {
                            int columns = Mathf.Min(CurseHud.MaxColumns,
                                (cards.Count + CurseHud.RowsPerColumn - 1) / CurseHud.RowsPerColumn);
                            float gridWidth = (columns * CurseHud.IconSize + (columns - 1) * CurseHud.ColumnGap) * scale;
                            float gridLeftEdge = curseRight - gridWidth;
                            if (columns > 1 && walletTop + peer.Height + gap > curseTop
                                && walletLeft < curseRight && walletLeft + peer.Width + gap > gridLeftEdge)
                                walletLeft = ClampX(gridLeftEdge - gap - peer.Width, peer.Width);
                        }
                    }
                    float bottom = hud.height - Margin;
                    float gridLeft = curseRight - CurseHud.MaxWidth * scale;
                    foreach (var blocker in occupied)
                    {
                        if (blocker.xMax > gridLeft && blocker.xMin < curseRight && blocker.yMin > curseTop)
                            bottom = Mathf.Min(bottom, blocker.yMin - HudClearance);
                    }
                    localTop = curseTop - teammateHudOffset;
                    curses.Foreground = EquipmentTooltipBackdrop;
                    curses.Show(teammate, curseRight, curseTop, bottom, scale, allowHover, pointer, wheel, controller);
                }
                else
                    curses.Hide();
                if (peer.Widget.visible)
                    peer.Widget.SetXY(walletLeft, walletTop);
            }
            else
            {
                curses.Hide();
                bossDistance.Restore();
            }
            if (ownSlot != null)
            {
                float bottom = hud.height - Margin;
                if (HudLayout.IsShown(hud.m_左下符文槽))
                {
                    float passiveTop = HudLayout.Bounds(hud, hud.m_左下符文槽).yMin;
                    if (passiveTop > localTop)
                        bottom = passiveTop - HudClearance;
                }
                float left = Mathf.Max(ownGear.xMax + StatusClearance * scale, hud.width - curseRight);
                localCurses.Show(erosion == null ? null : erosion.m_n0, left, localTop, bottom, scale, allowHover, pointer, wheel, controller);
            }
            else
                localCurses.Restore();
            HideNative(hud.m_资源显示面板);
        }

        private static float ClearStatus(UI_主界面 hud, GObject bar, float left, float width, float top)
        {
            if (!HudLayout.IsShown(bar))
                return top;
            var bounds = HudLayout.Bounds(hud, bar);
            if (bounds.width > 0f && bounds.height > 0f && bounds.xMin < left + width && bounds.xMax > left
                && bounds.yMax > hud.height * 0.58f)
                return Mathf.Min(top, bounds.yMin - StatusClearance);
            return top;
        }

        private float ClampX(float x, float width)
        {
            return Mathf.Clamp(x, Margin, Mathf.Max(Margin, owner.width - width - Margin));
        }

        private void HideNative(UI_资源显示面板 panel)
        {
            if (native != panel)
            {
                RestoreNative();
                native = panel;
                nativeWasVisible = native != null && native.visible;
            }
            if (native != null && !native.isDisposed)
                native.visible = false;
        }

        private void RestoreNative()
        {
            if (native != null && !native.isDisposed)
                native.visible = nativeWasVisible;
            native = null;
        }

        internal void Hide()
        {
            RestoreNative();
            if (curses != null)
                curses.Hide();
            if (localCurses != null)
                localCurses.Restore();
            if (bossDistance != null)
                bossDistance.Restore();
            if (container != null && !container.isDisposed)
                container.visible = false;
        }

        public void Dispose()
        {
            Hide();
            if (curses != null)
                curses.Dispose();
            if (localCurses != null)
                localCurses.Dispose();
            if (bossDistance != null)
                bossDistance.Dispose();
            if (container != null && !container.isDisposed)
                container.Dispose();
            owner = null;
            container = null;
            status = null;
            statusBars = null;
            curses = null;
            localCurses = null;
            bossDistance = null;
        }

        private sealed class Row
        {
            internal readonly GComponent Widget;
            private readonly bool stacked;
            private readonly GTextField coins;
            private readonly GTextField fragments;
            private readonly GObject coinIcon;
            private readonly GObject fragmentIcon;
            private WalletAmounts? previous;

            internal float Width { get { return Widget.width * Widget.scaleX; } }
            internal float Height { get { return Widget.height * Widget.scaleY; } }
            internal Row(GComponent parent, bool stacked)
            {
                this.stacked = stacked;
                Widget = new GComponent { touchable = false };
                parent.AddChild(Widget);
                var template = UI_资源组件.CreateInstance();
                var format = new TextFormat();
                format.CopyFrom(template.m_数值.textFormat);
                format.size = 24;
                format.align = AlignType.Left;
                coins = AddText(format);
                fragments = AddText(format);
                template.m_资源类型.selectedPage = "金币";
                coinIcon = AdoptIcon(template.m_金币图标);
                template.m_资源类型.selectedPage = "装备碎片";
                fragmentIcon = AdoptIcon(template.m_装备碎片图标);
                template.Dispose();
            }

            internal void Set(WalletAmounts amounts, float scale)
            {
                if (!previous.HasValue || previous.Value.Coins != amounts.Coins
                    || previous.Value.Fragments != amounts.Fragments)
                {
                    coins.text = amounts.Coins.ToString(CultureInfo.InvariantCulture);
                    fragments.text = amounts.Fragments.ToString(CultureInfo.InvariantCulture);
                    coins.SetXY(31f, 0f);
                    const float rowHeight = 30f;
                    float fragmentX = stacked ? 0f : coins.x + Mathf.Max(74f, coins.textWidth + 15f);
                    float fragmentY = stacked ? rowHeight : 0f;
                    coinIcon.x = (26f - coinIcon.width * coinIcon.scaleX) * 0.5f;
                    fragmentIcon.SetXY(fragmentX + (26f - fragmentIcon.width * fragmentIcon.scaleX) * 0.5f,
                        fragmentY + (rowHeight - fragmentIcon.height * fragmentIcon.scaleY) * 0.5f);
                    fragments.SetXY(fragmentX + 31f, fragmentY);
                    Widget.SetSize(Mathf.Max(coins.x + coins.textWidth, fragments.x + fragments.textWidth), rowHeight + fragmentY);
                    previous = amounts;
                }
                Widget.SetScale(scale, scale);
            }

            private GTextField AddText(TextFormat format)
            {
                var field = new GTextField { textFormat = format, autoSize = AutoSizeType.Both, touchable = false };
                Widget.AddChild(field);
                return field;
            }

            private GObject AdoptIcon(GObject icon)
            {
                icon.group = null;
                icon.relations.ClearAll();
                icon.RemoveFromParent();
                icon.SetPivot(0f, 0f, false);
                float scale = Mathf.Min(26f / Mathf.Max(1f, icon.width), 26f / Mathf.Max(1f, icon.height));
                icon.SetScale(scale, scale);
                icon.y = (30f - icon.height * scale) * 0.5f;
                icon.visible = true;
                icon.touchable = false;
                Widget.AddChild(icon);
                return icon;
            }
        }
    }
}
