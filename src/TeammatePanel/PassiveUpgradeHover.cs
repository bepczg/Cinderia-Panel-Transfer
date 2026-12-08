using System.Collections.Generic;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class PassiveUpgradeHover
    {
        private UI_中符文槽发光框 hovered;
        private UI_升级三选一悬浮窗 comparison;
        private bool comparisonTouchable;

        internal bool Update(UI_主界面 hud)
        {
            var active = hud != null && !hud.isDisposed && hud.m_c界面 != null &&
                hud.m_c界面.selectedPage == "升级能力中" && UI_三选一面板.强化中;
            if (!active || InputManager.手柄 || !HudLayout.IsShown(hud.m_左下符文槽))
            {
                Reset();
                return active;
            }

            var stage = Stage.inst;
            var group = hud.m_左下符文槽;
            var pointer = hud.displayObject.GlobalToLocal(stage.touchPosition);
            var nativeTarget = stage.touchTarget == null ? null : stage.touchTarget.gOwner;
            Refresh(hud, group, UI_左下符文组.左下角符文槽发光框列表, pointer, nativeTarget);
            return true;
        }

        internal void Refresh(UI_主界面 hud, UI_左下符文组 group, IReadOnlyList<UI_中符文槽发光框> frames,
            Vector2 pointer, GObject nativeTarget)
        {
            UI_中符文槽发光框 next = null;
            float nearest = float.PositiveInfinity;
            if (frames != null)
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    var frame = frames[i];
                    if (!HudLayout.IsShown(frame) || !frame.touchable)
                        continue;
                    var hitbox = HudLayout.Bounds(hud, frame);
                    if (!hitbox.Contains(pointer))
                        continue;
                    for (var target = nativeTarget; target != null; target = target.parent)
                    {
                        if (target == frame)
                        {
                            next = frame;
                            nearest = -1f;
                            break;
                        }
                    }
                    if (nearest < 0f)
                        break;
                    float distance = (hitbox.center - pointer).sqrMagnitude;
                    if (distance < nearest)
                    {
                        next = frame;
                        nearest = distance;
                    }
                }
            }

            TrackComparison(next == null ? null : group.m_升级悬浮窗);
            if (next == hovered)
                return;
            var prior = hovered;
            hovered = next;
            if (prior != null && !prior.isDisposed)
                prior.onRollOut.Call();
            if (next != null)
                next.onRollOver.Call();
        }

        private void TrackComparison(UI_升级三选一悬浮窗 popup)
        {
            if (comparison == popup)
                return;
            if (comparison != null && !comparison.isDisposed)
                comparison.touchable = comparisonTouchable;
            comparison = popup;
            if (popup != null && !popup.isDisposed)
            {
                comparisonTouchable = popup.touchable;
                popup.touchable = false;
            }
        }

        internal void Reset()
        {
            hovered = null;
            TrackComparison(null);
        }
    }
}
