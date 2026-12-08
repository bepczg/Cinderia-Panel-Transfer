using System;
using System.Collections.Generic;
using BepInEx;
using CinderiaCompatibility;
using Rogue;
using UI;
using UnityEngine;
#if DEBUG
using UnityEngine.InputSystem;
#endif

namespace CinderiaTeammatePanel
{
    [BepInPlugin("cinderia.coop.teammate-panel", PluginName, Version)]
    [BepInProcess("Cinderia.exe")]
    [DefaultExecutionOrder(1000)]
    public sealed class TeammatePanel : BaseUnityPlugin
    {
        private const string Version = "0.7.0";
#if NO_SKILL_SYNC
        private const string PluginName = "Cinderia Teammate Panel (No Skill Sync)";
#else
        private const string PluginName = "Cinderia Teammate Panel";
#endif
        private const float RefreshSeconds = 0.35f;
        private readonly EquipmentColumn equipment = new EquipmentColumn();
        private readonly MirroredCombatHud combat = new MirroredCombatHud();
        private readonly HudLayout layout = new HudLayout();
        private readonly NativeInteractionHud interaction = new NativeInteractionHud();
        private readonly PassiveUpgradeHover upgradeHover = new PassiveUpgradeHover();
        private readonly WalletHud wallet = new WalletHud();
        private readonly ControllerBrowse controller = new ControllerBrowse();
        private CombatLiveFeed equipmentFeed;
        private CompatibilityNotice compatibility;
        private readonly PeerStatusHud peerStatus = new PeerStatusHud();
        private readonly List<Rect> occupied = new List<Rect>();
#if DEBUG
        private bool previewEnabled;
        private bool legacyInputAvailable = true;
        private bool inputSystemAvailable = true;
#endif
        private bool reportedReadFailure;
        private bool reportedEquipmentFailure;
        private bool reportedCombatFailure;
        private bool reportedLayoutFailure;
        private bool reportedEquipmentFeedFailure;
        private bool reportedUpgradeHoverFailure;
        private float nextRefresh;
        private float nextEquipmentAttempt;
        private float nextEquipmentFeedAttempt;
        private float nextCombatAttempt;
        private PanelState state = PanelState.WaitingForRun;

        private void Awake()
        {
            equipmentFeed = new CombatLiveFeed(message => Logger.LogInfo(message));
            compatibility = new CompatibilityNotice(message => Logger.LogInfo(message));
            PanelCompatibility.Start(compatibility, equipmentFeed, equipment, controller);
        }

        private void Update()
        {
#if DEBUG
            if (ReadPreviewToggle() && !GameSnapshots.IsOnline)
            {
                previewEnabled = !previewEnabled;
                nextRefresh = 0f;
            }
#endif
            if (Time.realtimeSinceStartup < nextRefresh)
                return;

            nextRefresh = Time.realtimeSinceStartup + RefreshSeconds;
            try
            {
#if DEBUG
                state = GameSnapshots.Read(previewEnabled);
#else
                state = GameSnapshots.Read();
#endif
                reportedReadFailure = false;
            }
            catch (Exception error)
            {
                state = PanelState.Unavailable;
                nextRefresh = Time.realtimeSinceStartup + 2f;
                if (!reportedReadFailure)
                {
                    Logger.LogWarning("Could not read the build: " + error);
                    reportedReadFailure = true;
                }
            }
        }

