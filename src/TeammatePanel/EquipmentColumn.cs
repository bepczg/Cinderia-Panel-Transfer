using System;
using System.Collections.Generic;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class EquipmentColumn : IDisposable
    {
#if DEBUG
        private const float HeaderHeight = 24f;
#endif
        private const float FooterHeight = 24f;
        private const float StatusGap = 8f;
        private readonly List<EquipmentSlot> slots = new List<EquipmentSlot>();
        private UI_主界面 owner;
        private GComponent container;
        private GComponent hoverOutlines;
#if DEBUG
        private GTextField header;
#endif
        private GTextField overflow;
        private EquipmentTooltip hover;
        private EquipmentSlot highlighted;
        private Teammate lastTeammate;
        internal bool TooltipsEnabled = true;

        internal float ScreenInset { get; private set; }
        internal bool KeepTopAnchor { get; set; }
        internal GObject TooltipBackdrop { get { return hover == null ? null : hover.Backdrop; } }

        internal Rect? VisibleBounds(UI_主界面 hud)
        {
            return owner == hud && HudLayout.IsShown(container)
                ? (Rect?)HudLayout.Bounds(hud, container) : null;
        }

        private void PlayNotice(EquipmentNotice notice)
        {
            foreach (var slot in slots)
                if (slot.Widget.visible && slot.Card != null && slot.Card.NetworkUid == notice.CardUid)
                {
                    slot.PlayNotice(notice);
                    return;
                }
        }

        internal void ShowLiveEquipment(Teammate teammate, CombatLiveFeed feed)
        {
#if DEBUG
            if (teammate.IsPreview)
                return;
#endif
            ulong enhancedSlots = feed.GetEnhancedEquipmentSlots(teammate);
            for (int index = 0; index < slots.Count; index++)
            {
                var slot = slots[index];
                if (slot.Widget.visible)
                {
                    slot.SetEnhanced(index < CombatFrame.MaxItems && (enhancedSlots & (1ul << index)) != 0);
                    slot.ShowLiveDisplay(feed.GetDisplay(teammate, slot.Card));
                }
            }
            feed.TakeEquipmentNotices(teammate, PlayNotice);
        }

        internal void Show(Teammate teammate, bool allowHover, List<Rect> occupied, ControllerBrowse controller, float teammateHudOffset)
        {
            var hud = UI_主界面.Inst;
            var leftSlot = HudLayout.FirstEquipmentSlot(hud);
            if (!HudLayout.BattleHudVisible(hud) || leftSlot == null || teammate.EquipmentCapacity <= 0)
            {
                Hide();
                return;
            }

            if (hud != owner || container == null || container.isDisposed)
                Attach(hud);

            EnsureSlots(1);
            var template = slots[0].Widget;
            var source = hud.m_左侧道具栏相关.m_道具栏;
            var left = HudLayout.Bounds(hud, leftSlot);
            float rightEdge = hud.width - left.xMin;
            float preferredY = left.yMin + teammateHudOffset;
            float height = Mathf.Max(1f, template.height);
            float step = height + Mathf.Max(2f, source.lineGap);
            if (source.numChildren > 1)
                step = Mathf.Max(height, (HudLayout.Bounds(hud, source.GetChildAt(1)).yMin - left.yMin) * height / Mathf.Max(1f, left.height));
            float scaleX = left.width / Mathf.Max(1f, template.width);
            float scaleY = left.height / height;
            float x = rightEdge - template.width * scaleX;
            float startY;
            int count = PlaceColumn(occupied, x, rightEdge, preferredY, hud.height - 8f,
                teammate.EquipmentCapacity, height * scaleY, step * scaleY, out startY);
            float compression = 1f;
            for (int percent = 97; count < teammate.EquipmentCapacity && percent >= 58; percent -= 3)
            {
                float compact = percent * 0.01f;
                float compactY;
                float compactX = rightEdge - template.width * scaleX * compact;
                int compactCount = PlaceColumn(occupied, compactX, rightEdge, preferredY, hud.height - 8f,
                    teammate.EquipmentCapacity, height * scaleY * compact, step * scaleY * compact, out compactY);
                if (compactCount > count)
                {
                    count = compactCount;
                    startY = compactY;
                    x = compactX;
                    compression = compact;
                }
            }
            if (count == 0)
            {
                Hide();
                return;
            }

            EnsureSlots(count);
            container.SetScale(scaleX * compression, scaleY * compression);
            container.SetXY(x, startY);
            container.SetSize(template.width, (count - 1) * step + height);
            container.visible = true;
            hoverOutlines.SetScale(container.scaleX, container.scaleY);
            hoverOutlines.SetXY(container.x, container.y);
            hoverOutlines.visible = true;
#if DEBUG
            header.SetXY(-18f, -HeaderHeight);
            header.width = template.width + 36f;
            header.visible = teammate.IsPreview;
            header.text = "单人预览";
#endif
            overflow.SetXY(-18f, (count - 1) * step + height);
            overflow.width = template.width + 36f;
            overflow.visible = count < teammate.EquipmentCapacity;
            if (overflow.visible)
                overflow.text = "+" + (teammate.EquipmentCapacity - count);

            if (!ReferenceEquals(lastTeammate, teammate))
            {
                if (lastTeammate != null && lastTeammate.NetworkId != teammate.NetworkId)
                    foreach (var slot in slots)
                        slot.ShowLiveDisplay(null);
                SetEquipment(teammate);
                lastTeammate = teammate;
            }

            EquipmentSlot focused = null;
            for (int index = 0; index < slots.Count; index++)
            {
                var slot = slots[index];
                slot.EffectScale = compression;
                slot.Place(index < count, index * step);
#if DEBUG
                if (teammate.IsPreview && index < count)
                {
                    var native = hud.m_左侧道具栏相关.所有背包;
                    slot.ShowPreviewDisplay(native != null && index < native.Count ? native[index] : null);
                }
#endif
                if (controller != null && controller.Active && index < count && slot.Card != null)
                {
                    controller.Add(slot.Widget, BrowseArea.Equipment);
                    if (controller.Focus == slot.Widget)
                        focused = slot;
                }
            }

            ScreenInset = Mathf.Max(0f, Screen.width - hud.LocalToGlobal(new Vector2(x, 0f)).x + 8f);
            var target = allowHover ? FindHoveredSlot(count, step, template.width, height,
                container.GlobalToLocal(Stage.inst.touchPosition)) : focused;
            ShowHover(target);
        }

        private int PlaceColumn(List<Rect> occupied, float left, float right, float preferredY,
            float bottom, int capacity, float height, float step, out float startY)
        {
            if (!KeepTopAnchor)
                return FindPlacement(occupied, left, right, preferredY, bottom, capacity, height, step, out startY);
            startY = preferredY;
            return SlotsAt(occupied, left, right, startY, bottom, capacity, height, step);
        }

        internal static int FindPlacement(List<Rect> occupied, float left, float right, float preferredY,
            float bottom, int capacity, float height, float step, out float startY)
        {
            startY = preferredY;
            int best = SlotsAt(occupied, left, right, preferredY, bottom, capacity, height, step);
            if (best == capacity)
                return best;

            foreach (var blocker in occupied)
            {
                float candidate = blocker.yMax + StatusGap;
                if (candidate <= preferredY || candidate >= bottom || !SharesWidth(blocker, left, right))
                    continue;
                int count = SlotsAt(occupied, left, right, candidate, bottom, capacity, height, step);
                if (count > best || (count == best && candidate < startY))
                {
                    startY = candidate;
                    best = count;
                }
            }
            return best;
        }

        private static int SlotsAt(List<Rect> occupied, float left, float right, float startY,
            float bottom, int capacity, float height, float step)
        {
            foreach (var blocker in occupied)
            {
                if (!SharesWidth(blocker, left, right) || blocker.yMax + StatusGap <= startY + 0.01f)
                    continue;
                if (blocker.yMin - StatusGap < startY)
                    return 0;
                bottom = Mathf.Min(bottom, blocker.yMin - StatusGap);
            }
            return VisibleSlots(capacity, bottom - startY, height, step);
        }

        private static bool SharesWidth(Rect bounds, float left, float right)
        {
            return bounds.xMin - StatusGap < right && bounds.xMax + StatusGap > left;
        }

        internal static int VisibleSlots(int capacity, float available, float height, float step)
        {
            if (capacity <= 0 || available < height)
                return 0;
            int fitting = 1 + Mathf.FloorToInt((available - height) / step);
            if (fitting >= capacity)
                return capacity;
            return Mathf.Clamp(1 + Mathf.FloorToInt((available - height - FooterHeight) / step), 0, capacity);
        }

        private void Attach(UI_主界面 hud)
        {
            Dispose();
            owner = hud;
            container = new GComponent();
            container.touchable = false;
            container.visible = false;
            hud.AddChild(container);
            hoverOutlines = new GComponent { touchable = false, visible = false, sortingOrder = HudLayout.HoverOutlineOrder };
            hud.AddChild(hoverOutlines);

#if DEBUG
            header = MakeLabel(14, new Color32(246, 216, 169, 255), AlignType.Center);
#endif
            overflow = MakeLabel(12, new Color32(231, 209, 188, 255), AlignType.Center);
#if DEBUG
            container.AddChild(header);
#endif
            container.AddChild(overflow);
        }

        private static GTextField MakeLabel(int size, Color color, AlignType alignment)
        {
            var label = new GTextField();
            var format = label.textFormat;
            format.size = size;
            format.color = color;
            format.bold = true;
            format.outline = 1f;
            format.outlineColor = new Color32(32, 23, 27, 255);
            label.textFormat = format;
            label.touchable = false;
            label.autoSize = AutoSizeType.None;
            label.height = FooterHeight;
            label.align = alignment;
            return label;
        }

        private void EnsureSlots(int count)
        {
            while (slots.Count < count)
            {
                var slot = new EquipmentSlot();
                container.AddChild(slot.Widget);
                hoverOutlines.AddChild(slot.Glow);
                slot.SetCard(null);
                slots.Add(slot);
                lastTeammate = null;
            }
        }

        private void SetEquipment(Teammate teammate)
        {
            List<CardRow> items;
            teammate.Cards.TryGetValue(CardCategory.Equipment, out items);
            int itemIndex = 0;
            for (int index = 0; index < slots.Count; index++)
            {
                while (items != null && itemIndex < items.Count && items[itemIndex].Slot >= 0 && items[itemIndex].Slot < index)
                    itemIndex++;
                CardRow row = items != null && itemIndex < items.Count && items[itemIndex].Slot == index
                    ? items[itemIndex] : null;
                slots[index].SetCard(row);
            }
        }

        private void ShowHover(EquipmentSlot target)
        {
            if (!TooltipsEnabled) target = null;
            if (target != highlighted)
            {
                if (highlighted != null)
                    highlighted.Highlight(false);
                highlighted = target;
                if (target != null)
                    target.Highlight(true);
            }
            if (target == null)
            {
                if (hover != null)
                    hover.FadeOut();
                return;
            }
            if (hover == null)
                hover = new EquipmentTooltip(owner);
            hover.Show(target.Card, HudLayout.Bounds(owner, container), target.Salvage);
        }

        private EquipmentSlot FindHoveredSlot(int count, float step, float width, float height, Vector2 mouse)
        {
            if (mouse.x < 0f || mouse.x >= width || mouse.y < 0f)
                return null;
            int index = Mathf.FloorToInt(mouse.y / step);
            return index < count && mouse.y - index * step < height && slots[index].Card != null ? slots[index] : null;
        }

        internal void Hide()
        {
            foreach (var slot in slots)
                slot.ClearEffects();
            if (container != null && !container.isDisposed)
                container.visible = false;
            if (hoverOutlines != null && !hoverOutlines.isDisposed)
                hoverOutlines.visible = false;
            if (hover != null)
                hover.Hide();
            if (highlighted != null)
                highlighted.Highlight(false);
            highlighted = null;
            ScreenInset = 0f;
        }

        public void Dispose()
        {
            foreach (var slot in slots)
                slot.ClearEffects();
            if (container != null && !container.isDisposed)
                container.Dispose();
            if (hoverOutlines != null && !hoverOutlines.isDisposed)
                hoverOutlines.Dispose();
            if (hover != null)
                hover.Dispose();
            hover = null;
            highlighted = null;
            container = null;
            hoverOutlines = null;
            owner = null;
            lastTeammate = null;
            ScreenInset = 0f;
            slots.Clear();
        }

    }
}
