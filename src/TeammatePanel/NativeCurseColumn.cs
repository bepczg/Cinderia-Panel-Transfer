using System;
using System.Collections.Generic;
using System.Linq;
using FairyGUI;
using HarmonyLib;
using Rogue;
using Rogue.Buffs;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class NativeCurseColumn : IDisposable
    {
        private const float RefreshInterval = 0.15f;
        private static Harmony bubblePatch;
        private static GList hiddenNativeList;
        private static bool installed;
        private static readonly Dictionary<无效侵蚀, List<MagicCard>> observed = new Dictionary<无效侵蚀, List<MagicCard>>();
        private static readonly List<无效侵蚀> expired = new List<无效侵蚀>();

        private static void ReadSuppression(无效侵蚀 __instance, List<MagicCard> ___已无效的侵蚀)
        {
            if (___已无效的侵蚀 != null)
                observed[__instance] = ___已无效的侵蚀;
        }

        internal static bool IsSuppressed(MagicCard card)
        {
            expired.Clear();
            bool suppressed = false;
            foreach (var effect in observed)
            {
                if (effect.Key && effect.Key.isActiveAndEnabled && effect.Key.层数 > 0)
                    suppressed |= effect.Value.Contains(card);
                else
                    expired.Add(effect.Key);
            }
            foreach (var effect in expired)
                observed.Remove(effect);
            return suppressed;
        }
        private readonly CurseHud display;
        private GList list;
        private bool wasVisible;
        private MagicCard_Manager manager;
        private Teammate snapshot;
        private float nextRefresh;

        internal NativeCurseColumn(UI_主界面 hud, GComponent parent)
        {
            display = new CurseHud(hud, parent, true);
        }

        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("侵蚀泡泡与无效化状态", typeof(无效侵蚀), "LogicUpdate", AccessTools.Method(typeof(无效侵蚀), "LogicUpdate"))
                & check.Require("侵蚀泡泡与无效化状态", typeof(无效侵蚀), "已无效的侵蚀", AccessTools.Field(typeof(无效侵蚀), "已无效的侵蚀"))
                & check.Require("侵蚀泡泡与无效化状态", typeof(Tool), "FairyGObjectAlive", AccessTools.Method(typeof(Tool), "FairyGObjectAlive"))
                & check.Require("侵蚀泡泡与无效化状态", typeof(GObject), "displayObject", AccessTools.PropertyGetter(typeof(GObject), "displayObject"));
        }

        internal static void InstallBubbleVisibility()
        {
            bubblePatch = new Harmony("cinderia.coop.teammate-panel.local-curse");
            bubblePatch.Patch(AccessTools.Method(typeof(无效侵蚀), "LogicUpdate"),
                transpiler: new HarmonyMethod(typeof(NativeCurseColumn), "RouteNativeBubbleVisibility"),
                postfix: new HarmonyMethod(typeof(NativeCurseColumn), "ReadSuppression"));
            installed = true;
        }

        internal static void RemoveBubbleVisibility()
        {
            if (bubblePatch != null)
                bubblePatch.UnpatchSelf();
            bubblePatch = null;
            installed = false;
            observed.Clear();
            hiddenNativeList = null;
        }

        private static IEnumerable<CodeInstruction> RouteNativeBubbleVisibility(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(Tool), "FairyGObjectAlive");
            var getDisplayObject = AccessTools.PropertyGetter(typeof(GObject), "displayObject");
            var result = instructions.ToList();
            var iconCheck = Enumerable.Range(0, result.Count - 3)
                .Single(index => result[index].Calls(original) && result[index + 3].Calls(getDisplayObject));
            result[iconCheck].operand =
                AccessTools.Method(typeof(NativeCurseColumn), "StockBubbleVisible");
            return result;
        }

        private static bool StockBubbleVisible(GObject slot)
        {
            // This branch in the stock buff parks the particle while its icon is hidden.
            // The buff still applies the original gameplay suppression.
            return Tool.FairyGObjectAlive(slot) && (hiddenNativeList == null || slot.parent != hiddenNativeList);
        }

        internal void Show(GList source, float left, float top, float bottom, float scale,
            bool allowHover, Vector2 pointer, float wheel, ControllerBrowse controller)
        {
            var current = MagicCard_Manager.Inst;
            if (!installed || source == null || source.isDisposed || !current || current.侵蚀症状列表 == null)
            {
                Restore();
                return;
            }
            if (source != list)
            {
                RestoreNative();
                list = source;
                wasVisible = source.visible;
            }
            hiddenNativeList = list;
            list.visible = false;

            float now = Time.realtimeSinceStartup;
            if (manager != current || snapshot == null || now >= nextRefresh)
            {
                manager = current;
                snapshot = GameSnapshots.ReadLocalCurses(current);
                nextRefresh = now + RefreshInterval;
            }
            display.Show(snapshot, left, top, bottom, scale, allowHover, pointer, wheel, controller);
        }

        internal void Restore()
        {
            display.Hide();
            RestoreNative();
            snapshot = null;
            manager = null;
        }

        private void RestoreNative()
        {
            if (hiddenNativeList == list)
                hiddenNativeList = null;
            if (list != null && !list.isDisposed)
                list.visible = wasVisible;
            list = null;
        }

        public void Dispose()
        {
            Restore();
            display.Dispose();
        }
    }
}
