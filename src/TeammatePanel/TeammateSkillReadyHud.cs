using System;
using FairyGUI;
using Rogue;
using Rogue.Units;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal sealed class TeammateSkillReadyHud : IDisposable
    {
        private static readonly string[] Actions = { null, null, "Spell", "Spell2", "Spell3", "Spell4" };
        private UI_头顶技能 popup;
        private UI_主界面 owner;
        private Character target;
        private int activeRoom;

        internal void Update(UI_主界面 hud, Teammate teammate, CombatLiveFeed feed)
        {
            var character = teammate.Character;
            int room = feed == null ? 0 : feed.CurrentReadyRoom;
            if (room <= 0 || !character || character.netId != teammate.NetworkId || character.hp <= 0f)
            {
                Hide();
                return;
            }
            if (activeRoom != room || owner != hud || target != character)
            {
                Dispose();
                activeRoom = room;
            }
            var card = feed.TakeReadySkill(teammate, room, Time.realtimeSinceStartup);
            if (card != null && Play(hud, character, card))
                return;
            if (popup != null && !popup.isDisposed && popup.m_转好cd的动效.playing)
            {
                popup.visible = PositionPopup(character);
                return;
            }
            Hide();
        }

        internal bool Play(UI_主界面 hud, Character character, CardRow card)
        {
            if (hud.m_头顶技能 == null || hud.m_头顶技能.isDisposed || !Game.Inst || !Game.Inst.playerInput
                || card.ActionSlot < 2 || card.ActionSlot >= Actions.Length || string.IsNullOrEmpty(card.IconKey))
                return false;
            Sprite icon;
            if (!Game.Icons.魔卡图标.TryGetValue(card.IconKey, out icon) || !icon)
                return false;
            if (popup == null || popup.isDisposed)
            {
                var original = hud.m_头顶技能;
                popup = UI_头顶技能.CreateInstance();
                popup.touchable = false;
                popup.visible = false;
                popup.SetSize(original.width, original.height);
                popup.SetPivot(original.pivotX, original.pivotY, original.pivotAsAnchor);
                hud.AddChildAt(popup, hud.GetChildIndex(original) + 1);
            }
            owner = hud;
            target = character;
            if (!PositionPopup(character))
                return false;
            Tool.SetLoaderSprite(popup.m_好了的技能, icon);
            // The native resolver reads the viewer's current device and effective local binding.
            UI_控制界面.设置按键显示_技能框上的(popup.m_键鼠按键, Actions[card.ActionSlot]);
            popup.visible = true;
            popup.m_转好cd的动效.Play();
            return true;
        }

        private bool PositionPopup(Character character)
        {
            var camera = Game.Inst ? Game.Inst.mainCamera : null;
            if (!camera)
                return false;
            Vector3 position = character;
            var viewport = camera.WorldToViewportPoint(position);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                return false;
            popup.position = UI_主界面.世界坐标转fairy坐标(position);
            return true;
        }

        internal void Hide()
        {
            if (popup == null || popup.isDisposed)
                return;
            if (popup.m_转好cd的动效.playing)
                popup.m_转好cd的动效.Stop(false, false);
            popup.visible = false;
        }

        public void Dispose()
        {
            if (popup != null && !popup.isDisposed)
                popup.Dispose();
            popup = null;
            owner = null;
            target = null;
        }
    }
}
