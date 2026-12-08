using System;
using System.Collections.Generic;
using System.Globalization;
using FairyGUI;
using Rogue;
using Rogue.Global;
using Shared;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class CurseHud : IDisposable
    {
        internal const float IconSize = 32f;
        internal const int ColumnGap = 5;
        internal const int MaxColumns = 3;
        internal const float MaxWidth = MaxColumns * IconSize + (MaxColumns - 1) * ColumnGap;
        private const float Margin = 12f;
        private const float PageHeight = 22f;
        internal const int RowsPerColumn = 6;
        private static readonly Color PageColor = new Color32(233, 219, 201, 255);
        private static readonly Color FocusedPageColor = new Color32(255, 217, 119, 255);
        private readonly UI_主界面 owner;
        private readonly bool local;
        private readonly GComponent container;
        private readonly GTextField pageLabel;
        private readonly List<Slot> slots = new List<Slot>();
        private Teammate previousTeammate;
        private List<CardRow> previousCards;
        private CardTooltip tooltip;
        private int page;
        private bool advancePage;
        private readonly Stage stage;
        internal GObject Foreground { get; set; }

        internal CurseHud(UI_主界面 owner, GComponent parent) : this(owner, parent, false) { }

        internal CurseHud(UI_主界面 owner, GComponent parent, bool local)
        {
            this.owner = owner;
            this.local = local;
            container = new GComponent { touchable = false, visible = false };
            parent.AddChild(container);
            pageLabel = new GTextField { touchable = false, visible = false, autoSize = AutoSizeType.Both };
            var format = pageLabel.textFormat;
            format.size = 14;
            format.color = PageColor;
            format.outline = 1f;
            format.outlineColor = new Color32(28, 20, 24, 255);
            pageLabel.textFormat = format;
            pageLabel.onClick.Add(() => advancePage = true);
            container.AddChild(pageLabel);
            if (!local)
            {
                stage = Stage.inst;
                stage.afterUpdate += OrderRightBubbles;
            }
        }

        private void OrderRightBubbles()
        {
            if (!container.visible)
                return;
            // FairyGUI resolves its render order during the stage pass. Use that same pass's backdrop order.
            int ceiling = BubbleCeiling();
            foreach (var slot in slots)
                slot.OrderBubble(ceiling);
        }

        private int BubbleCeiling()
        {
            return HudLayout.IsShown(Foreground) ? Foreground.displayObject.renderingOrder - 1 : int.MaxValue;
        }

        internal void Show(Teammate teammate, float edge, float top, float bottom, float scale,
            bool allowHover, Vector2 pointer, float wheel, ControllerBrowse controller)
        {
            List<CardRow> cards;
            teammate.Cards.TryGetValue(CardCategory.Curse, out cards);
            if (!ReferenceEquals(teammate, previousTeammate) || !ReferenceEquals(cards, previousCards))
                Bind(teammate, cards);

            int count = cards == null ? 0 : cards.Count;
            float size = IconSize * scale;
            int bubbleCeiling = BubbleCeiling();
            float pitch = (IconSize + ColumnGap) * scale;
            float capacityHeight = bottom - top;
            float availableWidth = local ? owner.width - edge : edge - Margin;
            int columns = Mathf.Min(MaxColumns, Mathf.FloorToInt((availableWidth + ColumnGap * scale) / pitch));
            int rows = RowsThatFit(capacityHeight, size, pitch);
            if (rows < 1 || columns < 1)
            {
                Hide();
                return;
            }
            if (count == 0)
            {
                page = 0;
                pageLabel.visible = false;
                FinishRetiring(false, edge, top, bottom, size);
                if (slots.Count == 0)
                    Hide();
                else if (tooltip != null)
                    tooltip.Hide();
                return;
            }

            container.visible = true;
            int groupSize = columns * RowsPerColumn;
            bool showPageLabel = (count > groupSize || Math.Min(RowsPerColumn, count) > rows)
                && capacityHeight >= size + PageHeight * scale;
            if (showPageLabel)
                rows = RowsThatFit(capacityHeight - PageHeight * scale, size, pitch);
            int fullGroupPages = PagesFor(RowsPerColumn, rows);
            int pages = count / groupSize * fullGroupPages + PagesFor(Math.Min(RowsPerColumn, count % groupSize), rows);
            page = Mathf.Clamp(page, 0, pages - 1);
            int priorPage = page;
            bool controllerActive = controller != null && controller.Active;
            if (advancePage && controllerActive && pages > 1)
                page = (page + 1) % pages;
            advancePage = false;
            var pageArea = PageArea(count, page, fullGroupPages, groupSize, rows, edge, top, size, pitch);
            if (showPageLabel)
                pageArea.height += PageHeight * scale;
            if (pages > 1 && allowHover && pageArea.Contains(pointer) && !Mathf.Approximately(wheel, 0f))
                page = Mathf.Clamp(page + (wheel < 0f ? 1 : -1), 0, pages - 1);
            var grid = PageArea(count, page, fullGroupPages, groupSize, rows, edge, top, size, pitch);
            int firstColumn = page / fullGroupPages * columns;
            int firstRow = page % fullGroupPages * rows;
            pageLabel.visible = showPageLabel;
            if (showPageLabel)
            {
                pageLabel.text = (page + 1).ToString(CultureInfo.InvariantCulture) + "/" + pages.ToString(CultureInfo.InvariantCulture);
                if (controllerActive && pages > 1)
                {
                    controller.Add(pageLabel, local ? BrowseArea.LocalCurse : BrowseArea.Curse);
                    pageLabel.text += " · 确认翻页";
                }
                pageLabel.color = controllerActive && controller.Focus == pageLabel ? FocusedPageColor : PageColor;
                pageLabel.SetScale(scale, scale);
                pageLabel.SetXY(local ? edge : edge - pageLabel.textWidth * scale, grid.yMax + 3f * scale);
            }

            bool retiring = FinishRetiring(priorPage != page, edge, top, bottom, size);
            Slot hovered = null;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var slot = slots[i];
                if (slot.Index < 0)
                    continue;
                int column = slot.Index / RowsPerColumn - firstColumn;
                int row = slot.Index % RowsPerColumn - firstRow;
                if (column < 0 || column >= columns || row < 0 || row >= rows)
                {
                    slot.Hide();
                    continue;
                }
                if (retiring)
                {
                    if (!Fits(slot, edge, top, bottom, size))
                        slot.Hide();
                }
                else
                {
                    slot.RefreshSuppression();
                slot.Place(local ? edge + column * pitch : edge - size - column * pitch, top + row * pitch, scale);
                }
                slot.RefreshBubble(bubbleCeiling);
                if (controllerActive && slot.Widget.visible)
                    controller.Add(slot.Icon, local ? BrowseArea.LocalCurse : BrowseArea.Curse);
                bool highlighted = hovered == null && allowHover &&
                    slot.Widget.visible && new Rect(slot.Widget.x, slot.Widget.y, size, size).Contains(pointer);
                highlighted |= controllerActive && slot.Widget.visible && controller.Focus == slot.Icon;
                slot.SetHover(highlighted);
                if (highlighted)
                    hovered = slot;
            }

            if (hovered != null)
            {
                if (tooltip == null)
                    tooltip = new CardTooltip(owner) { CurseOpensRight = local };
                tooltip.Show(hovered.Card, new Rect(grid.xMin, hovered.Widget.y, grid.width, size));
            }
            else if (tooltip != null)
            {
                tooltip.Hide();
            }
        }

        private static int RowsThatFit(float available, float size, float pitch)
        {
            if (available < size)
                return 0;
            return Mathf.Min(RowsPerColumn, 1 + Mathf.FloorToInt((available - size) / pitch));
        }

        private static int PagesFor(int items, int limit)
        {
            return (items + limit - 1) / limit;
        }

        private Rect PageArea(int count, int page, int fullGroupPages, int groupSize, int rows,
            float edge, float top, float size, float pitch)
        {
            int groupCount = Math.Min(groupSize, count - page / fullGroupPages * groupSize);
            int groupColumns = PagesFor(groupCount, RowsPerColumn);
            int pageRows = Math.Min(rows, Math.Min(RowsPerColumn, groupCount) - page % fullGroupPages * rows);
            float width = size + (groupColumns - 1) * pitch;
            return new Rect(local ? edge : edge - width, top, width, size + (pageRows - 1) * pitch);
        }

        private void Bind(Teammate teammate, List<CardRow> cards)
        {
            if (previousTeammate != null && (previousTeammate.NetworkId != teammate.NetworkId || previousTeammate.Slot != teammate.Slot))
            {
                for (int i = slots.Count - 1; i >= 0; i--)
                    RemoveAt(i);
                page = 0;
            }
            previousTeammate = teammate;
            previousCards = cards;
            foreach (var slot in slots)
                slot.Index = -1;
            if (cards == null)
                return;
            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                var slot = slots.Find(candidate => candidate.Index < 0 && candidate.Matches(card));
                if (slot == null && card.CursePurified)
                {
                    slot = slots.Find(candidate => candidate.Index < 0 && candidate.CanPurify(card)
                        && (candidate.Card.NetworkUid == 0 || !cards.Exists(entry => entry.NetworkUid == candidate.Card.NetworkUid)));
                }
                if (slot == null)
                {
                    slot = new Slot(container);
                    slots.Add(slot);
                }
                slot.SetCard(card);
                slot.Index = 0;
            }
            int next = 0;
            foreach (var slot in slots)
                if (slot.Index >= 0)
                    slot.Index = next++;
        }

        private bool Fits(Slot slot, float edge, float top, float bottom, float size)
        {
            return local
                ? slot.Widget.visible && slot.Widget.x >= edge - .01f && slot.Widget.x + size <= owner.width + .01f
                    && slot.Widget.y >= top - .01f && slot.Widget.y + size <= bottom + .01f
                : slot.Fits(edge, top, bottom, size);
        }

        private bool FinishRetiring(bool pageChanged, float edge, float top, float bottom, float size)
        {
            bool stillPlaying = false;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var slot = slots[i];
                if (slot.Index >= 0)
                    continue;
                if (pageChanged || !Fits(slot, edge, top, bottom, size) || !slot.PlayRemoval())
                    RemoveAt(i);
                else
                    stillPlaying = true;
            }
            return stillPlaying;
        }

        private void RemoveAt(int index)
        {
            slots[index].Dispose();
            slots.RemoveAt(index);
        }

        internal void Hide()
        {
            if (!container.isDisposed && container.visible)
            {
                container.visible = false;
                foreach (var slot in slots)
                    slot.Hide();
            }
            page = 0;
            advancePage = false;
            if (tooltip != null)
                tooltip.Hide();
        }

        public void Dispose()
        {
            if (stage != null)
                stage.afterUpdate -= OrderRightBubbles;
            if (tooltip != null)
                tooltip.Dispose();
            foreach (var slot in slots)
                slot.StopBubble();
            if (!container.isDisposed)
                container.Dispose();
        }

        private sealed class Slot
        {
            private const int BubbleSortingOffset = 1000;
            internal readonly GComponent Widget = new GComponent();
            private readonly UI_侵蚀 native = UI_侵蚀.CreateInstance();
            private readonly UI_侵蚀图标 icon = (UI_侵蚀图标)UIPackage.CreateObjectFromURL(UI_侵蚀图标.URL, typeof(UI_侵蚀图标));
            internal CardRow Card { get; private set; }
            internal GObject Icon { get { return icon; } }
            internal int Index = -1;
            private bool appeared;
            private bool removing;
            private bool bubbleAttempted;
            private Effect bubble;
            private long bubbleLifetime;
            private float bubbleScale = 1f;
            private ParticleSystemRenderer[] bubbleRenderers;

            internal Slot(GComponent parent)
            {
                Widget.visible = false;
                Widget.touchable = false;
                Widget.SetSize(IconSize, IconSize);
                native.touchable = false;
                native.alpha = 0f;
                Widget.AddChild(native);
                icon.touchable = false;
                float fit = IconSize / Mathf.Max(icon.width, icon.height);
                icon.SetScale(fit, fit);
                icon.SetXY((IconSize - icon.width * fit) * 0.5f + (icon.pivotAsAnchor ? icon.pivotX * icon.width : 0f) * fit,
                    (IconSize - icon.height * fit) * 0.5f + (icon.pivotAsAnchor ? icon.pivotY * icon.height : 0f) * fit);
                Widget.AddChild(icon);
                parent.AddChild(Widget);
            }

            internal bool Matches(CardRow card)
            {
                return Card != null && Card.NetworkUid == card.NetworkUid && Card.CurseFamily == card.CurseFamily;
            }

            internal bool CanPurify(CardRow card)
            {
                return Card != null && !Card.CursePurified && Card.CurseFamily == card.CurseFamily;
            }

            internal void SetCard(CardRow card)
            {
                if (Card == null || Card.IconKey != card.IconKey)
                {
                    Sprite sprite = null;
                    if (!string.IsNullOrEmpty(card.IconKey))
                        Game.Icons.魔卡图标.TryGetValue(card.IconKey, out sprite);
                    Tool.SetLoaderSprite(icon.m_n3, sprite);
                    Tool.SetLoaderSprite(icon.m_n4, sprite);
                }
                Card = card;
                RefreshSuppression();
            }

            internal void RefreshSuppression()
            {
                string page = Card.CurseSuppressed ? "是" : "否";
                if (icon.m_是否无效.selectedPage != page)
                    icon.m_是否无效.selectedPage = page;
                if (!Card.CurseSuppressed)
                    StopBubble();
            }

            internal void Place(float x, float y, float scale)
            {
                Widget.SetXY(x, y);
                Widget.SetScale(scale, scale);
                Widget.visible = true;
                if (!appeared || removing)
                {
                    native.m_消失动效.Stop();
                    native.m_出现动效.Play();
                    appeared = true;
                    removing = false;
                }
                icon.alpha = native.m_诅咒图标.alpha;
            }

            internal void SetHover(bool hovered)
            {
                icon.m_图标是否高亮.selectedPage = hovered ? "是" : "否";
            }

            internal void RefreshBubble(int ceiling)
            {
                if (!Widget.visible || !Card.CurseSuppressed || icon.displayObject.renderingOrder == 0)
                {
                    StopBubble();
                    return;
                }
                if (bubble && !OwnsBubble())
                    StopBubble();
                if (!bubbleAttempted)
                {
                    bubbleAttempted = true;
                    bubble = GlobalFairyEffect.CreateEffect(icon, "泡泡特效：UI侵蚀泡泡+1000");
                    if (bubble)
                    {
                        bubbleLifetime = bubble.生命周期序号;
                        bubbleRenderers = bubble.GetComponentsInChildren<ParticleSystemRenderer>(true);
                    }
                }
                if (!bubble)
                    return;

                // Use the native curse icon's pivot and retain the authored offset of the particle.
                float scale = Widget.scaleX * icon.scaleX;
                if (!Mathf.Approximately(scale, bubbleScale))
                {
                    bubble.设置缩放(scale / bubbleScale);
                    bubbleScale = scale;
                }
                bubble.transform.position = Utils.GetFairyPivotWorldPos(icon, null);
                OrderBubble(ceiling);
            }

            internal void OrderBubble(int ceiling)
            {
                if (!OwnsBubble())
                    return;
                int order = Mathf.Min(icon.displayObject.renderingOrder + BubbleSortingOffset, ceiling);
                foreach (var renderer in bubbleRenderers)
                    if (renderer && renderer.sortingOrder != order)
                        renderer.sortingOrder = order;
            }

            private bool OwnsBubble()
            {
                return bubble && bubble.gameObject.activeInHierarchy && bubble.生命周期序号 == bubbleLifetime;
            }

            internal void StopBubble()
            {
                if (OwnsBubble())
                    bubble.MyDestroy(true);
                bubble = null;
                bubbleRenderers = null;
                bubbleAttempted = false;
                bubbleScale = 1f;
            }

            internal bool Fits(float right, float top, float bottom, float size)
            {
                return Widget.visible && Widget.x + size <= right + 0.01f && Widget.y >= top - 0.01f
                    && Widget.y + size <= bottom + 0.01f;
            }

            internal bool PlayRemoval()
            {
                if (!removing)
                {
                    StopBubble();
                    native.m_出现动效.Stop(true, false);
                    native.m_消失动效.Play();
                    removing = true;
                }
                icon.alpha = native.m_诅咒图标.alpha;
                return native.m_消失动效.playing;
            }

            internal void Hide()
            {
                StopBubble();
                if (!Widget.visible)
                    return;
                native.m_出现动效.Stop(true, false);
                native.m_消失动效.Stop();
                Widget.visible = false;
            }

            internal void Dispose()
            {
                StopBubble();
                Widget.Dispose();
            }
        }
    }
}
