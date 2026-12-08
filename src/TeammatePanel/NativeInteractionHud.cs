using FairyGUI;
using UI;

namespace CinderiaTeammatePanel
{
    internal sealed class NativeInteractionHud
    {
        private const int DetailOrder = HudLayout.HoverOutlineOrder + 1;
        private const int ConfirmOrder = DetailOrder + 1;
        // The shop confirmation contains the generic description. The stock card details sit above it.
        private const int EmberOrder = ConfirmOrder + 1;
        private const int MagicOrder = EmberOrder + 1;
        private readonly Foreground equipment = new Foreground(DetailOrder);
        private readonly Foreground magic = new Foreground(MagicOrder);
        private readonly Foreground ember = new Foreground(EmberOrder);
        private readonly Foreground confirm = new Foreground(ConfirmOrder);

        internal void Update(UI_主界面 hud)
        {
            if (!HudLayout.BattleHudVisible(hud) || HudLayout.IsShown(hud.m_黑屏))
            {
                Restore();
                return;
            }
            string screen = hud.m_c界面 == null ? null : hud.m_c界面.selectedPage;
            if (screen != "战斗" && screen != "手柄看属性")
            {
                Restore();
                return;
            }

            equipment.Update(hud, hud.m_道具悬浮窗);
            magic.Update(hud, hud.m_魔卡悬浮窗);
            ember.Update(hud, hud.m_余烬悬浮窗);
            confirm.Update(hud, hud.m_确认按钮_2);
        }

        internal void Restore()
        {
            confirm.Restore();
            ember.Restore();
            magic.Restore();
            equipment.Restore();
        }

        private sealed class Foreground
        {
            private readonly int priority;
            private GObject widget;
            private GGraph originalPosition;
            private int originalOrder;

            internal Foreground(int priority)
            {
                this.priority = priority;
            }

            internal void Update(UI_主界面 hud, GObject target)
            {
                if (!HudLayout.IsShown(target) || target.parent != hud)
                    target = null;
                if (widget != target)
                    Restore();
                if (target == null || target.sortingOrder >= priority)
                    return;

                if (widget == null)
                {
                    widget = target;
                    originalOrder = target.sortingOrder;
                    if (originalOrder == 0)
                    {
                        // A normal child otherwise returns to the end of its layer when its order is reset.
                        originalPosition = new GGraph { visible = false, touchable = false };
                        hud.AddChildAt(originalPosition, hud.GetChildIndex(target));
                    }
                }
                target.sortingOrder = priority;
            }

            internal void Restore()
            {
                if (widget != null && !widget.isDisposed && widget.sortingOrder == priority)
                {
                    widget.sortingOrder = originalOrder;
                    if (originalPosition != null && originalPosition.parent != null && widget.parent == originalPosition.parent)
                    {
                        var parent = originalPosition.parent;
                        parent.SetChildIndexBefore(widget, parent.GetChildIndex(originalPosition));
                    }
                }
                if (originalPosition != null && !originalPosition.isDisposed)
                    originalPosition.Dispose();
                widget = null;
                originalPosition = null;
            }
        }
    }
}
