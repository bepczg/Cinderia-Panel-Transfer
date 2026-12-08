using System;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class BossDistanceHud : IDisposable
    {
        private readonly UI_主界面 hud;
        private UI_侵蚀度图标 widget;
        private GGroup original;
        private float originalAlpha;

        internal BossDistanceHud(UI_主界面 hud)
        {
            this.hud = hud;
        }

        private static Rect Artwork(UI_主界面 hud, UI_侵蚀度图标 widget)
        {
            Rect icon = HudLayout.Bounds(hud, widget.m_n3);
            Rect text = HudLayout.Bounds(hud, widget.m_离boss多远文字);
            Rect timer = HudLayout.Bounds(hud, widget.m_cd图标);
            return HudLayout.Union(HudLayout.Union(icon, text), timer);
        }

        internal void Show(UI_侵蚀度图标 native, Rect latency, Rect status, float scale)
        {
            if (native == null || native.m_离boss多远 == null || native.m_离boss多远文字 == null)
            {
                Restore();
                return;
            }
            if (original != native.m_离boss多远)
            {
                Restore();
                original = native.m_离boss多远;
                originalAlpha = original.alpha;
            }
            original.alpha = 0f;
            string distance = native.m_离boss多远文字.text;
            if (string.IsNullOrEmpty(distance) || native.m_是否显示boss图标.selectedPage == "不显示")
            {
                if (widget != null)
                    widget.visible = false;
                return;
            }
            if (widget == null)
            {
                widget = UI_侵蚀度图标.CreateInstance();
                widget.m_是否显示boss图标.selectedPage = "显示并且没侵蚀";
                widget.m_n0.visible = false;
                widget.touchable = false;
                HudLayout.AddWalletLayer(hud, widget);
            }
            widget.visible = true;
            widget.m_离boss多远文字.text = distance;
            widget.SetScale(scale, scale);
            var bounds = Artwork(hud, widget);
            float right = Mathf.Min(latency.center.x + bounds.width * 0.5f, status.xMin - 6f);
            float left = Mathf.Max(12f, right - bounds.width);
            float top = Mathf.Max(12f, latency.yMin - bounds.height - 5f);
            widget.SetXY(widget.x + left - bounds.xMin, widget.y + top - bounds.yMin);
        }

        internal void Restore()
        {
            if (original != null && !original.isDisposed)
                original.alpha = originalAlpha;
            original = null;
            if (widget != null && !widget.isDisposed)
                widget.visible = false;
        }

        public void Dispose()
        {
            Restore();
            if (widget != null && !widget.isDisposed)
                widget.Dispose();
        }
    }
}
