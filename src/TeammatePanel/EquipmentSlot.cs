using System;
using System.Collections.Generic;
using System.Globalization;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class EquipmentSlot
    {
        internal readonly UI_左侧道具 Widget = UI_左侧道具.CreateInstance();
        internal readonly UI_左侧道具悬停框 Glow = UI_左侧道具悬停框.CreateInstance();
        private readonly string emptyLevel;
        private readonly int defaultHint;
        private readonly Color defaultTint;
        private readonly float defaultOpacity;
        private EquipmentDisplay? live;
        private readonly List<EquipmentEffects.Replica> effects = new List<EquipmentEffects.Replica>();
        private readonly List<EquipmentEffects.Replica> events = new List<EquipmentEffects.Replica>();
        private string shownIcon;
        private uint shownLiveIcon;
        private bool iconInitialized;
        private bool highlighted;
        internal int Salvage { get { return live.HasValue ? live.Value.Salvage : -1; } }

        internal CardRow Card { get; private set; }

        internal EquipmentSlot()
        {
            emptyLevel = Widget.m_c等级.selectedPage;
            defaultHint = Widget.m_生效时间提示.selectedIndex;
            defaultTint = Widget.m_道具图标.color;
            defaultOpacity = Widget.m_道具图标.alpha;
            Widget.draggable = false;
            Widget.touchable = false;
            Widget.visible = false;
            Glow.draggable = false;
            Glow.touchable = false;
            Glow.visible = false;
            if (Glow.m_button.HasPage("over"))
                Glow.m_button.selectedPage = "over";
        }

        internal void SetCard(CardRow card)
        {
            bool changedItem = Card == null || card == null || Card.NetworkUid != card.NetworkUid;
            if (changedItem)
            {
                ClearEffects();
                ShowLiveDisplay(null);
            }
            Card = card;
            ShowIcon(live.HasValue ? live.Value.IconAsset : 0u);
            if (!live.HasValue)
                ShowSnapshotDisplay();
        }

        private void ShowIcon(uint asset)
        {
            string icon = Card == null ? null : Card.IconKey;
            if (iconInitialized && shownIcon == icon && shownLiveIcon == asset)
                return;
            Sprite sprite = EquipmentReadout.ResolveIcon(asset);
            if (!sprite && !string.IsNullOrEmpty(icon))
                Game.Icons.道具图标.TryGetValue(icon, out sprite);
            Tool.SetLoaderSprite(Widget.m_道具图标, sprite);
            shownIcon = icon;
            shownLiveIcon = asset;
            iconInitialized = true;
        }

#if DEBUG
        internal void ShowPreviewDisplay(UI_左侧道具 local)
        {
            SetEnhanced(local != null && local.m_格子类型.selectedPage == "强化格");
            ApplyLiveDisplay(Card != null && local != null ? (EquipmentDisplay?)EquipmentDisplay.Read(local) : null);
        }

#endif

        internal void ShowLiveDisplay(EquipmentDisplay? display)
        {
            ApplyLiveDisplay(display);
        }

        internal void SetEnhanced(bool enhanced)
        {
            Widget.m_格子类型.selectedPage = enhanced ? "强化格" : "普通格";
        }

        private void ApplyLiveDisplay(EquipmentDisplay? display)
        {
            float now = Time.realtimeSinceStartup;
            if (display.HasValue)
            {
                var current = display.Value;
                Widget.m_cd遮罩.value = current.Timer.Revision == 0 ? current.Cooldown / 1000f : current.Timer.Fraction(now);
                Widget.m_剩余CD.text = current.Timer.Text(now, current.CooldownText) ?? "";
            }
            UpdateEffects(display.HasValue ? display.Value.Effects : null);
            for (int i = events.Count - 1; i >= 0; i--)
            {
                var effect = events[i];
                if (!effect.OwnsEffect)
                    events.RemoveAt(i);
                else
                {
                    effect.Resize(EffectScale);
                    effect.Follow(Widget);
                }
            }
            if (display.HasValue && live.HasValue && live.Value.Matches(display.Value))
                return;
            var previous = live;
            live = display;
            if (!display.HasValue)
            {
                if (previous.HasValue)
                {
                    Widget.m_cd转好.Stop();
                    Widget.m_存钱罐动效.Stop();
                    Widget.m_合成特效_2.Stop();
                    Widget.m_拾取动效.Stop();
                    Widget.m_拾取特效_2.Stop();
                    ShowSnapshotDisplay();
                }
                return;
            }
            var next = display.Value;
            ShowIcon(next.IconAsset);
            Widget.m_层数.text = next.Count;
            Widget.m_剩余CD.text = next.CooldownText;
            bool cooling = (next.Indicators & EquipmentIndicators.Cooling) != 0;
            Widget.m_是否在CD.selectedPage = cooling ? "True" : "False";
            Widget.m_cd遮罩.min = 0;
            Widget.m_cd遮罩.max = 1;
            Widget.m_cd遮罩.value = next.Timer.Revision == 0 ? next.Cooldown / 1000f : next.Timer.Fraction(now);
            Widget.m_剩余CD.text = next.Timer.Text(now, next.CooldownText) ?? "";
            Widget.m_生效时间提示.selectedIndex = next.Hint < Widget.m_生效时间提示.pageCount ? next.Hint : defaultHint;
            Widget.m_道具图标.grayed = (next.Indicators & EquipmentIndicators.Dimmed) != 0;
            uint tint = next.IconTint;
            Widget.m_道具图标.color = new Color32((byte)tint, (byte)(tint >> 8), (byte)(tint >> 16), (byte)(tint >> 24));
            Widget.m_道具图标.alpha = next.IconOpacity / 255f;
            ShowGrade(next.Grade);
            ShowIconVisibility(next.Visuals);

            var started = next.Indicators & ~(previous.HasValue ? previous.Value.Indicators : EquipmentIndicators.None);
            PlayNotice(new EquipmentNotice { Indicators = started,
                Acquisition = (next.Visuals & ~(previous.HasValue ? previous.Value.Visuals : EquipmentVisuals.None)
                    & EquipmentVisuals.Acquisition) != 0 });
        }

        internal void PlayNotice(EquipmentNotice notice)
        {
            var started = notice.Indicators;
            if ((started & EquipmentIndicators.Triggered) != 0)
                Widget.m_cd转好.Play();
            if ((started & EquipmentIndicators.Bank) != 0)
                Widget.m_存钱罐动效.Play();
            if ((started & EquipmentIndicators.Combined) != 0)
                Widget.m_合成特效_2.Play();
            if ((started & EquipmentIndicators.PickedUp) != 0)
                Widget.m_拾取动效.Play();
            if (notice.Acquisition)
                Widget.m_拾取特效_2.Play();
            if (notice.Effects != null && HudLayout.IsShown(Widget))
                foreach (var state in notice.Effects)
                {
                    var effect = new EquipmentEffects.Replica(Widget, state);
                    events.Add(effect);
                    effect.Resize(EffectScale);
                    effect.Follow(Widget);
                }
        }

        private void ShowSnapshotDisplay()
        {
            ShowIcon(0);
            Widget.m_层数.text = Card == null || Card.Equipment == null ? "" : Card.Equipment.Stacks;
            Widget.m_是否在CD.selectedPage = "False";
            Widget.m_剩余CD.text = "";
            Widget.m_cd遮罩.value = 0;
            Widget.m_生效时间提示.selectedIndex = defaultHint;
            Widget.m_道具图标.grayed = false;
            Widget.m_道具图标.color = defaultTint;
            Widget.m_道具图标.alpha = defaultOpacity;
            ShowGrade(0);
            ShowIconVisibility(EquipmentVisuals.None);
        }

        private void ShowIconVisibility(EquipmentVisuals visuals)
        {
            Widget.m_道具图标.visible = Card != null && (visuals & EquipmentVisuals.HiddenIcon) == 0;
            Widget.m_稀有度.visible = Card != null && (visuals & EquipmentVisuals.HiddenRarity) == 0;
            Widget.m_合成稀有度.visible = Card != null && (visuals & EquipmentVisuals.HiddenCombinedRarity) == 0;
        }

        private void ShowGrade(int liveGrade)
        {
            string level = Card == null ? emptyLevel
                : (liveGrade > 0 ? liveGrade : Card.NativeLevel).ToString(CultureInfo.InvariantCulture);
            if (!Widget.m_c等级.HasPage(level) && Card != null)
                level = Card.NativeLevel.ToString(CultureInfo.InvariantCulture);
            if (Widget.m_c等级.HasPage(level))
                Widget.m_c等级.selectedPage = level;
        }

        private void UpdateEffects(EquipmentEffectState[] wanted)
        {
            if (!HudLayout.IsShown(Widget))
            {
                ClearEffects();
                return;
            }
            for (int index = effects.Count - 1; index >= 0; index--)
            {
                var effect = effects[index];
                if (wanted != null && Array.Exists(wanted, effect.Matches))
                    continue;
                effect.Stop();
                effects.RemoveAt(index);
            }
            if (wanted == null || Widget.displayObject.renderingOrder == 0)
                return;
            foreach (var state in wanted)
            {
                var effect = effects.Find(item => item.Matches(state));
                if (effect == null)
                {
                    effect = new EquipmentEffects.Replica(Widget, state);
                    effects.Add(effect);
                }
                else
                    effect.State = state;
                effect.Resize(EffectScale);
                effect.Follow(Widget);
            }
        }

        internal float EffectScale = 1f;

        internal void ClearEffects()
        {
            foreach (var effect in effects)
                effect.Stop();
            effects.Clear();
            foreach (var effect in events)
                effect.Stop();
            events.Clear();
        }

        internal void Place(bool shown, float y)
        {
            if (shown && !Widget.visible)
                Widget.alpha = 0f;
            Widget.visible = shown;
            if (!shown)
                ClearEffects();
            if (shown)
            {
                Widget.SetXY(0f, y);
                Glow.SetXY((Widget.width - Glow.width) / 2f, y + (Widget.height - Glow.height) / 2f);
                Widget.alpha = Mathf.MoveTowards(Widget.alpha, 1f, Time.unscaledDeltaTime * 12f);
            }
            UpdateGlow();
        }

        internal void Highlight(bool active)
        {
            highlighted = active;
            UpdateGlow();
        }

        private void UpdateGlow()
        {
            Glow.visible = Widget.visible && highlighted;
        }
    }
}
