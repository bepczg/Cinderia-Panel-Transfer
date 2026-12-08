using System.Collections.Generic;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class HudLayout
    {
        internal const int TooltipOrder = 100;
        internal const int HoverOutlineOrder = TooltipOrder + 1;
        private const float Gap = 12f;
        private const float ControllerFallbackBand = 0.17f;
        private const float ControllerUpperBandLimit = 0.35f;
        private readonly NativePosition statusPosition = new NativePosition();
        private UI_主界面 controllerHud;
        private float controllerPassiveBottomRatio;

        internal bool ControllerSidebarPinned { get; private set; }

        internal float PlaceTeammateStatus(UI_主界面 hud, int slot, bool usingController)
        {
            ControllerSidebarPinned = false;
            var status = BattleHudVisible(hud) ? StatusForSlot(hud, slot) : null;

            var equipment = FirstEquipmentSlot(hud);
            statusPosition.Track(status);
            if (status == null || equipment == null)
            {
                statusPosition.SetOffset(Vector2.zero);
                return 0f;
            }

            var bounds = StatusBounds(hud, status, statusPosition);
            float equipmentTop = Bounds(hud, equipment).yMin;
            float top = Gap;
            if (IsShown(hud.m_联机队友状态条) && hud.m_联机队友状态条 != status)
            {
                var other = StatusBounds(hud, hud.m_联机队友状态条);
                if (other.yMin < bounds.yMin && other.xMin < bounds.xMax && other.xMax > bounds.xMin)
                    top = Mathf.Max(top, other.yMax + Gap);
            }
            float shift = Mathf.Min(0f, Mathf.Max(top - bounds.yMin, equipmentTop - Gap - bounds.yMax));
            float equipmentOffset = 0f;
            var passives = hud.m_左下符文槽;
            string mode = hud.m_控制模式 == null ? null : hud.m_控制模式.selectedPage;
            string passiveLayout = passives == null || passives.m_布局状态 == null ? null : passives.m_布局状态.selectedPage;
            bool controllerRows = passiveLayout == "手柄_无热度" || passiveLayout == "手柄_有热度";
            // The native mode controller and passive rows can settle on different frames during a UI rebuild.
            bool controllerLayout = mode == "手柄" || controllerRows || (mode != "键盘" && usingController);
            if (controllerLayout)
            {
                if (controllerHud != hud)
                {
                    controllerHud = hud;
                    controllerPassiveBottomRatio = ControllerFallbackBand;
                }
                if (passives != null && passives.onStage)
                {
                    float measuredBottom = Mathf.Max(UpperRowBottom(hud, passives.m_符文槽上),
                        UpperRowBottom(hud, passives.m_符文槽下));
                    if (measuredBottom > 0f)
                        controllerPassiveBottomRatio = measuredBottom / hud.height;
                }
                var portrait = Portrait(status);
                var health = status.m_生命条;
                // Dock the visible sidebar itself. Optional RTT, boss timer and curses follow it.
                float portraitTop = IsShown(portrait) ? statusPosition.OriginalBounds(hud, portrait).yMin : bounds.yMin;
                float statusBottom = IsShown(health) ? statusPosition.OriginalBounds(hud, health).yMax : bounds.yMax;
                shift = Mathf.Max(top, hud.height * controllerPassiveBottomRatio + Gap) - portraitTop;
                equipmentOffset = statusBottom + shift + Gap - equipmentTop;
                ControllerSidebarPinned = true;
            }
            var parent = status.parent.displayObject;
            var origin = parent.GlobalToLocal(hud.displayObject.LocalToGlobal(Vector2.zero));
            var shifted = parent.GlobalToLocal(hud.displayObject.LocalToGlobal(new Vector2(0f, shift)));
            statusPosition.SetOffset(shifted - origin);
            return equipmentOffset;
        }

        private static GObject Portrait(UI_联机队友状态条 status)
        {
            if (status.m_角色头像 == null)
                return null;
            switch (status.m_角色头像.selectedPage)
            {
                case "小红": return status.m_头像小红;
                case "小黄": return status.m_头像小黄;
                case "小蓝": return status.m_头像小蓝;
                case "小绿": return status.m_头像小绿;
                default: return null;
            }
        }

        internal void Restore()
        {
            statusPosition.Track(null);
            ControllerSidebarPinned = false;
        }

        private static float UpperRowBottom(UI_主界面 hud, GList row)
        {
            if (!IsShown(row))
                return 0f;
            row.EnsureBoundsCorrect();
            float bottom = 0f;
            for (int index = 0; index < row.numChildren; index++)
            {
                var tile = row.GetChildAt(index);
                if (!IsShown(tile))
                    continue;
                var bounds = Bounds(hud, tile);
                if (bounds.height > 0f && bounds.yMax > 0f && bounds.yMax <= hud.height * ControllerUpperBandLimit)
                    bottom = Mathf.Max(bottom, bounds.yMax);
            }
            return bottom;
        }

        internal static bool BattleHudVisible(UI_主界面 hud)
        {
            return IsShown(hud) && hud.m_c隐藏战斗UI != null && hud.m_c隐藏战斗UI.selectedPage == "False";
        }

        internal static void AddWalletLayer(UI_主界面 hud, GComponent wallet)
        {
            GObject foreground = hud.m_____________战斗与提示____________;
            if (foreground == null || foreground.parent != hud)
                foreground = hud.m_资源显示面板;
            int index = foreground != null && foreground.parent == hud ? hud.GetChildIndex(foreground) : 0;
            hud.AddChildAt(wallet, index);
        }

        internal static GObject FirstEquipmentSlot(UI_主界面 hud)
        {
            var wrapper = hud == null || hud.isDisposed ? null : hud.m_左侧道具栏相关;
            var list = wrapper == null ? null : wrapper.m_道具栏;
            if (!IsShown(list) || list.numChildren == 0)
                return null;
            list.EnsureBoundsCorrect();
            return list.GetChildAt(0);
        }

        internal static Rect LatencyBounds(UI_主界面 hud, UI_联机队友状态条 status, Rect statusBounds)
        {
            var latency = status.m_测试网络信息;
            if (!IsShown(latency) || string.IsNullOrEmpty(latency.text))
                return new Rect(statusBounds.xMin - 76f, statusBounds.yMax - 23f, 70f, 20f);
            var rect = Bounds(hud, latency);
            float width = Mathf.Min(rect.width, latency.textWidth * rect.width / Mathf.Max(1f, latency.width));
            if (latency.align == AlignType.Right)
                rect.x += rect.width - width;
            else if (latency.align == AlignType.Center)
                rect.x += (rect.width - width) * 0.5f;
            rect.width = width;
            return rect;
        }

        private static bool MatchesSlot(UI_联机队友状态条 status, int slot)
        {
            return IsShown(status) && status.m_玩家编号 != null && status.m_玩家编号.selectedIndex == slot - 1;
        }

        internal static UI_联机队友状态条 StatusForSlot(UI_主界面 hud, int slot)
        {
            if (slot <= 0)
                return null;
            if (MatchesSlot(hud.m_联机队友状态条, slot))
                return hud.m_联机队友状态条;
            if (MatchesSlot(hud.m_联机队友状态条2, slot))
                return hud.m_联机队友状态条2;
            return MatchesSlot(hud.m_联机队友状态条3, slot) ? hud.m_联机队友状态条3 : null;
        }

        internal static Rect Union(Rect first, Rect second)
        {
            return Rect.MinMaxRect(Mathf.Min(first.xMin, second.xMin), Mathf.Min(first.yMin, second.yMin),
                Mathf.Max(first.xMax, second.xMax), Mathf.Max(first.yMax, second.yMax));
        }

        internal static Rect StatusBounds(UI_主界面 hud, UI_联机队友状态条 status)
        {
            return StatusBounds(hud, status, null);
        }

        private static Rect StatusBounds(UI_主界面 hud, UI_联机队友状态条 status, NativePosition position)
        {
            Rect result = default(Rect);
            bool found = false;
            for (int i = 0; i < status.numChildren; i++)
            {
                var child = status.GetChildAt(i);
                if (!IsShown(child) || child is GGroup || child.width <= 0 || child.height <= 0)
                    continue;
                var bounds = position == null ? Bounds(hud, child) : position.OriginalBounds(hud, child);
                result = found ? Union(result, bounds) : bounds;
                found = true;
            }
            return result;
        }

        internal static bool CollectNativeTeammates(UI_主界面 hud, int teammateSlot, List<Rect> occupied)
        {
            if (!IsShown(hud))
                return false;

            bool first = CollectStatus(hud, hud.m_联机队友状态条, teammateSlot, occupied);
            bool second = CollectStatus(hud, hud.m_联机队友状态条2, teammateSlot, occupied);
            bool third = CollectStatus(hud, hud.m_联机队友状态条3, teammateSlot, occupied);
            return first || second || third;
        }

        private static bool CollectStatus(UI_主界面 hud, UI_联机队友状态条 status, int teammateSlot, List<Rect> occupied)
        {
            if (!IsShown(status))
                return false;

            var viewport = new Rect(0f, 0f, hud.width, hud.height);
            var bounds = StatusBounds(hud, status);
            if (bounds.Overlaps(viewport))
                occupied.Add(bounds);
            bool healthVisible = AddVisibleBounds(hud, status.m_生命条, viewport, occupied);
            return healthVisible && teammateSlot > 0 && status.m_玩家编号 != null
                && status.m_玩家编号.selectedIndex == teammateSlot - 1;
        }

        private static bool AddVisibleBounds(UI_主界面 hud, GObject widget, Rect viewport, List<Rect> occupied)
        {
            if (!IsShown(widget))
                return false;
            Rect bounds = Bounds(hud, widget);
            if (bounds.width <= 0 || bounds.height <= 0 || !bounds.Overlaps(viewport))
                return false;
            occupied.Add(bounds);
            return true;
        }

        internal static bool IsShown(GObject widget)
        {
            if (widget == null || widget.isDisposed || !widget.onStage)
                return false;
            for (GObject current = widget; current != null; current = current.parent)
            {
                if (!current.visible || current.alpha <= 0.01f)
                    return false;
            }
            return true;
        }

        internal static Rect Bounds(UI_主界面 hud, GObject widget)
        {
            Vector2 first = hud.displayObject.GlobalToLocal(widget.displayObject.LocalToGlobal(Vector2.zero));
            Vector2 end = hud.displayObject.GlobalToLocal(widget.displayObject.LocalToGlobal(new Vector2(widget.width, widget.height)));
            return Rect.MinMaxRect(Mathf.Min(first.x, end.x), Mathf.Min(first.y, end.y),
                Mathf.Max(first.x, end.x), Mathf.Max(first.y, end.y));
        }

        private sealed class NativePosition
        {
            private GObject widget;
            private Vector2 original;
            private Vector2 written;
            private bool applied;

            internal void Track(GObject next)
            {
                if (widget == next)
                    return;
                SetOffset(Vector2.zero);
                widget = next;
                applied = false;
            }

            internal Rect OriginalBounds(UI_主界面 hud, GObject child)
            {
                ReadOriginal();
                // The stock controls are children of the HUD. Convert position deltas from their parent.
                var parent = widget.parent.displayObject;
                Vector2 shift = hud.displayObject.GlobalToLocal(parent.LocalToGlobal(written))
                    - hud.displayObject.GlobalToLocal(parent.LocalToGlobal(original));
                var bounds = Bounds(hud, child);
                bounds.position -= shift;
                return bounds;
            }

            internal void SetOffset(Vector2 offset)
            {
                if (widget == null || widget.isDisposed)
                    return;
                ReadOriginal();
                var target = original + offset;
                if (target != written)
                    widget.SetXY(target.x, target.y);
                written = target;
                applied = true;
            }

            private void ReadOriginal()
            {
                var current = new Vector2(widget.x, widget.y);
                if (!applied || !Mathf.Approximately(current.x, written.x))
                    original.x = current.x;
                if (!applied || !Mathf.Approximately(current.y, written.y))
                    original.y = current.y;
                written = current;
            }
        }
    }
}
