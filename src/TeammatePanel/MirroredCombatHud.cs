using System;
using System.Collections.Generic;
using FairyGUI;
using Rogue;
using Rogue.Units;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class MirroredCombatHud : IDisposable
    {
        private const int SkillCount = 8;
        private const float TooltipMargin = 10f;
        private readonly SkillSlot[] slots = new SkillSlot[SkillCount];
        private readonly TeammateSkillReadyHud skillReady = new TeammateSkillReadyHud();
        private UI_主界面 owner;
        private GComponent container;
        private GComponent hoverOutlines;
        private PassiveHud passives;
        private UI_生命条 health;
        private CardTooltip skillTip;
        private MagicCardTooltip magicTip;
        private UI_属性提示框 healthTip;
        private SkillSlot hoveredSkill;
        private PassiveHud.Slot hoveredPassive;
        private string lastHealthDescription;
        private Teammate lastTeammate;
        private Rect healthBounds;

        internal void Show(Teammate teammate, bool allowHover, bool nativeHealthVisible, ControllerBrowse controller,
            CombatLiveFeed liveFeed)
        {
            var hud = UI_主界面.Inst;
            if (!HudLayout.BattleHudVisible(hud))
            {
                Hide();
                return;
            }

            if (owner != hud || container == null || container.isDisposed)
                Attach(hud);

            container.visible = true;
            hoverOutlines.visible = true;
            UpdateSkillSlots(hud.m_技能面板, teammate);
#if !NO_SKILL_SYNC
            UpdateSkillDisplays(hud.m_技能面板, teammate, liveFeed);
            skillReady.Update(hud, teammate, liveFeed);
#endif
            if (nativeHealthVisible)
                health.visible = false;
            else
                UpdateHealth(hud.m_状态条, teammate.Character);

            Vector2 pointer = allowHover ? hud.displayObject.GlobalToLocal(Stage.inst.touchPosition) : Vector2.zero;
            bool controllerActive = controller != null && controller.Active;
            SkillSlot target = allowHover ? SkillAt(pointer) : controllerActive ? RegisterSkills(controller) : null;
            if (teammate.HasBuild)
                passives.Show(hud.m_左下符文槽, teammate, pointer, allowHover && target == null, Time.unscaledTime, controller, liveFeed);
            else
                passives.Hide();
            var passive = target != null ? null : allowHover ? passives.Find(pointer) :
                controllerActive ? passives.Focused(controller.Focus) : null;
            UpdateSkillHover(target, passive, controllerActive);
            bool overHealth = allowHover && target == null && passive == null && health.visible && healthBounds.Contains(pointer);
            UpdateHealthHover(overHealth);
        }

        internal void CollectOccupiedBounds(List<Rect> occupied)
        {
            if (container == null || container.isDisposed || !container.visible)
                return;
            if (health.visible)
                occupied.Add(healthBounds);
            foreach (var slot in slots)
            {
                if (slot.Button.visible)
                    occupied.Add(slot.Bounds);
            }
            passives.CollectOccupiedBounds(occupied);
        }

        private void Attach(UI_主界面 hud)
        {
            Dispose();
            owner = hud;
            container = new GComponent();
            container.touchable = false;
            hud.AddChild(container);
            hoverOutlines = new GComponent { touchable = false, sortingOrder = HudLayout.HoverOutlineOrder };
            hud.AddChild(hoverOutlines);

            for (int index = 0; index < slots.Length; index++)
            {
                var slot = new SkillSlot();
                container.AddChild(slot.Button);
                hoverOutlines.AddChild(slot.Glow);
                slots[index] = slot;
            }

            health = UI_生命条.CreateInstance();
            health.touchable = false;
            health.visible = false;
            var healthSurface = health.displayObject as Container;
            if (healthSurface != null)
                healthSurface.clipRect = new Rect(0f, 0f, health.width, health.height);
            container.AddChild(health);
            passives = new PassiveHud(hud, container);
        }

        private void UpdateSkillSlots(UI_技能面板 panel, Teammate teammate)
        {
            if (!ReferenceEquals(lastTeammate, teammate))
            {
                var mapped = MapActions(teammate);
                for (int index = 0; index < slots.Length; index++)
                {
                    if (lastTeammate != null && lastTeammate.NetworkId != teammate.NetworkId)
                        slots[index].SetLiveDisplay(null);
                    slots[index].SetCard(mapped[index]);
                }
                lastTeammate = teammate;
            }

            if (!teammate.HasBuild || !Shown(panel))
            {
                foreach (var slot in slots)
                    slot.Place(owner, null, null);
                return;
            }

            slots[0].Place(owner, panel.m_左键, panel.m_左键外发光);
            slots[1].Place(owner, panel.m_右键, panel.m_右键外发光);
            slots[2].Place(owner, panel.m_技能键1, panel.m_技能键1外发光, true);
            slots[3].Place(owner, panel.m_技能键2, panel.m_技能键2外发光, true);
            slots[4].Place(owner, panel.m_技能键3, panel.m_技能键3外发光, true);
            slots[5].Place(owner, panel.m_求援键, panel.m_求援键外发光, useHiddenSource: true);
            slots[6].Place(owner, panel.m_冲刺图标, panel.m_冲刺外发光, useHiddenSource: true);
            slots[7].Place(owner, panel.m_换弹图标, panel.m_换弹外发光, useHiddenSource: true);
        }

        private void UpdateSkillDisplays(UI_技能面板 panel, Teammate teammate, CombatLiveFeed liveFeed)
        {
            if (!Shown(panel))
                return;
            float now = Time.realtimeSinceStartup;
            for (int index = 0; index < SkillDisplay.SlotCount; index++)
            {
                var slot = slots[index];
                SkillDisplay? display = null;
                if (slot.Button.visible && slot.Card != null)
                {
#if DEBUG
                    var source = SkillDisplay.NativeButton(panel, index);
                    if (teammate.IsPreview && source != null)
                        display = SkillDisplay.Read(source, slot.Card.NetworkUid);
                    else
#endif
                    if (liveFeed != null)
                        display = liveFeed.GetSkill(teammate, slot.Card, index);
                }
                slot.SetNetworkDisplay(display, now);
            }
        }

        internal static CardRow[] MapActions(Teammate teammate)
        {
            var mapped = new CardRow[SkillCount];
            List<CardRow> active;
            if (!teammate.Cards.TryGetValue(CardCategory.Active, out active))
                return mapped;

            foreach (var card in active)
            {
                int index = card.ActionSlot;
                if (index >= 0 && index < mapped.Length && (mapped[index] == null || card.Level >= mapped[index].Level))
                    mapped[index] = card;
            }

            return mapped;
        }

        private void UpdateHealth(UI_状态条 status, Character character)
        {
            if (!Shown(status) || !Shown(status.m_hpBar) || !character || character.Health == null || character.HpMax <= 0f)
            {
                health.visible = false;
                return;
            }

            float maximum = character.HpMax;
            float hp = Mathf.Clamp(character.Health.VisualHp, 0f, maximum);
            float shield = Mathf.Max(0f, character.护盾值);
            WriteHealth(MirrorBounds(owner, status.m_hpBar), hp, maximum, shield);
        }

        private void WriteHealth(Rect bounds, float hp, float maximum, float shield)
        {
            healthBounds = bounds;
            PlaceWidget(health, healthBounds);
            health.visible = true;
            health.max = Mathf.CeilToInt(Mathf.Max(maximum, hp + shield));
            health.min = 0;
            health.value = hp;
            health.m_护盾条.max = health.max;
            health.m_护盾条.min = 0;
            health.m_护盾条.value = hp + shield;
            health.m_血量值.text = Mathf.CeilToInt(hp) + "/" + Mathf.CeilToInt(maximum);
            health.m_血量值.visible = true;
            health.m_护盾值.text = "+" + Mathf.CeilToInt(shield);
            health.m_护盾值.visible = shield > 0f;
            lastHealthDescription = "生命 " + health.m_血量值.text + "\n护盾 " + Mathf.CeilToInt(shield);
        }

        private SkillSlot SkillAt(Vector2 pointer)
        {
            foreach (var slot in slots)
            {
                if (slot.Button.visible && slot.Card != null && slot.Bounds.Contains(pointer))
                    return slot;
            }
            return null;
        }

        private SkillSlot RegisterSkills(ControllerBrowse controller)
        {
            SkillSlot focused = null;
            foreach (var slot in slots)
            {
                if (!slot.Button.visible || slot.Card == null)
                    continue;
                controller.Add(slot.Button, BrowseArea.Skill);
                if (controller.Focus == slot.Button)
                    focused = slot;
            }
            return focused;
        }

        private void UpdateSkillHover(SkillSlot target, PassiveHud.Slot passive, bool controller)
        {
            if (hoveredSkill != target)
            {
                if (hoveredSkill != null)
                    hoveredSkill.Highlight(false);
                hoveredSkill = target;
                if (target != null)
                    target.Highlight(true);
            }
            if (hoveredPassive != passive)
            {
                if (hoveredPassive != null)
                    hoveredPassive.Highlight(false);
                hoveredPassive = passive;
                if (passive != null)
                    passive.Highlight(true);
            }

            var card = target != null ? target.Card : passive != null ? passive.Card : null;
            bool magic = card != null && card.Data != null && card.Data.kind == "技能";
            if (!magic && magicTip != null)
                magicTip.Hide();
            if ((magic || card == null) && skillTip != null)
                skillTip.Fade(false);
            if (card == null)
                return;
            Rect anchor = target != null ? target.Bounds : passive.Bounds;
            var gear = HudLayout.FirstEquipmentSlot(owner);
            if (gear != null)
                anchor.xMax = Mathf.Min(anchor.xMax, owner.width - HudLayout.Bounds(owner, gear).xMax - TooltipMargin);
            if (passive != null)
                anchor.yMin = passives.TooltipTop(anchor.yMin);
            if (magic)
            {
                if (magicTip == null)
                    magicTip = new MagicCardTooltip(owner);
                magicTip.Show(card, anchor);
            }
            else
            {
                if (skillTip == null)
                    skillTip = new CardTooltip(owner);
                skillTip.Show(card, anchor, controller);
            }
        }

        private void UpdateHealthHover(bool over)
        {
            if (!over)
            {
                Fade(healthTip, false);
                return;
            }

            if (healthTip == null)
            {
                healthTip = UI_属性提示框.CreateInstance();
                healthTip.touchable = false;
                healthTip.alpha = 0f;
                healthTip.visible = false;
                healthTip.m_四维底.visible = false;
                healthTip.m_详细属性底.visible = true;
                healthTip.m_当前属性.visible = false;
                healthTip.m_属性点描述.visible = false;
                healthTip.m_属性名.text = "生命与护盾";
                container.AddChild(healthTip);
            }

            healthTip.m_描述.text = lastHealthDescription;
            PlaceTooltip(healthTip, healthBounds);
            Fade(healthTip, true);
        }

        private void PlaceTooltip(GObject tooltip, Rect anchor)
        {
            float available = Mathf.Max(1f, owner.width - TooltipMargin * 2f);
            float scale = Mathf.Min(1f, available / Mathf.Max(1f, tooltip.width));
            tooltip.SetScale(scale, scale);
            float width = tooltip.width * scale;
            float height = tooltip.height * scale;
            float x = Mathf.Clamp(anchor.xMax - width, TooltipMargin,
                Mathf.Max(TooltipMargin, owner.width - width - TooltipMargin));
            float top = anchor.y;
            if (health.visible && x < healthBounds.xMax && x + width > healthBounds.xMin)
                top = Mathf.Min(top, healthBounds.yMin);
            float y = Mathf.Max(TooltipMargin, top - height - TooltipMargin);
            tooltip.SetXY(x, y);
        }

        private static void Fade(GObject widget, bool show)
        {
            if (widget == null)
                return;
            widget.alpha = Mathf.MoveTowards(widget.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 12f);
            widget.visible = show || widget.alpha > 0f;
        }

        private static void ResetTooltip(GObject widget)
        {
            if (widget != null)
            {
                widget.alpha = 0f;
                widget.visible = false;
            }
        }

        private static bool Shown(GObject widget)
        {
            return widget != null && !widget.isDisposed && widget.onStage && widget.visible;
        }

        internal static Rect ReflectBounds(float width, Rect local)
        {
            return new Rect(width - local.xMax, local.y, local.width, local.height);
        }

        private static Rect MirrorBounds(UI_主界面 hud, GObject source)
        {
            if (!source.onStage && source.parent != null)
            {
                // The local player's support button may be hidden by its controller while the teammate can use theirs.
                var parent = source.parent;
                var origin = new Vector2(source.xMin, source.yMin);
                var far = origin + new Vector2(source.width * source.scaleX, source.height * source.scaleY);
                var start = hud.GlobalToLocal(parent.LocalToGlobal(origin));
                var end = hud.GlobalToLocal(parent.LocalToGlobal(far));
                return ReflectBounds(hud.width, Rect.MinMaxRect(Mathf.Min(start.x, end.x), Mathf.Min(start.y, end.y),
                    Mathf.Max(start.x, end.x), Mathf.Max(start.y, end.y)));
            }
            return ReflectBounds(hud.width, HudLayout.Bounds(hud, source));
        }

        internal static void PlaceWidget(GObject widget, Rect rect)
        {
            if (widget.pivotX != 0f || widget.pivotY != 0f || widget.pivotAsAnchor)
                widget.SetPivot(0f, 0f, false);
            widget.SetScale(rect.width / Mathf.Max(1f, widget.width), rect.height / Mathf.Max(1f, widget.height));
            widget.SetXY(rect.x, rect.y);
        }

        private static void SetPage(Controller controller, string page)
        {
            if (controller != null && !string.IsNullOrEmpty(page) && controller.HasPage(page))
                controller.selectedPage = page;
        }

        internal void Hide()
        {
            skillReady.Hide();
            StopSkillEffects();
            if (container != null && !container.isDisposed)
            {
                container.visible = false;
                if (hoverOutlines != null && !hoverOutlines.isDisposed)
                    hoverOutlines.visible = false;
                if (hoveredSkill != null)
                    hoveredSkill.Highlight(false);
                if (hoveredPassive != null)
                    hoveredPassive.Highlight(false);
                if (skillTip != null)
                    skillTip.Hide();
                if (magicTip != null)
                    magicTip.Hide();
                passives.Hide();
                ResetTooltip(healthTip);
            }
            else if (passives != null)
                passives.ReleaseEffects();
            hoveredSkill = null;
            hoveredPassive = null;
        }

        public void Dispose()
        {
            skillReady.Dispose();
            StopSkillEffects();
            if (passives != null)
                passives.ReleaseEffects();
            if (container != null && !container.isDisposed)
                container.Dispose();
            if (hoverOutlines != null && !hoverOutlines.isDisposed)
                hoverOutlines.Dispose();
            if (skillTip != null)
                skillTip.Dispose();
            if (magicTip != null)
                magicTip.Dispose();
            owner = null;
            container = null;
            hoverOutlines = null;
            health = null;
            skillTip = null;
            magicTip = null;
            passives = null;
            healthTip = null;
            hoveredSkill = null;
            hoveredPassive = null;
            lastTeammate = null;
            Array.Clear(slots, 0, slots.Length);
        }

        private void StopSkillEffects()
        {
            foreach (var slot in slots)
                if (slot != null)
                    slot.StopEnlightenment();
        }

        private sealed class SkillSlot
        {
            internal readonly UI_技能按钮本体 Button = UI_技能按钮本体.CreateInstance();
            internal readonly UI_技能按钮外发光 Glow = UI_技能按钮外发光.CreateInstance();
            internal CardRow Card;
            internal Rect Bounds;
            private string iconKey;
            private bool highlighted;
            private SkillDisplay? live;
            private EquipmentEffects.Replica enlightenment;

            internal SkillSlot()
            {
                Button.draggable = false;
                Button.touchable = false;
                Button.visible = false;
                Glow.touchable = false;
                Glow.visible = false;
                default(SkillDisplay).Apply(Button);
            }

            internal void SetCard(CardRow card)
            {
                Card = card;
                string icon = card == null ? null : card.IconKey;
                if (iconKey != icon)
                {
                    Sprite sprite = null;
                    if (!string.IsNullOrEmpty(icon))
                        Game.Icons.魔卡图标.TryGetValue(icon, out sprite);
                    Tool.SetLoaderSprite(Button.m_Icon, sprite);
                    iconKey = icon;
                }
                int level = card == null ? 0 : card.Level;
                Button.m_等级.selectedIndex = Mathf.Clamp(level, 0, Button.m_等级.pageCount - 1);
            }

            internal void SetLiveDisplay(SkillDisplay? current)
            {
                ApplyLiveDisplay(current);
                UpdateEnlightenment(current.GetValueOrDefault().Enlightened);
            }

            private void ApplyLiveDisplay(SkillDisplay? current)
            {
                if (!current.HasValue && !live.HasValue)
                    return;
                if (current.HasValue && live.HasValue && !current.Value.Changed(live.Value))
                    return;
                current.GetValueOrDefault().Apply(Button);
                live = current;
            }

            internal void SetNetworkDisplay(SkillDisplay? current, float now)
            {
                ApplyLiveDisplay(current);
                if (current.HasValue)
                    current.Value.ApplyClock(Button, now);
                UpdateEnlightenment(current.GetValueOrDefault().Enlightened);
            }

            private void UpdateEnlightenment(bool shown)
            {
                if (!shown || !HudLayout.IsShown(Button) || Button.displayObject.renderingOrder == 0)
                {
                    StopEnlightenment();
                    return;
                }
                if (enlightenment == null)
                    enlightenment = new EquipmentEffects.Replica(Button, new EquipmentEffectState
                    {
                        Key = EquipmentEffects.AssetKey(EquipmentEffects.EnlightenmentAsset),
                        Layer = EquipmentEffects.EnlightenmentLayer
                    });
                enlightenment.Follow(Button);
            }

            internal void StopEnlightenment()
            {
                if (enlightenment != null)
                    enlightenment.Stop();
                enlightenment = null;
            }

            internal void Place(UI_主界面 hud, UI_技能按钮本体 source, UI_技能按钮外发光 sourceGlow,
                bool showEmpty = false, bool useHiddenSource = false)
            {
                bool hasAnchor = Shown(source) || (useHiddenSource && source != null && !source.isDisposed && source.parent != null);
                Button.visible = (Card != null || showEmpty) && hasAnchor;
                if (!Button.visible)
                {
                    StopEnlightenment();
                    Glow.visible = false;
                    return;
                }

                SetPage(Button.m_按键, source.m_按键.selectedPage);
                if (!useHiddenSource || Card == null || Card.ActionSlot < 6)
                    SetPage(Button.m_操作类型, source.m_操作类型.selectedPage);
                SetPage(Button.m_手柄是否被激活, source.m_手柄是否被激活.selectedPage);
                Button.m_键鼠按键.visible = false;
                Button.m_手柄按键.visible = false;
                Button.m_手柄未被呼出遮罩.visible = false;
                Button.m_Icon.visible = Card != null;
                Button.m_没技能的时候底.visible = Card == null;
                Bounds = MirrorBounds(hud, source);
                PlaceWidget(Button, Bounds);
                if (sourceGlow != null && !sourceGlow.isDisposed)
                {
                    SetPage(Glow.m_按键类型, sourceGlow.m_按键类型.selectedPage);
                    PlaceWidget(Glow, MirrorBounds(hud, sourceGlow));
                }
                else
                {
                    float width = Glow.width * Bounds.width / Mathf.Max(1f, Button.width);
                    float height = Glow.height * Bounds.height / Mathf.Max(1f, Button.height);
                    PlaceWidget(Glow, new Rect(Bounds.center.x - width * 0.5f, Bounds.center.y - height * 0.5f, width, height));
                }
                Glow.visible = highlighted;
            }

            internal void Highlight(bool on)
            {
                highlighted = on;
                SetPage(Button.m_button, on ? "over" : "up");
                SetPage(Glow.m_button, on ? "over" : "up");
                Glow.visible = on && Button.visible;
            }
        }

    }
}
