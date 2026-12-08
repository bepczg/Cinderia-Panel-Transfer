using System;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace CinderiaWalletTransfer
{
    internal sealed class TransferView : IDisposable
    {
        private const float Width = 556f;
        private const float Height = 280f;
        private const float Padding = 28f;
        private const float FooterBottom = 26f;
        private const float FooterContentInset = 10f;
        private const int AmountFontSize = 42;
        private const float WalletIconRatio = 26f / 24f;
        private const float WalletGapRatio = (31f - 26f) / 24f;
        private static readonly Color Neutral = new Color32(204, 204, 204, 255);
        private static readonly Color Loss = new Color32(229, 92, 92, 255);
        private readonly UI_主界面 owner;
        private readonly GComponent layer = new GComponent { sortingOrder = 2000 };
        private readonly GComponent modal = new GComponent();
        private readonly GComponent panel = new GComponent();
        private readonly GComponent body = new GComponent();
        private readonly GComponent titleRow = new GComponent { touchable = false };
        private readonly GComponent amountRow = new GComponent { touchable = false };
        private readonly GComponent localRow = new GComponent { touchable = false };
        private readonly GComponent peerRow = new GComponent { touchable = false };
        private readonly GComponent hint = new GComponent { touchable = false };
        private readonly GComponent hintRow = new GComponent { touchable = false };
        private readonly GComponent pop = new GComponent { touchable = false };
        private readonly GGraph shade, hintFill;
        private readonly UI_按键显示确认按钮 confirm, cancel, hold;
        private readonly GComponent confirmRow, cancelRow;
        private readonly GImage panelBackdrop, hintBackdrop;
        private readonly float hintGap;
        private readonly GLoader titleAvatar, titleIcon, amountIcon, localAvatar, peerAvatar, resultAvatar, resultIcon;
        private readonly GLoader hintAvatar, hintResource;
        private readonly GTextField title, amount, localBefore, localAfter, peerBefore, peerAfter, hintLabel,
            hintVerb, result, resultAmount;
        private readonly GComponent minus, plus, minusLarge, plusLarge, submit, dismiss;
        private readonly GComponent[] buttons;
        private readonly GImage hoverBorder;
        private readonly UI_联机队友状态条 portraits;
        private readonly UI_资源组件 wallet;
        private float popStarted, popDuration, popFade;
        private Currency? hintCurrency;
        private string hintRecipientRole;
        private int hintRecipientNumber;

        internal TransferView(UI_主界面 owner, Action<int> change, Action send, Action close)
        {
            this.owner = owner;
            portraits = UI_联机队友状态条.CreateInstance();
            wallet = UI_资源组件.CreateInstance();
            var walletText = wallet.m_数值.textFormat;
            // Constructing a card picker replaces the game's static, interactive picker instance.
            var chooser = owner.m_二选一面板;
            var headingText = chooser == null ? walletText : chooser.m_标题.textFormat;
            int feedbackSize = chooser == null ? 22 : chooser.m_选项1.m_Text1.textFormat.size;
            var tooltip = UI_商店通用悬浮窗.CreateInstance();
            var buttonSkin = UI_通用按钮.CreateInstance();
            var buttonText = buttonSkin.m_title.textFormat;
            var prompt = CreatePromptTemplate();
            prompt.m_干什么.selectedPage = "购买";
            prompt.m_是否有悬浮窗.selectedPage = "false";
            SetKey(prompt.m_按键显示确认按钮, "F");
            var purchaseKey = prompt.m_按键显示确认按钮.displayObject.GetBounds(prompt.displayObject);
            hintGap = Mathf.Clamp(prompt.m_文本.x - purchaseKey.xMax, 3f, 8f);
            owner.AddChild(layer);
            layer.AddChild(modal);
            // FairyGUI sibling order does not cover Unity particles attached to the HUD camera.
            var modalOrder = modal.displayObject.gameObject.AddComponent<SortingGroup>();
            modalOrder.sortAtRoot = true;
            modalOrder.sortingOrder = short.MaxValue;
            shade = Block(modal, new Color32(9, 8, 12, 184), 0, 0, 1, 1);
            shade.touchable = true;
            modal.AddChild(panel);
            panel.SetSize(Width, Height);
            panel.opaque = true;
            panelBackdrop = tooltip.m_n4;
            DetachNative(panelBackdrop);
            Attach(panel, panelBackdrop, 0, 0, Width, Height);
            Attach(panel, body, 0, 0, Width, Height);
            body.AddChild(titleRow);
            title = RowText(titleRow, headingText, 31, Neutral);
            titleAvatar = Image(titleRow, 0, 0, 34, 36);
            titleIcon = Image(titleRow, 0, 0, 26, 26);
            body.AddChild(amountRow);
            amount = RowText(amountRow, walletText, AmountFontSize, walletText.color);
            float amountIconSize = AmountFontSize * WalletIconRatio;
            amountIcon = Image(amountRow, 0, 0, amountIconSize, amountIconSize);
            const float stepWidth = 76f, stepGap = 9f, stepHeight = 38f, stepY = 76f;
            float innerStep = Padding + stepWidth + stepGap;
            minusLarge = Button(buttonSkin, "−100", Padding, stepY, stepWidth, stepHeight, () => change(-100));
            minus = Button(buttonSkin, "−10", innerStep, stepY, stepWidth, stepHeight, () => change(-10));
            plus = Button(buttonSkin, "+10", Width - innerStep - stepWidth, stepY, stepWidth, stepHeight, () => change(10));
            plusLarge = Button(buttonSkin, "+100", Width - Padding - stepWidth, stepY, stepWidth, stepHeight, () => change(100));
            Block(body, new Color32(109, 83, 58, 138), Padding, 129, Width - Padding * 2f, 1);
            body.AddChild(localRow);
            body.AddChild(peerRow);
            localAvatar = Image(localRow, 0, 0, 34, 36);
            peerAvatar = Image(peerRow, 0, 0, 34, 36);
            localBefore = RowText(localRow, walletText, 22, walletText.color);
            peerBefore = RowText(peerRow, walletText, 22, walletText.color);
            RowText(localRow, headingText, 21, Neutral).text = "→";
            RowText(peerRow, headingText, 21, Neutral).text = "→";
            localAfter = RowText(localRow, walletText, 25, Loss);
            peerAfter = RowText(peerRow, walletText, 25, walletText.color, true);
            Block(body, new Color32(109, 83, 58, 110), Padding, 188, Width - Padding * 2f, 1);
            const float footerWidth = 192f, footerHeight = 54f, footerY = Height - FooterBottom - footerHeight;
            dismiss = Button(buttonSkin, "", Width * .25f - footerWidth * .5f, footerY, footerWidth, footerHeight, close);
            submit = Button(buttonSkin, "", Width * .75f - footerWidth * .5f, footerY, footerWidth, footerHeight, send);
            cancelRow = ButtonContent(dismiss, buttonText, "取消", out cancel);
            confirmRow = ButtonContent(submit, buttonText, "确认转出", out confirm);
            buttons = new[] { minusLarge, minus, plus, plusLarge, dismiss, submit };
            buttonSkin.m_button.selectedPage = "over";
            hoverBorder = (GImage)UIPackage.CreateObjectFromURL(buttonSkin.m_n18.resourceURL);
            hoverBorder.color = buttonSkin.m_n18.color;
            hoverBorder.alpha = buttonSkin.m_n18.alpha;
            hoverBorder.blendMode = buttonSkin.m_n18.blendMode;
            hoverBorder.touchable = false;
            hoverBorder.visible = false;
            body.AddChild(hoverBorder);
            layer.AddChild(hint);
            hintFill = Block(hint, new Color32(12, 11, 14, 170), 0, 0, 1, 1);
            hintBackdrop = prompt.m_黑框底短;
            DetachNative(hintBackdrop);
            hintBackdrop.visible = true;
            Attach(hint, hintBackdrop, 0, 0, 1, 1);
            hint.AddChild(hintRow);
            hold = prompt.m_按键显示确认按钮;
            DetachNative(hold);
            AddKeySlot(hintRow, hold);
            hintLabel = prompt.m_文本;
            DetachNative(hintLabel);
            hintRow.AddChild(hintLabel);
            hintLabel.autoSize = AutoSizeType.Both;
            hintLabel.touchable = false;
            var hintFormat = hintLabel.textFormat;
            hintAvatar = Image(hintRow, 0, 0, 29f, 30f);
            hintVerb = RowText(hintRow, hintFormat, hintFormat.size, hintFormat.color);
            hintVerb.text = "转";
            float hintResourceSize = hintFormat.size * WalletIconRatio;
            hintResource = Image(hintRow, 0, 0, hintResourceSize, hintResourceSize);
            hintAvatar.visible = hintVerb.visible = hintResource.visible = false;
            layer.AddChild(pop);
            result = RowText(pop, walletText, feedbackSize, walletText.color);
            resultAvatar = Image(pop, 0, 0, feedbackSize * 1.15f, feedbackSize * 1.15f);
            resultAmount = RowText(pop, walletText, feedbackSize, walletText.color);
            float resultIconSize = feedbackSize * WalletIconRatio;
            resultIcon = Image(pop, 0, 0, resultIconSize, resultIconSize);
            pop.visible = false;
            HideInteraction();
            ApplyBindings();
            tooltip.Dispose();
            prompt.Dispose();
            buttonSkin.Dispose();
        }

        private static UI_确认按钮 CreatePromptTemplate()
        {
            var original = UI_确认按钮.Inst;
            try
            {
                return (UI_确认按钮)UIPackage.CreateObjectFromURL(UI_确认按钮.URL, typeof(UI_确认按钮));
            }
            finally
            {
                UI_确认按钮.Inst = original;
            }
        }

        internal bool IsAttachedTo(UI_主界面 hud)
        {
            return hud != null && !hud.isDisposed && hud == owner && layer.parent == hud;
        }

        internal void ApplyBindings()
        {
            bool controller = Game.Inst && InputManager.手柄;
            BindKey(hold, "Interactive", controller ? null : "F", "手柄_LB");
            BindKey(confirm, controller ? "Confirm" : "Interactive", controller ? null : "F", "手柄_A");
            if (controller)
                BindKey(cancel, "Cancel", null, "手柄_B");
            else
                SetKey(cancel, "Esc");
            LayoutBoundKeys(controller);
        }

        private static void BindKey(UI_按键显示确认按钮 key, string action, string keyboard, string gamepad)
        {
            var input = Game.Inst ? Game.Inst.playerInput : null;
            if (input && input.actions != null && input.actions.FindAction(action) != null)
                UI_控制界面.设置按键显示_确认按钮(key, action);
            else
                SetKey(key, keyboard, gamepad);
        }

        private static void SetKey(UI_按键显示确认按钮 key, string text, string padPage = null)
        {
            key.m_是否为特殊按键.selectedPage = text == null ? padPage : "无";
            key.m_按键名.text = text ?? "";
            key.重新应用显示控制器();
        }

        internal void UpdatePanel(bool visible, Currency currency, int amountValue, int localBalance, int? peerBalance,
            int peerNumber, string localRole, string peerRole, bool pending)
        {
            panel.visible = shade.visible = visible;
            shade.SetSize(owner.width, owner.height);
            if (!visible)
            {
                UpdateButtonHover(null);
                return;
            }
            float scale = Mathf.Clamp01(Mathf.Min((owner.width - Padding * 2f) / Width, (owner.height - Padding * 2f) / panel.height));
            panel.SetScale(scale, scale);
            panel.SetXY((owner.width - Width * scale) * .5f, (owner.height - panel.height * scale) * .5f);
            string target = peerNumber > 0 ? peerNumber + "P" : "队友";
            title.text = "转给 " + target;
            titleAvatar.texture = peerAvatar.texture = Portrait(peerRole);
            titleAvatar.visible = titleAvatar.texture != null;
            titleIcon.texture = amountIcon.texture = Resource(currency);
            localAvatar.texture = Portrait(localRole);
            amount.text = amountValue.ToString();
            localBefore.text = localBalance.ToString();
            localAfter.text = localBalance >= amountValue ? (localBalance - amountValue).ToString() : "—";
            peerBefore.text = peerBalance.HasValue ? peerBalance.Value.ToString() : "—";
            peerAfter.text = peerBalance.HasValue ? (peerBalance.Value + (long)amountValue).ToString() : "—";
            LayoutRow(titleRow, Width * .5f, 42f, 7f, Width - Padding * 2f);
            LayoutRow(amountRow, Width * .5f, minus.y + minus.height * .5f, AmountFontSize * WalletGapRatio,
                plus.x - (minus.x + minus.width) - 20f);
            LayoutRow(localRow, Width * .25f, 158f, 6f, Width * .5f - Padding * 2f);
            LayoutRow(peerRow, Width * .75f, 158f, 6f, Width * .5f - Padding * 2f);
            submit.grayed = pending;
            submit.touchable = !pending;
            minus.touchable = plus.touchable = minusLarge.touchable = plusLarge.touchable = !pending;
            UpdateButtonHover(Application.isFocused && !InputManager.手柄 ? Stage.inst.touchTarget : null);
        }

        internal void HideInteraction()
        {
            panel.visible = shade.visible = hint.visible = false;
            UpdateButtonHover(null);
        }

        internal void UpdateHint(bool visible, Currency currency, Transform target, bool nativeInteraction, float progress,
            string recipientRole, int recipientNumber)
        {
            hint.visible = visible;
            if (!hint.visible)
                return;
            if (hintCurrency != currency || hintRecipientRole != recipientRole || hintRecipientNumber != recipientNumber)
            {
                hintCurrency = currency;
                hintRecipientRole = recipientRole;
                hintRecipientNumber = recipientNumber;
                hintAvatar.texture = Portrait(recipientRole);
                hintAvatar.visible = hintVerb.visible = hintAvatar.texture != null;
                hintResource.visible = true;
                hintResource.texture = Resource(currency);
                if (hintAvatar.visible)
                    hintLabel.text = "长按向";
                else
                    hintLabel.text = recipientNumber > 0 ? "长按向 " + recipientNumber + "P 转" : "长按向队友转";
                LayoutHint();
            }
            string holdPage = progress > 0 ? "是" : "否";
            if (hold.m_是否显示长按条.selectedPage != holdPage)
            {
                hold.m_是否显示长按条.selectedPage = holdPage;
                FitKey(hold);
            }
            hold.设置长按条进度(progress);

            var native = owner.m_确认按钮_2;
            if (currency == Currency.Fragments)
            {
                hint.visible = nativeInteraction && TryDockForgeHint(native);
                return;
            }
            var camera = Game.Inst ? Game.Inst.mainCamera : null;
            Vector2 point;
            if (!target || !camera || !TryProjectAnchor(layer, camera, target.position, out point))
            {
                hint.visible = false;
                return;
            }
            hint.SetScale(1f, 1f);
            const float anchorGap = 5f;
            hint.SetXY(point.x - hint.width * .5f, point.y + anchorGap);
        }

        private bool TryGetPromptBounds(UI_确认按钮 prompt, out Rect result)
        {
            result = new Rect();
            bool found = false;
            var parts = new GObject[] { prompt.m_文本, prompt.m_数值文本, prompt.m_按键显示确认按钮,
                prompt.m_确认按钮, prompt.m_长按按键 };
            foreach (var part in parts)
            {
                Rect bounds;
                if (!VisibleHintBounds(part, out bounds))
                    continue;
                result = found ? Rect.MinMaxRect(Mathf.Min(result.xMin, bounds.xMin), Mathf.Min(result.yMin, bounds.yMin),
                    Mathf.Max(result.xMax, bounds.xMax), Mathf.Max(result.yMax, bounds.yMax)) : bounds;
                found = true;
            }
            return found;
        }

        private bool TryDockForgeHint(UI_确认按钮 prompt)
        {
            const float gap = 1.5f;
            if (prompt == null || prompt.parent == null || !prompt.displayObject.visible || prompt.alpha <= .08f
                || hint.width > owner.width - gap * 2f)
                return false;

            Rect bounds;
            float end = owner.height;
            if (TryGetPromptBounds(prompt, out bounds)) end = Mathf.Min(end, bounds.yMin);
            if (VisibleHintBounds(prompt.m_黑框底短, out bounds)) end = Mathf.Min(end, bounds.yMin);
            if (VisibleHintBounds(prompt.m_黑框底长, out bounds)) end = Mathf.Min(end, bounds.yMin);
            if (end >= owner.height)
                return false;

            float start = 0f;
            if (prompt.m_道具原本信息 != null && VisibleHintBounds(prompt.m_道具原本信息, prompt.m_道具原本信息.m_底框, out bounds))
                start = Mathf.Max(start, bounds.yMax);
            if (prompt.m_道具升级信息 != null && VisibleHintBounds(prompt.m_道具升级信息, prompt.m_道具升级信息.m_底框, out bounds))
                start = Mathf.Max(start, bounds.yMax);
            if (VisibleHintBounds(prompt.m_n238, out bounds))
                start = Mathf.Max(start, bounds.yMax);

            end -= gap;
            float rowHeight = hintRow.height * hintRow.scaleY;
            float height = Mathf.Min(rowHeight + 4f, end - start - gap);
            if (height < rowHeight - .02f)
                return false;
            height = Mathf.Max(height, rowHeight);
            hint.height = hintFill.height = hintBackdrop.height = height;
            hintRow.y = (height - rowHeight) * .5f;
            float y = start > 0f ? (start + gap + end - height) * .5f : end - height;
            hint.SetScale(1f, 1f);
            hint.SetXY((owner.width - hint.width) * .5f, y);
            return true;
        }

        private bool VisibleHintBounds(GObject part, out Rect bounds)
        {
            return VisibleHintBounds(part, owner, out bounds);
        }

        private static bool VisibleHintBounds(GObject part, GComponent space, out Rect bounds)
        {
            bounds = new Rect();
            if (part == null || part.displayObject.parent == null || !part.displayObject.visible || part.alpha <= .08f)
                return false;
            bounds = part.displayObject.GetBounds(space.displayObject);
            return bounds.width >= 1f && bounds.height >= 1f;
        }

        private bool VisibleHintBounds(GComponent card, GObject background, out Rect bounds)
        {
            bounds = new Rect();
            return card != null && card.displayObject.parent != null && card.displayObject.visible && card.alpha > .08f
                && VisibleHintBounds(background, out bounds);
        }

        internal static bool TryProjectAnchor(GComponent owner, Camera camera, Vector3 world, out Vector2 position)
        {
            position = Vector2.zero;
            var viewport = camera.WorldToViewportPoint(world);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                return false;
            var root = GRoot.inst;
            Vector2 point = UI_主界面.世界坐标转fairy坐标(world);
            position = owner.GlobalToLocal(root.LocalToGlobal(point));
            return true;
        }

        internal void ShowFailure()
        {
            result.text = "转账失败";
            resultAvatar.visible = resultAmount.visible = resultIcon.visible = false;
            StartFeedback(2.2f, .5f);
        }

        internal void ShowTransfer(Currency currency, int value, bool received, string peerRole, int peerNumber)
        {
            resultAvatar.texture = Portrait(peerRole);
            resultAvatar.visible = resultAvatar.texture != null;
            string other = resultAvatar.visible ? "" : peerNumber > 0 ? " " + peerNumber + "P " : " 队友 ";
            result.text = (received ? "收到" : "向") + other;
            resultAmount.text = (received ? "转出的 " : "转出 ") + value;
            resultIcon.texture = Resource(currency);
            resultAmount.visible = resultIcon.visible = true;
            StartFeedback(1.55f, .35f);
        }

        private void StartFeedback(float duration, float fade)
        {
            popStarted = Time.unscaledTime;
            popDuration = duration;
            popFade = fade;
            pop.visible = true;
            TickFeedback();
        }

        internal void TickFeedback()
        {
            if (!pop.visible)
                return;
            float elapsed = Time.unscaledTime - popStarted;
            if (elapsed >= popDuration)
            {
                pop.visible = false;
                return;
            }
            float t = elapsed / popDuration;
            pop.alpha = Mathf.Clamp01((popDuration - elapsed) / popFade);
            LayoutRow(pop, owner.width * .5f, owner.height * .65f - 32f * (1f - (1f - t) * (1f - t)),
                3f, owner.width - 24f);
        }

        private GComponent Button(UI_通用按钮 skin, string text, float x, float y, float width, float height, Action invoke)
        {
            var button = new GComponent { opaque = true };
            Attach(body, button, x, y, width, height);
            var surface = (GImage)UIPackage.CreateObjectFromURL(skin.m_n15.resourceURL);
            surface.touchable = false;
            Attach(button, surface, 0, 0, width, height);
            surface.relations.Add(button, RelationType.Size);
            button.rootContainer.hitArea = ButtonHitArea.For(surface);
            if (text.Length > 0)
                Label(button, skin.m_title.textFormat, text, skin.m_title.textFormat.size, 0, 0, width, height, Neutral);
            var sound = skin.sound;
            var volume = skin.soundVolumeScale;
            button.onClick.Add(() =>
            {
                if (sound != null && sound.nativeClip != null)
                    GRoot.inst.PlayOneShotSound(sound.nativeClip, volume);
                invoke();
            });
            return button;
        }

        private void UpdateButtonHover(DisplayObject target)
        {
            var button = target == null ? null : target.gOwner as GComponent;
            hoverBorder.visible = button != null && button.touchable && Array.IndexOf(buttons, button) >= 0;
            if (!hoverBorder.visible)
                return;
            hoverBorder.SetXY(button.x, button.y);
            hoverBorder.SetSize(button.width, button.height);
        }

        private static GComponent ButtonContent(GComponent button, TextFormat format, string label, out UI_按键显示确认按钮 key)
        {
            var row = new GComponent { touchable = false };
            button.AddChild(row);
            key = (UI_按键显示确认按钮)UIPackage.CreateObjectFromURL(UI_按键显示确认按钮.URL, typeof(UI_按键显示确认按钮));
            AddKeySlot(row, key);
            var text = RowText(row, format, format.size, format.color);
            text.text = label;
            return row;
        }

        private static void AddKeySlot(GComponent row, UI_按键显示确认按钮 key)
        {
            var slot = new GComponent { touchable = false };
            row.AddChild(slot);
            slot.AddChild(key);
            key.touchable = false;
        }

        private static void FitKey(UI_按键显示确认按钮 key, bool fitSlotWidth = false)
        {
            var slot = key.parent;
            key.SetPivot(0f, 0f, false);
            key.SetXY(0f, 0f);
            key.SetScale(1f, 1f);
            Rect pixels = KeyArtworkBounds(key, slot);
            float scale = Mathf.Clamp01(Mathf.Min(slot.width / Mathf.Max(1f, pixels.width), slot.height / Mathf.Max(1f, pixels.height)));
            if (fitSlotWidth)
                slot.width = pixels.width * scale;
            key.SetScale(scale, scale);
            key.SetXY(slot.width * .5f - pixels.center.x * scale, slot.height * .5f - pixels.center.y * scale);
        }

        private static Rect KeyArtworkBounds(UI_按键显示确认按钮 key, GComponent space)
        {
            Rect result = new Rect();
            bool found = false;
            for (int index = 0; index < key.numChildren; index++)
            {
                var part = key.GetChildAt(index);
                Rect bounds;
                if (!VisibleHintBounds(part, space, out bounds))
                    continue;
                result = found ? Rect.MinMaxRect(Mathf.Min(result.xMin, bounds.xMin), Mathf.Min(result.yMin, bounds.yMin),
                    Mathf.Max(result.xMax, bounds.xMax), Mathf.Max(result.yMax, bounds.yMax)) : bounds;
                found = true;
            }
            return found ? result : key.displayObject.GetBounds(space.displayObject);
        }

        private static void DetachNative(GObject part)
        {
            part.group = null;
            part.relations.ClearAll();
            part.RemoveFromParent();
            part.SetPivot(0f, 0f, false);
            part.SetScale(1f, 1f);
            part.touchable = false;
        }

        private void LayoutBoundKeys(bool controller)
        {
            LayoutFooterKey(dismiss, cancelRow, cancel, controller);
            LayoutFooterKey(submit, confirmRow, confirm, controller);
            hold.m_是否显示长按条.selectedPage = "否";
            hold.parent.SetSize(controller ? 45f : 35f, 30f);
            FitKey(hold);
            LayoutHint();
        }

        private static void LayoutFooterKey(GComponent button, GComponent row, UI_按键显示确认按钮 key, bool controller)
        {
            const float gap = 7f;
            float availableWidth = button.width - FooterContentInset * 2f;
            var label = (GTextField)row.GetChildAt(1);
            float keyWidth = Mathf.Max(1f, availableWidth - gap - label.textWidth);
            float keyHeight = button.height - FooterContentInset * 2f;
            key.parent.SetSize(Mathf.Min(keyWidth, controller ? 49f : 36f), Mathf.Min(keyHeight, controller ? 34f : 29f));
            FitKey(key, true);
            LayoutRow(row, button.width * .5f, button.height * .5f, gap, availableWidth);
        }

        private void LayoutHint()
        {
            const float inset = 12f;
            float height = 42f;
            bool forge = hintResource.visible && hintCurrency == Currency.Fragments;
            float labelWidth = forge ? Mathf.Max(hintLabel.width, hintLabel.textWidth) : hintLabel.textWidth;
            float width = hold.parent.width + hintGap + labelWidth + inset * 2f;
            if (hintResource.visible)
                width += hintResource.width + hintGap;
            if (hintAvatar.visible)
            {
                float verbWidth = forge ? Mathf.Max(hintVerb.width, hintVerb.textWidth) : hintVerb.textWidth;
                width += hintAvatar.width + verbWidth + hintGap * 2f;
            }
            if (forge)
                height = Mathf.Max(hold.parent.height, hintResource.height, hintLabel.textHeight,
                    hintAvatar.visible ? Mathf.Max(hintAvatar.height, hintVerb.textHeight) : 0f) + 4f;
            hint.SetSize(width, height);
            hintFill.SetSize(width, height);
            hintBackdrop.SetSize(width, height);
            LayoutRow(hintRow, width * .5f, height * .5f, hintGap, width - inset * 2f);
        }

        private NTexture Resource(Currency currency)
        {
            wallet.m_资源类型.selectedPage = currency == Currency.Coins ? "金币" : "装备碎片";
            return currency == Currency.Coins ? wallet.m_金币图标.texture : wallet.m_装备碎片图标.texture;
        }

        private NTexture Portrait(string role)
        {
            switch (role)
            {
                case "小红": return portraits.m_头像小红.texture;
                case "小黄": return portraits.m_头像小黄.texture;
                case "小蓝": return portraits.m_头像小蓝.texture;
                case "小绿": return portraits.m_头像小绿.texture;
                default: return null;
            }
        }

        private static GLoader Image(GComponent owner, float x, float y, float width, float height)
        {
            var image = new GLoader { fill = FillType.Scale, align = AlignType.Center,
                verticalAlign = VertAlignType.Middle, touchable = false };
            Attach(owner, image, x, y, width, height);
            return image;
        }

        private static GTextField Label(GComponent owner, TextFormat template, string text, int size,
            float x, float y, float width, float height, Color color)
        {
            var field = new GTextField { touchable = false, autoSize = AutoSizeType.None, singleLine = true };
            var format = new TextFormat();
            format.CopyFrom(template);
            format.size = size;
            format.align = AlignType.Center;
            format.color = color;
            field.textFormat = format;
            field.verticalAlign = VertAlignType.Middle;
            field.text = text;
            Attach(owner, field, x, y, width, height);
            return field;
        }

        private static GTextField RowText(GComponent owner, TextFormat template, int size, Color color, bool bold = false)
        {
            var field = Label(owner, template, "", size, 0, 0, 0, 0, color);
            var format = field.textFormat;
            format.bold = bold || format.bold;
            field.textFormat = format;
            field.autoSize = AutoSizeType.Both;
            return field;
        }

        private static void LayoutRow(GComponent row, float centerX, float centerY, float gap, float maxWidth)
        {
            float width = 0f, height = 0f;
            for (int i = 0; i < row.numChildren; i++)
            {
                var child = row.GetChildAt(i);
                if (!child.visible)
                    continue;
                var text = child as GTextField;
                float childWidth = text == null ? child.width : Mathf.Max(child.width, text.textWidth);
                float childHeight = text == null ? child.height : Mathf.Max(child.height, text.textHeight);
                float x = width > 0f ? width + gap : 0f;
                child.x = x;
                width = x + childWidth;
                height = Mathf.Max(height, childHeight);
            }
            for (int i = 0; i < row.numChildren; i++)
            {
                var child = row.GetChildAt(i);
                child.y = (height - child.height) * .5f;
            }
            float scale = Mathf.Min(1f, maxWidth / Mathf.Max(1f, width));
            row.SetSize(width, height);
            row.SetScale(scale, scale);
            row.SetXY(centerX - width * scale * .5f, centerY - height * scale * .5f);
        }

        private static GGraph Block(GComponent owner, Color fill, float x, float y, float width, float height)
        {
            var block = new GGraph();
            block.touchable = false;
            Attach(owner, block, x, y, width, height);
            block.DrawRect(width, height, 0, Color.clear, fill);
            return block;
        }

        private static void Attach(GComponent owner, GObject child, float x, float y, float width, float height)
        {
            owner.AddChild(child);
            child.SetXY(x, y);
            child.SetSize(width, height);
        }

        public void Dispose()
        {
            layer.Dispose();
            wallet.Dispose();
            portraits.Dispose();
        }
    }
}
