using System;
using System.Collections.Generic;
using FairyGUI;
using HarmonyLib;
using Rogue;
using Rogue.Global;
using Shared;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal struct EquipmentEffectState
    {
        internal uint Key;
        internal ushort Start;
        internal short OffsetX;
        internal short OffsetY;
        internal short Layer;

        internal bool Matches(EquipmentEffectState other)
        {
            return Key == other.Key && Start == other.Start && OffsetX == other.OffsetX && OffsetY == other.OffsetY && Layer == other.Layer;
        }
    }

    internal static class EquipmentEffects
    {
        internal const int Limit = 4;
        internal const string EnlightenmentAsset = "启迪头环_UI特效";
        internal const short EnlightenmentLayer = 1000;
        private const string HarmonyId = "cinderia.coop.teammate-panel.equipment";
        private static readonly System.Reflection.FieldInfo StockParticles = AccessTools.Field(typeof(Effect), "全部粒子渲染包括关着的");
        private static readonly Dictionary<UI_左侧道具, List<Source>> Sources = new Dictionary<UI_左侧道具, List<Source>>();
        private static readonly List<UI_左侧道具> DisposedSlots = new List<UI_左侧道具>();
        private static readonly Dictionary<GObject, Source> Enlightenment = new Dictionary<GObject, Source>();
        private static UI_技能面板 enlightenmentPanel;
        private static Dictionary<uint, string> catalog;
        private static Harmony harmony;
        private static ushort sequence;
        internal static Action<UI_左侧道具, EquipmentEffectState> PlayOnce;
        private static readonly System.Reflection.MethodInfo StockPlay = AccessTools.Method(typeof(GlobalFairyEffect), "PlayEffect");

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("装备粒子同步", typeof(GlobalFairyEffect), "PlayEffect", StockPlay)
                & check.Require("装备粒子同步", typeof(Effect), "全部粒子渲染包括关着的", StockParticles);
        }

        internal static void Install()
        {
            harmony = new Harmony(HarmonyId);
            var original = StockPlay;
            var observer = new HarmonyMethod(typeof(EquipmentEffects), "Observe");
            harmony.Patch(original, postfix: observer);
        }

        internal static void Remove()
        {
            if (harmony != null)
                harmony.UnpatchSelf();
            harmony = null;
            PlayOnce = null;
            Sources.Clear();
            DisposedSlots.Clear();
            Enlightenment.Clear();
            enlightenmentPanel = null;
        }

        private static void Observe(string __0, GObject __1, Vector2? __2, int __3, Effect __result)
        {
            if (!__result || __1 == null || string.IsNullOrEmpty(__0))
                return;
            var hud = UI_主界面.Inst;
            if (__0 == EnlightenmentAsset)
            {
                var panel = hud == null ? null : hud.m_技能面板;
                if (enlightenmentPanel != panel)
                {
                    Enlightenment.Clear();
                    enlightenmentPanel = panel;
                }
                if (panel != null && (__1 == panel.m_技能键1 || __1 == panel.m_技能键2 || __1 == panel.m_技能键3))
                    Enlightenment[__1] = new Source(__result, default(EquipmentEffectState));
                return;
            }
            var slots = hud == null || hud.m_左侧道具栏相关 == null ? null : hud.m_左侧道具栏相关.所有背包;
            if (slots == null)
                return;
            GObject parent = __1;
            while (parent != null && !(parent is UI_左侧道具))
                parent = parent.parent;
            var slot = parent as UI_左侧道具;
            if (slot == null || !slots.Contains(slot))
                return;
            uint key = AssetKey(__0);
            if (Resolve(key) != __0)
                return;

            if (++sequence == 0)
                sequence++;
            var observed = new Source(__result, new EquipmentEffectState { Key = key, Start = sequence,
                Layer = (short)Mathf.Clamp(__3, short.MinValue, short.MaxValue) }, __1, __2.GetValueOrDefault());
            if (string.IsNullOrEmpty(__result.循环动画)
                && !Array.Exists(__result.GetComponentsInChildren<ParticleSystem>(true), particle => particle.main.loop))
            {
#if DEBUG
                if (PlayOnce != null)
                    PlayOnce(slot, observed.StateOn(slot));
                if (!GameSnapshots.SoloEquipmentPreview)
                    return;
#else
                if (PlayOnce != null)
                    PlayOnce(slot, observed.StateOn(slot));
                return;
#endif
            }
            List<Source> effects;
            if (!Sources.TryGetValue(slot, out effects))
            {
                effects = new List<Source>();
                Sources.Add(slot, effects);
            }
            effects.RemoveAll(source => !source.IsCurrent || source.State.Key == key);
            if (effects.Count >= Limit)
                effects.RemoveAt(0);
            effects.Add(observed);
        }

        private static short QuantizeOffset(float value)
        {
            return (short)Mathf.RoundToInt(Mathf.Clamp(value * 1000f, short.MinValue, short.MaxValue));
        }

        internal static EquipmentEffectState[] Read(UI_左侧道具 slot)
        {
            List<Source> effects;
            if (!Sources.TryGetValue(slot, out effects))
                return null;
            effects.RemoveAll(effect => !effect.IsCurrent);
            if (effects.Count == 0)
            {
                Sources.Remove(slot);
                return null;
            }
            int visible = 0;
            foreach (var effect in effects)
                if (effect.IsAlive)
                    visible++;
            if (visible == 0)
                return null;
            var states = new EquipmentEffectState[visible];
            int index = 0;
            foreach (var effect in effects)
                if (effect.IsAlive)
                    states[index++] = effect.StateOn(slot);
            return states;
        }

        internal static void Prune()
        {
            if (enlightenmentPanel != null && enlightenmentPanel.isDisposed)
            {
                Enlightenment.Clear();
                enlightenmentPanel = null;
            }
            DisposedSlots.Clear();
            foreach (var entry in Sources)
                if (entry.Key.isDisposed || entry.Key.parent == null)
                    DisposedSlots.Add(entry.Key);
            foreach (var slot in DisposedSlots)
                Sources.Remove(slot);
        }

        internal static bool ReadEnlightenment(UI_技能按钮本体 button)
        {
            Source source;
            if (!Enlightenment.TryGetValue(button, out source))
                return false;
            if (!source.IsCurrent)
                Enlightenment.Remove(button);
            // The stock buff temporarily disables the pooled object when a slot is hidden, then reuses it.
            return source.IsAlive && HudLayout.IsShown(button);
        }

        internal static string Resolve(uint key)
        {
            if (catalog == null)
            {
                var definitions = Game.Excel == null ? null : Game.Excel.buffs;
                if (definitions == null)
                    return null;
                catalog = new Dictionary<uint, string>();
                const string keyword = "道具格子特效";
                foreach (var buff in definitions)
                {
                    if (buff == null)
                        continue;
                    if (buff.keyword != null)
                    {
                        foreach (var entry in buff.keyword)
                            if (entry != null && (entry.StartsWith(keyword + "：", StringComparison.Ordinal)
                                || entry.StartsWith(keyword + ":", StringComparison.Ordinal)))
                                Register(entry.Substring(keyword.Length + 1).Trim());
                    }
                    if (buff.script == "潘多拉魔盒" && !string.IsNullOrEmpty(buff.scriptData))
                    {
                        var parameters = buff.scriptData.Split(',');
                        if (parameters.Length >= 3)
                            Register(parameters[2].Trim());
                    }
                    if (buff.script == "属性宝石" && !string.IsNullOrEmpty(buff.effectSpecial))
                        Register(StringUtil.GetStringByName(buff.effectSpecial, "镶嵌特效"));
                    if (buff.script == "神秘蛋" && !string.IsNullOrEmpty(buff.effectSpecial))
                        Register(StringUtil.GetStringByName(buff.effectSpecial, "孵化特效"));
                }
                foreach (var skill in Game.Excel.skills)
                    if (skill != null && skill.keyword != null)
                        Register(StringUtil.GetStringByName(skill.keyword, "放的时候道具放特效"));
                Register("UI道具栏拾取特效");
                Register("回声海螺_UI特效");
                Register("神秘蛋破壳特效");
                Register("祝福铁砧_UI特效");
                Register("潘多拉魔盒_UI特效");
                Register("潘多拉魔盒_变形特效");
                Register("潘多拉魔盒_变形高级特效");
                Register("项链复活闪一下");
                Register(EnlightenmentAsset);
            }
            string name;
            return catalog.TryGetValue(key, out name) ? name : null;
        }

        private static void Register(string name)
        {
            if (!string.IsNullOrEmpty(name))
                catalog[AssetKey(name)] = name;
        }

        internal static uint AssetKey(string name)
        {
            uint hash = 2166136261u;
            foreach (char character in name)
                hash = unchecked((hash ^ character) * 16777619u);
            return hash == 0 ? 1u : hash;
        }

        internal static ParticleSystemRenderer[] Particles(Effect effect)
        {
            var particles = StockParticles == null ? null : StockParticles.GetValue(effect) as ParticleSystemRenderer[];
            return particles ?? effect.GetComponentsInChildren<ParticleSystemRenderer>(true);
        }

        internal static void MoveParticleLayer(ParticleSystemRenderer[] renderers, ref int previous, int next)
        {
            if (renderers == null || previous == next)
                return;
            // Emitters can override the initial FairyGUI order as part of the stock effect.
            foreach (var renderer in renderers)
                if (renderer && renderer.sortingOrder == previous)
                    renderer.sortingOrder = next;
            previous = next;
        }

        private sealed class Source
        {
            private readonly Effect effect;
            private readonly long lifetime;
            private readonly GObject anchor;
            private readonly Vector2 authoredOffset;
            internal readonly EquipmentEffectState State;

            internal Source(Effect effect, EquipmentEffectState state, GObject anchor = null, Vector2 offset = default(Vector2))
            {
                this.effect = effect;
                lifetime = effect.生命周期序号;
                State = state;
                this.anchor = anchor;
                authoredOffset = offset;
            }

            internal EquipmentEffectState StateOn(GObject slot)
            {
                var state = State;
                var offset = authoredOffset;
                if (anchor != slot)
                {
                    var point = anchor.pivot + Vector2.Scale(offset, anchor.size);
                    var relative = slot.displayObject.GlobalToLocal(anchor.displayObject.LocalToGlobal(point)) - slot.pivot;
                    offset = new Vector2(relative.x / Mathf.Max(1f, slot.width), relative.y / Mathf.Max(1f, slot.height));
                    int layer = state.Layer + anchor.displayObject.renderingOrder - slot.displayObject.renderingOrder;
                    state.Layer = (short)Mathf.Clamp(layer, short.MinValue, short.MaxValue);
                }
                state.OffsetX = QuantizeOffset(offset.x);
                state.OffsetY = QuantizeOffset(offset.y);
                return state;
            }

            internal bool IsCurrent
            {
                get { return effect && effect.生命周期序号 == lifetime; }
            }

            internal bool IsAlive
            {
                get { return IsCurrent && effect.gameObject.activeInHierarchy && (anchor == null || !anchor.isDisposed); }
            }
        }

        internal sealed class Replica
        {
            private readonly Effect effect;
            private readonly long lifetime;
            private readonly ParticleSystemRenderer[] renderers;
            private float slotScale = 1f;
            private int particleLayer;
            internal EquipmentEffectState State;

            internal Replica(GObject anchor, EquipmentEffectState state)
            {
                State = state;
                string name = Resolve(state.Key);
                if (name == null || !Game.GetEffect(name, false))
                    return;
                effect = GlobalFairyEffect.PlayEffect(name, anchor, Offset(), state.Layer);
                if (effect)
                {
                    lifetime = effect.生命周期序号;
                    renderers = Particles(effect);
                    particleLayer = anchor.displayObject.renderingOrder + state.Layer;
                }
            }

            internal void Follow(GObject anchor)
            {
                if (!OwnsEffect)
                    return;
                effect.transform.position = Utils.GetFairyPivotWorldPos(anchor, Offset());
                MoveParticleLayer(renderers, ref particleLayer, anchor.displayObject.renderingOrder + State.Layer);
            }

            private Vector2 Offset()
            {
                return new Vector2(State.OffsetX / 1000f, State.OffsetY / 1000f);
            }

            internal bool Matches(EquipmentEffectState state)
            {
                return State.Key == state.Key && State.Start == state.Start;
            }

            internal void Resize(float scale)
            {
                if (!OwnsEffect || Mathf.Approximately(slotScale, scale))
                    return;
                effect.设置缩放(scale / slotScale);
                slotScale = scale;
            }

            internal void Stop()
            {
                if (OwnsEffect)
                    effect.MyDestroy(true);
            }

            internal bool OwnsEffect
            {
                get { return effect && effect.gameObject.activeSelf && effect.生命周期序号 == lifetime; }
            }
        }
    }
}
