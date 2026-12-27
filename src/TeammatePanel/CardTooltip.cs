using System;
using FairyGUI;
using Rogue;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CinderiaTeammatePanel
{
    internal sealed class CardTooltip : IDisposable
    {
        private readonly UI_主界面 owner;
        private readonly GComponent panel;
        private readonly GImage backdrop;
        private readonly GTextField title;
        private readonly GRichTextField body;
        private readonly GTextField detailsHint;
        private readonly TextFormat regularTitle;
        private readonly TextFormat upgradedTitle;
        private readonly TextFormat purifiedTitle;
        private readonly TextFormat regularBody;
        private readonly TextFormat upgradedBody;
        private readonly float bottomPadding;
        private readonly float bodyTop;
        private CardRow previous;
        private bool detailed;
        private bool previousController;
        internal bool CurseOpensRight { get; set; }

        internal CardTooltip(UI_主界面 owner)
        {
            this.owner = owner;
            panel = new GComponent { touchable = false, visible = false, alpha = 0f, sortingOrder = HudLayout.TooltipOrder };
            var template = UI_左侧道具悬浮窗.CreateInstance();
            backdrop = template.m_n4;
            title = template.m_道具名;
            body = template.m_道具描述;
            template.m_已升级.selectedPage = "true";
            upgradedTitle = CopyFormat(title.textFormat);
            upgradedBody = CopyFormat(body.textFormat);
            template.m_已升级.selectedPage = "false";
            regularTitle = CopyFormat(title.textFormat);
            purifiedTitle = CopyFormat(regularTitle);
            purifiedTitle.color = Color.cyan;
            regularBody = CopyFormat(body.textFormat);
            detailsHint = template.m_shift提示_2;
            bodyTop = body.y;
            bottomPadding = backdrop.height - detailsHint.y - detailsHint.height + 4f;
            Adopt(backdrop);
            Adopt(title);
            Adopt(body);
            Adopt(detailsHint);
            template.Dispose();

            title.autoSize = AutoSizeType.Height;
            title.width = body.width;
            body.autoSize = AutoSizeType.Height;
            owner.AddChild(panel);
        }

        internal void Show(CardRow card, Rect anchor, bool controller = false)
        {
            var keyboard = Keyboard.current;
            bool curse = card.Category == CardCategory.Curse;
            bool showDetails = curse || controller || (keyboard != null && keyboard.shiftKey.isPressed);
            if (card != previous || detailed != showDetails || controller != previousController)
            {
                bool upgraded = card.Category == CardCategory.Passive && card.Level > 1;
                title.textFormat = card.CursePurified ? purifiedTitle : upgraded ? upgradedTitle : regularTitle;
                body.textFormat = upgraded ? upgradedBody : regularBody;
                title.text = card.Name;
                body.y = Mathf.Max(bodyTop, title.y + title.textHeight);
                string summary = GetDescription(card, false);
                string detail = GetDescription(card);
                body.text = showDetails ? detail : summary;
                detailsHint.visible = !curse && !controller && summary != detail;
                detailsHint.y = body.y + body.textHeight + 2f;
                panel.SetSize(backdrop.width,
                    detailsHint.y + (detailsHint.visible ? detailsHint.height : 0f) + bottomPadding);
                backdrop.height = panel.height;
                previous = card;
                detailed = showDetails;
                previousController = controller;
            }

            Place(owner, panel, anchor, new Rect(0, 0, panel.width, panel.height), 1f, curse);
            if (curse && CurseOpensRight)
            {
                const float margin = 10f;
                panel.SetXY(Mathf.Clamp(anchor.xMax + margin, margin, Mathf.Max(margin, owner.width - panel.actualWidth - margin)),
                    Mathf.Clamp(anchor.yMin, margin, Mathf.Max(margin, owner.height - panel.actualHeight - margin)));
            }
            if (curse)
            {
                panel.alpha = 1f;
                panel.visible = true;
            }
            else
                Fade(true);
        }

        internal static void Place(UI_主界面 owner, GObject widget, Rect anchor, Rect content, float preferredScale, bool inward = false)
        {
            const float margin = 10f;
            float scale = Mathf.Max(0.01f, Mathf.Min(preferredScale, Mathf.Min(
                (owner.width - margin * 2f) / content.width, (owner.height - margin * 2f) / content.height)));
            widget.SetScale(scale, scale);
            float width = content.width * scale;
            float height = content.height * scale;
            float x = anchor.xMax - width;
            float y = anchor.yMin - height - margin;
            if (inward)
            {
                bool fitsLeft = anchor.xMin >= width + margin * 2f;
                if (fitsLeft)
                    x = anchor.xMin - width - margin;
                y = fitsLeft ? anchor.yMin : anchor.yMax + margin;
            }
            x = Mathf.Clamp(x, margin, Mathf.Max(margin, owner.width - width - margin));
            y = Mathf.Clamp(y, margin, Mathf.Max(margin, owner.height - height - margin));
            widget.SetXY(x - content.x * scale, y - content.y * scale);
        }

        private static readonly System.Reflection.MethodInfo DescribeWithRole = FindDescription(typeof(Rogue.Data.MagicCard), typeof(string));
        private static readonly System.Reflection.MethodInfo DescribeCard = FindDescription(typeof(Rogue.Data.MagicCard));

        private static System.Reflection.MethodInfo FindDescription(params Type[] signature)
        {
            var method = typeof(UI_二选一面板).GetMethod("处理魔卡介绍",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
                null, signature, null);
            return method != null && method.ReturnType == typeof(string) ? method : null;
        }

        internal static void Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            check.Require("魔卡说明格式化", typeof(UI_二选一面板), "处理魔卡介绍", DescribeWithRole ?? DescribeCard);
        }

        internal static string GetDescription(CardRow card, bool showDetails = true)
        {
            var data = card.Data;
            if (data == null)
                return card.Detail;
            string description = null;
            if (DescribeWithRole != null)
                description = (string)DescribeWithRole.Invoke(null, new object[] { data, card.Role ?? "" });
            else if (DescribeCard != null)
                description = (string)DescribeCard.Invoke(null, new object[] { data });
            if (string.IsNullOrWhiteSpace(description))
                description = data.introduce ?? "";
            var descriptions = description.Split('☆');
            return (descriptions.Length > 1 && (showDetails || string.IsNullOrWhiteSpace(descriptions[0]))
                && !string.IsNullOrWhiteSpace(descriptions[1])
                ? descriptions[1] : descriptions[0]).Trim();
        }

        internal void Fade(bool show)
        {
            panel.alpha = Mathf.MoveTowards(panel.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 15f);
            panel.visible = show || panel.alpha > 0f;
        }

        internal void Hide()
        {
            panel.alpha = 0f;
            panel.visible = false;
        }

        private void Adopt(GObject part)
        {
            part.group = null;
            part.relations.ClearAll();
            part.RemoveFromParent();
            part.touchable = false;
            part.visible = true;
            panel.AddChild(part);
        }

        private static TextFormat CopyFormat(TextFormat source)
        {
            var copy = new TextFormat();
            copy.CopyFrom(source);
            return copy;
        }

        public void Dispose()
        {
            if (!panel.isDisposed)
                panel.Dispose();
        }
    }
}