        private void LateUpdate()
        {
            if (Time.realtimeSinceStartup >= nextEquipmentFeedAttempt)
            {
                try
                {
                    equipmentFeed.Update();
                    reportedEquipmentFeedFailure = false;
                }
                catch (Exception error)
                {
                    nextEquipmentFeedAttempt = Time.realtimeSinceStartup + 2f;
                    if (!reportedEquipmentFeedFailure)
                    {
                        Logger.LogWarning("Could not refresh live combat HUD: " + error);
                        reportedEquipmentFeedFailure = true;
                    }
                }
            }
            var hud = UI_主界面.Inst;
            compatibility.Show(hud, 0f);
            try
            {
                interaction.Update(hud);
            }
            catch (Exception error)
            {
                interaction.Restore();
                ReportLayoutFailure(error);
            }
            bool upgrading = false;
            try
            {
                upgrading = upgradeHover.Update(hud);
                reportedUpgradeHoverFailure = false;
            }
            catch (Exception error)
            {
                upgradeHover.Reset();
                if (!reportedUpgradeHoverFailure)
                {
                    Logger.LogWarning("Could not refresh passive upgrade hover: " + error);
                    reportedUpgradeHoverFailure = true;
                }
            }
            if (state.Teammates == null || state.Teammates.Count == 0)
            {
                peerStatus.Show(hud, null, equipmentFeed);
                controller.Reset();
                layout.Restore();
                equipment.Hide();
                combat.Hide();
                wallet.Hide();
                return;
            }

            var teammate = state.Teammates[0];
            bool allowInspection = !upgrading;
            bool usingController = InputManager.手柄;
            bool allowHover = allowInspection && !usingController;
            controller.Begin(hud, allowInspection && usingController && HudLayout.BattleHudVisible(hud));
            float teammateHudOffset = 0f;
            try
            {
                teammateHudOffset = layout.PlaceTeammateStatus(hud, teammate.Slot, usingController);
            }
            catch (Exception error)
            {
                layout.Restore();
                ReportLayoutFailure(error);
            }

            peerStatus.Show(hud, teammate, equipmentFeed);
            equipmentFeed.ApplySuppression(teammate);
            occupied.Clear();
            bool nativeHealthVisible = HudLayout.CollectNativeTeammates(hud, teammate.Slot, occupied);
            if (Time.realtimeSinceStartup >= nextCombatAttempt)
            {
                try
                {
                    combat.Show(teammate, allowHover, nativeHealthVisible, controller, equipmentFeed);
                    reportedCombatFailure = false;
                }
                catch (Exception error)
                {
                    combat.Hide();
                    nextCombatAttempt = Time.realtimeSinceStartup + 2f;
                    if (!reportedCombatFailure)
                    {
                        Logger.LogWarning("Could not draw the teammate combat HUD: " + error);
                        reportedCombatFailure = true;
                    }
                }
            }
            combat.CollectOccupiedBounds(occupied);

            if (Time.realtimeSinceStartup >= nextEquipmentAttempt)
            {
                try
                {
                    equipment.KeepTopAnchor = layout.ControllerSidebarPinned;
                    equipment.Show(teammate, allowHover, occupied, controller, teammateHudOffset);
                    equipment.ShowLiveEquipment(teammate, equipmentFeed);
                    reportedEquipmentFailure = false;
                }
                catch (Exception error)
                {
                    equipment.Hide();
                    nextEquipmentAttempt = Time.realtimeSinceStartup + 2f;
                    if (!reportedEquipmentFailure)
                    {
                        Logger.LogWarning("Could not draw the teammate equipment column: " + error);
                        reportedEquipmentFailure = true;
                    }
                }
            }

            try
            {
                if (upgrading)
                    wallet.Hide();
                else
                {
                    wallet.EquipmentTooltipBackdrop = equipment.TooltipBackdrop;
                    wallet.Show(hud, state, teammate, allowHover, equipment.VisibleBounds(hud), occupied, controller, teammateHudOffset);
                }
            }
            catch (Exception error)
            {
                wallet.Hide();
                ReportLayoutFailure(error);
            }
            controller.Finish();
        }

        private void ReportLayoutFailure(Exception error)
        {
            if (!reportedLayoutFailure)
                Logger.LogWarning("Could not place the original co-op HUD controls: " + error);
            reportedLayoutFailure = true;
        }

#if DEBUG
        private bool ReadPreviewToggle()
        {
            if (inputSystemAvailable)
            {
                try
                {
                    if (ReadNewInputToggle())
                        return true;
                }
                catch (Exception) { inputSystemAvailable = false; }
            }
            if (!legacyInputAvailable)
                return false;
            try
            {
                return Input.GetKeyDown(KeyCode.F8) &&
                    (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            }
            catch (InvalidOperationException) { legacyInputAvailable = false; return false; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadNewInputToggle()
        {
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard.f8Key.wasPressedThisFrame &&
                (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
        }
#endif

        private void OnDestroy()
        {
            interaction.Restore();
            controller.Reset();
            upgradeHover.Reset();
            layout.Restore();
            equipment.Dispose();
            combat.Dispose();
            wallet.Dispose();
            peerStatus.Dispose();
            if (compatibility != null) compatibility.Dispose();
            equipmentFeed.Dispose();
            NativeSkillWindow.Remove();
            EquipmentEffects.Remove();
            NativeCurseColumn.RemoveBubbleVisibility();
        }
    }
}
