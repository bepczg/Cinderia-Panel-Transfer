using System;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class PeerStatusHud : IDisposable
    {
        private GTextField label;
        private Rect lastPortrait;
        private uint player;
        private bool located;

        internal void Show(UI_主界面 hud, Teammate teammate, CombatLiveFeed feed)
        {
            if (!HudLayout.BattleHudVisible(hud) || (teammate == null && (player == 0 || feed.DepartedPlayer != player)))
            {
                if (label != null && !label.isDisposed) label.visible = false;
                return;
            }
#if DEBUG
            if (teammate != null && (teammate.IsPreview || GameSnapshots.SoloEquipmentPreview))
                return;
#endif
            if (teammate != null && teammate.NetworkId != player)
            {
                player = teammate.NetworkId;
                located = false;
            }
            var status = teammate == null ? null : HudLayout.StatusForSlot(hud, teammate.Slot);
            Rect anchor = default(Rect);
            if (status != null)
            {
                anchor = HudLayout.StatusBounds(hud, status);
                lastPortrait = anchor;
                located = anchor.width > 0f;
            }
            else if (located)
                anchor = lastPortrait;
            else
            {
                var slot = HudLayout.FirstEquipmentSlot(hud);
                if (slot == null)
                    return;
                var reference = HudLayout.Bounds(hud, slot);
                anchor = new Rect(hud.width - reference.xMax, reference.yMin, reference.width, 0f);
            }
            string text = feed.Status(player, teammate != null && !teammate.HasBuild);
            if (label == null || label.isDisposed || label.parent != hud)
            {
                Dispose();
                label = new GTextField { touchable = false, autoSize = AutoSizeType.Both };
                var format = label.textFormat;
                format.size = 17;
                format.color = new Color32(239, 221, 195, 255);
                format.outline = 1f;
                format.outlineColor = Color.black;
                label.textFormat = format;
                hud.AddChild(label);
            }
            label.visible = text.Length != 0;
            if (!label.visible)
                return;
            if (label.text != text)
                label.text = text;
            label.SetXY(Mathf.Max(0f, anchor.xMin - label.width - 8f),
                Mathf.Clamp(anchor.yMax - label.height, 0f, Mathf.Max(0f, hud.height - label.height)));
        }

        public void Dispose()
        {
            if (label != null && !label.isDisposed)
                label.Dispose();
            label = null;
        }
    }
}
