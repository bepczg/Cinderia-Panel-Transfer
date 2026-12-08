using System;
using System.Collections.Generic;
using FairyGUI;
using Rogue;
using Rogue.Global;
using Shared;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal struct PassiveCooldown
    {
        internal ushort Mask;
        internal LiveTimer Timer;
        internal string Text;

        internal static PassiveCooldown Read(UI_中符文槽按钮 button)
        {
            var progress = button.m_cd遮罩;
            float fraction = progress.max > progress.min ? (float)((progress.value - progress.min) / (progress.max - progress.min)) : 0f;
            return new PassiveCooldown { Mask = float.IsNaN(fraction) ? (ushort)0 : (ushort)Mathf.RoundToInt(Mathf.Clamp01(fraction) * 1000f),
                Text = EquipmentDisplay.CleanText(button.m_cd时间.text) };
        }

        internal void Apply(UI_中符文槽按钮 button)
        {
            button.m_符文在CD.selectedPage = Text != null ? "True" : "False";
            float now = Time.realtimeSinceStartup;
            button.m_cd时间.text = Timer.Text(now, Text) ?? "";
            button.m_cd遮罩.min = 0;
            button.m_cd遮罩.max = 1;
            button.m_cd遮罩.value = Timer.Revision == 0 ? Mask / 1000f : Timer.Fraction(now);
        }
    }

    internal sealed class PassiveHud
    {
        private const int MinimumSlots = 6;
        private const int CollapsedSlots = 9;
        private const float OpenDelay = 0.2f;
        private const float CloseDelay = 0.8f;
        private readonly UI_主界面 owner;
        private readonly GComponent parent;
        private readonly List<Slot> slots = new List<Slot>();
        private readonly UI_中符文槽按钮 overflow;
        private readonly GTextField overflowText;
        private string astrolabeEffect;
        private Rect overflowBounds;
        private bool expanded;
        private bool pointerInside;
        private float changeAt;
        private int playerSlot = -1;

        internal PassiveHud(UI_主界面 owner, GComponent parent)
        {
            this.owner = owner;
            this.parent = parent;
            // Creating a whole rune group resets the game's static 1P rune slot lists.
            overflow = UI_中符文槽按钮.CreateInstance();
            overflowText = new GTextField();
            overflow.touchable = overflowText.touchable = false;
            overflow.visible = overflowText.visible = false;
            parent.AddChild(overflow);
            overflow.AddChild(overflowText);
            var native = owner.m_左下符文槽;
            if (native != null && native.m_省略数字 != null)
            {
                var source = native.m_省略数字;
                var format = new TextFormat();
                format.CopyFrom(source.textFormat);
                overflowText.textFormat = format;
                overflowText.autoSize = source.autoSize;
                overflowText.align = source.align;
                overflowText.verticalAlign = source.verticalAlign;
                overflowText.singleLine = source.singleLine;
            }
            else
            {
                overflowText.textFormat = new TextFormat { size = 28, color = Color.white };
            }
            overflow.m_符文类型.selectedPage = "省略";
            overflow.m_有没有符文.selectedPage = "True";
            overflow.draggable = false;
        }

        internal void Show(UI_左下符文组 group, Teammate teammate, Vector2 pointer, bool allowHover, float now,
            ControllerBrowse controller, CombatLiveFeed liveFeed)
        {
            if (!HudLayout.IsShown(group) || group.m_符文槽上.numChildren < 2 || group.m_符文槽下.numChildren < 2)
            {
                Hide();
                return;
            }
            if (playerSlot != teammate.Slot)
            {
                Hide();
                playerSlot = teammate.Slot;
            }

            List<CardRow> cards;
            teammate.Cards.TryGetValue(CardCategory.Passive, out cards);
            int count = cards == null ? 0 : cards.Count;
            if (teammate.HasBrokenAstrolabe && astrolabeEffect == null)
            {
                // The room trigger applies this buff, which names the shared effect for all three qualities.
                var definition = Game.Excel.GetBuff("随机强化一个被动四");
                astrolabeEffect = definition == null ? "" : definition.effectSpecial ?? "";
            }
            string temporaryEffect = teammate.HasBrokenAstrolabe ? astrolabeEffect : null;
            int total = Math.Max(MinimumSlots, count);
            bool canExpand = total > CollapsedSlots;
            var top = new Row(owner, group.m_符文槽上);
            var bottom = new Row(owner, group.m_符文槽下);
            float width = Mathf.Max(top.WidthNeeded(total / 2 + total % 2), bottom.WidthNeeded(total / 2));
            float available = Mathf.Min(top.First.xMax, bottom.First.xMax) - owner.width * 0.52f;
            float expandedScale = Mathf.Clamp(available / Mathf.Max(1f, width), 0.1f, 1f);

            bool controllerActive = controller != null && controller.Active;
            bool inside = canExpand && (allowHover && HoverArea(top, bottom, total, expandedScale).Contains(pointer)
                || controllerActive && Focused(controller.Focus) != null);
            if (inside != pointerInside)
            {
                pointerInside = inside;
                changeAt = now + (inside ? OpenDelay : CloseDelay);
            }
            if (!canExpand)
                expanded = false;
            else if (now >= changeAt)
                expanded = pointerInside;

            int shown = expanded ? total : Math.Min(total, CollapsedSlots);
            float scale = expanded ? expandedScale : 1f;
            bool wasCollapsed = overflow.visible;
            for (int i = 0; i < total; i++)
            {
                if (i == slots.Count)
                    slots.Add(new Slot(parent));
                var slot = slots[i];
                var row = i % 2 == 0 ? top : bottom;
                if (i < shown)
                {
                    var card = i < count ? cards[i] : null;
                    bool disabled = card != null && card.Slot >= 0 && teammate.PassiveLimit >= 0f
                        && card.Slot >= teammate.PassiveLimit;
                    slot.SetCard(card, teammate.Role, disabled);
                    slot.Place(row.At(i / 2, scale));
                    var cooldown = !disabled && card != null && liveFeed != null
                        ? liveFeed.GetPassiveCooldown(teammate, card) : default(PassiveCooldown);
                    cooldown.Apply(slot.Button);
                }
                slot.Show(i < shown, i >= CollapsedSlots && (canExpand || wasCollapsed));
                slot.UpdateTemporaryEffect(temporaryEffect, scale);
                if (controllerActive && i < shown && slot.Card != null)
                    controller.Add(slot.Button, BrowseArea.Passive);
            }
            for (int i = total; i < slots.Count; i++)
            {
                slots[i].Show(false, i >= CollapsedSlots);
                slots[i].ClearTemporaryEffect();
            }

            overflow.visible = overflowText.visible = canExpand && !expanded
                && group.m_示意符文 != null && group.m_省略数字 != null;
            if (overflow.visible)
            {
                overflowBounds = MirroredCombatHud.ReflectBounds(owner.width, HudLayout.Bounds(owner, group.m_示意符文));
                MirroredCombatHud.PlaceWidget(overflow, overflowBounds);
                overflowText.text = "+" + (total - CollapsedSlots);
                var label = group.m_省略数字;
                var stockLabel = HudLayout.Bounds(owner, label);
                var stockBadge = HudLayout.Bounds(owner, group.m_示意符文);
                // Keep the native text's inset and alignment when reflecting the badge.
                overflowText.SetSize(stockLabel.width / overflow.scaleX, stockLabel.height / overflow.scaleY);
                overflowText.SetXY((stockLabel.xMin - stockBadge.xMin) / overflow.scaleX,
                    (stockLabel.yMin - stockBadge.yMin) / overflow.scaleY);
                parent.SetChildIndex(overflow, parent.numChildren - 1);
            }
        }

        private Rect HoverArea(Row top, Row bottom, int total, float scale)
        {
            int shown = expanded ? total : Math.Min(CollapsedSlots + 1, total);
            float spacing = expanded ? scale : 1f;
            var area = HudLayout.Union(top.First, bottom.First);
            area = HudLayout.Union(area, top.At((shown - 1) / 2, spacing));
            area = HudLayout.Union(area, bottom.At((shown - 2) / 2, spacing));
            if (!expanded && owner.m_左下符文槽.m_示意符文 != null)
                area = HudLayout.Union(area, MirroredCombatHud.ReflectBounds(owner.width,
                    HudLayout.Bounds(owner, owner.m_左下符文槽.m_示意符文)));
            return Rect.MinMaxRect(area.xMin - 5f, area.yMin - 5f, area.xMax + 5f, area.yMax + 5f);
        }

        internal Slot Find(Vector2 pointer)
        {
            foreach (var slot in slots)
            {
                if (slot.Active && slot.Card != null && slot.Bounds.Contains(pointer))
                    return slot;
            }
            return null;
        }

        internal Slot Focused(GObject button)
        {
            if (button != null)
                foreach (var slot in slots)
                    if (slot.Button == button && slot.Active && slot.Card != null)
                        return slot;
            return null;
        }

        internal void CollectOccupiedBounds(List<Rect> occupied)
        {
            foreach (var slot in slots)
            {
                if (slot.Button.visible)
                    occupied.Add(slot.Bounds);
            }
            if (overflow.visible)
                occupied.Add(overflowBounds);
        }

        internal float TooltipTop(float fallback)
        {
            foreach (var slot in slots)
            {
                if (slot.Button.visible)
                    fallback = Mathf.Min(fallback, slot.Bounds.yMin);
            }
            return fallback;
        }

        internal void Hide()
        {
            foreach (var slot in slots)
                slot.Show(false, false);
            ReleaseEffects();
            overflow.visible = overflowText.visible = false;
            pointerInside = expanded = false;
        }

        internal void ReleaseEffects()
        {
            foreach (var slot in slots)
                slot.ClearTemporaryEffect();
        }

        private struct Row
        {
            internal readonly Rect First;
            private readonly float step;

            internal Row(UI_主界面 owner, GList native)
            {
                native.EnsureBoundsCorrect();
                First = MirroredCombatHud.ReflectBounds(owner.width, HudLayout.Bounds(owner, native.GetChildAt(0)));
                var second = MirroredCombatHud.ReflectBounds(owner.width, HudLayout.Bounds(owner, native.GetChildAt(1)));
                step = First.xMax - second.xMax;
                if (step <= 0f)
                    step = First.width + 12f;
            }

            internal float WidthNeeded(int count)
            {
                return First.width + (count - 1) * step;
            }

            internal Rect At(int column, float scale)
            {
                float width = First.width * scale;
                float height = First.height * scale;
                return new Rect(First.xMax - column * step * scale - width,
                    First.center.y - height * 0.5f, width, height);
            }
        }

        internal sealed class Slot
        {
            private const int TemporaryEffectLayer = 100;
            internal readonly UI_中符文槽按钮 Button = UI_中符文槽按钮.CreateInstance();
            private readonly UI_中符文槽发光框 glow = UI_中符文槽发光框.CreateInstance();
            internal CardRow Card { get; private set; }
            internal bool Active { get; private set; }
            internal Rect Bounds { get; private set; }
            private string character;
            private bool disabled;
            private Effect temporaryEffect;
            private bool requestedEffect;
            private long effectLifetime;
            private float effectScale = 1f;
            private int effectLayer;
            private ParticleSystemRenderer[] effectRenderers;

            internal Slot(GComponent parent)
            {
                Button.draggable = false;
                Button.touchable = glow.touchable = false;
                Button.visible = glow.visible = false;
                Button.m_符文类型.selectedPage = "图标";
                Button.m_有没有符文.selectedPage = "False";
                Button.m_是否升级.selectedPage = "未升级";
                Button.m_符文在CD.selectedPage = "False";
                Button.m_显示充能.selectedPage = "false";
                Button.m_是否在状态倒计时.selectedPage = "False";
                Button.m_cd时间.text = "";
                Button.m_充能数.text = "";
                parent.AddChild(Button);
                parent.AddChild(glow);
            }

            internal void SetCard(CardRow card, string role, bool disabled)
            {
                role = role ?? (card == null ? null : card.Role);
                if (character != role)
                {
                    Button.m_主角.selectedPage = role != null && Button.m_主角.HasPage(role) ? role : "小红";
                    character = role;
                }
                if (ReferenceEquals(Card, card) && this.disabled == disabled)
                    return;
                string icon = card == null ? null : card.IconKey;
                if (Card == null || Card.IconKey != icon)
                {
                    Sprite sprite = null;
                    if (!string.IsNullOrEmpty(icon))
                        Game.Icons.魔卡图标.TryGetValue(icon, out sprite);
                    Tool.SetLoaderSprite(Button.m_Icon, sprite);
                }
                Card = card;
                this.disabled = disabled;
                Button.m_有没有符文.selectedPage = card == null ? "False" : disabled ? "失效" : "True";
                Button.m_Icon.grayed = disabled;
                Button.m_是否升级.selectedPage = card == null ? "未升级" :
                    card.Temporary ? "临时升级" : card.Level > 1 ? "已升级" : "未升级";
            }

            internal void UpdateTemporaryEffect(string effectName, float scale)
            {
                var icon = Button.m_Icon;
                if (!Active || Card == null || !Card.Temporary || string.IsNullOrEmpty(effectName)
                    || !HudLayout.IsShown(icon))
                {
                    ClearTemporaryEffect();
                    return;
                }
                if (Button.displayObject.renderingOrder == 0)
                    return;
                if (temporaryEffect && !OwnsTemporaryEffect())
                    ClearTemporaryEffect();
                if (!requestedEffect)
                {
                    requestedEffect = true;
                    temporaryEffect = GlobalFairyEffect.PlayEffect(effectName, Button, null, TemporaryEffectLayer);
                    if (temporaryEffect)
                    {
                        effectLifetime = temporaryEffect.生命周期序号;
                        effectRenderers = EquipmentEffects.Particles(temporaryEffect);
                        effectLayer = Button.displayObject.renderingOrder + TemporaryEffectLayer;
                    }
                }
                if (!OwnsTemporaryEffect())
                    return;

                temporaryEffect.transform.position = Utils.GetFairyPivotWorldPos(icon, null);
                if (!Mathf.Approximately(effectScale, scale))
                {
                    temporaryEffect.设置缩放(scale / effectScale);
                    effectScale = scale;
                }
                EquipmentEffects.MoveParticleLayer(effectRenderers, ref effectLayer,
                    Button.displayObject.renderingOrder + TemporaryEffectLayer);
            }

            private bool OwnsTemporaryEffect()
            {
                return temporaryEffect && temporaryEffect.gameObject.activeSelf
                    && temporaryEffect.生命周期序号 == effectLifetime;
            }

            internal void ClearTemporaryEffect()
            {
                if (OwnsTemporaryEffect())
                    temporaryEffect.MyDestroy(true);
                temporaryEffect = null;
                effectRenderers = null;
                requestedEffect = false;
                effectScale = 1f;
            }

            internal void Place(Rect bounds)
            {
                if (Bounds == bounds)
                    return;
                Bounds = bounds;
                MirroredCombatHud.PlaceWidget(Button, bounds);
                MirroredCombatHud.PlaceWidget(glow, bounds);
            }

            internal void Show(bool active, bool animated)
            {
                if (Active == active && (active || !Button.visible || animated))
                    return;
                Active = active;
                Button.m_展开动效.Stop();
                Button.m_收缩动效.Stop();
                if (active)
                {
                    Button.alpha = 1f;
                    Button.visible = true;
                    if (animated)
                        Button.m_展开动效.Play();
                }
                else
                {
                    Highlight(false);
                    if (animated)
                        Button.m_收缩动效.Play(() => { if (!Active) Button.visible = false; });
                    else
                        Button.visible = false;
                }
            }

            internal void Highlight(bool enabled)
            {
                Button.m_button.selectedPage = enabled ? "over" : "up";
                Button.m_是否发光.selectedPage = enabled ? "是" : "否";
                glow.m_button.selectedPage = enabled ? "over" : "up";
                glow.visible = enabled;
            }
        }
    }
}
