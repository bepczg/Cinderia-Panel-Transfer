using System;
using System.Collections.Generic;
using System.Reflection;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;

namespace CinderiaCompatibility
{
    internal sealed class CompatibilityNotice : IDisposable
    {
        private readonly Action<string> log;
        private readonly List<string> unavailable = new List<string>();
        private GTextField label;
        private bool shown;
        private float expires;

        internal CompatibilityNotice(Action<string> log) { this.log = log; }

        internal bool Require(string feature, Type type, string name, MemberInfo member)
        {
            return Require(feature, type.Name, name, member != null);
        }

        internal bool Require(string feature, string type, string name, bool exists)
        {
            if (exists)
                return true;
            if (!unavailable.Contains(feature))
                unavailable.Add(feature);
            log("缺失：" + type + "." + name + " → 影响功能：" + feature);
            return false;
        }

        internal void Complete()
        {
            if (unavailable.Count == 0)
                log("自检通过");
        }

        internal void Show(UI_主界面 hud, float offset)
        {
            float now = Time.realtimeSinceStartup;
            if (label != null && (label.isDisposed || now >= expires || label.parent != hud))
                Dispose();
            if (shown || unavailable.Count == 0 || hud == null || hud.isDisposed || !Game.Inst || !Game.局内)
                return;
            label = new GTextField { touchable = false, sortingOrder = 150, autoSize = AutoSizeType.Height, align = AlignType.Center };
            var format = label.textFormat;
            format.size = 22;
            format.color = Color.white;
            format.outline = 2f;
            format.outlineColor = Color.black;
            label.textFormat = format;
            label.SetSize(Mathf.Max(1f, hud.width - 20f), 0f);
            label.SetXY(10f, hud.height * .16f + offset);
            label.text = "灰烬之国版本已变化，以下功能暂不可用：" + string.Join("、", unavailable.ToArray());
            hud.AddChild(label);
            shown = true;
            expires = now + 5f;
        }

        public void Dispose()
        {
            if (label != null && !label.isDisposed)
                label.Dispose();
            label = null;
        }
    }
}
