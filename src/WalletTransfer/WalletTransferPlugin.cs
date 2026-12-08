using System;
using BepInEx;
using CinderiaCompatibility;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Rogue;
using Rogue.Units;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CinderiaWalletTransfer
{
    [BepInPlugin("cinderia.coop.wallet-transfer", "Cinderia Wallet Transfer", Version)]
    [BepInProcess("Cinderia.exe")]
    [DefaultExecutionOrder(2000)]
    public sealed class WalletTransferPlugin : BaseUnityPlugin
    {
        private const string Version = "0.3.0";
        private CompatibilityNotice compatibility;
        private const float HoldTime = .55f;
        private static WalletTransferPlugin active;
        private readonly TransferFacilities facilities = new TransferFacilities();
        private SteamTransfer transport;
        private Harmony harmony;
        private TransferView view;
        private Currency currency, pressedCurrency;
        private Transform pressedTarget;
        private float heldAt, snapshotAt;
        private int amount = 10, openedRoom, pressedRoom, peerNumber;
        private uint openedPeer, pressedPeer, displayedPeer;
        private int? peerBalance;
        private string peerRole, previousError;
        private bool open, captured, pressCanceled, controller, pressedNativeInteraction;

        private void Awake()
        {
            compatibility = new CompatibilityNotice(line => Logger.LogInfo(line));
            bool available = SteamTransfer.Check(compatibility) & TransferFacilities.Check(compatibility);
            string[] callbacks = { "执行交互", "OnConfirm", "OnCancel", "OnSetting" };
            string[] prefixes = { "InterceptInteraction", "InterceptConfirm", "InterceptCancel", "InterceptCancel" };
            var methods = new MethodInfo[callbacks.Length];
            for (int i = 0; i < callbacks.Length; i++)
            {
                methods[i] = AccessTools.Method(typeof(InputManager), callbacks[i], new[] { typeof(InputValue) });
                available &= compatibility.Require("联机转账", typeof(InputManager), callbacks[i], methods[i]);
            }
            if (available)
            {
                harmony = new Harmony("cinderia.coop.wallet-transfer");
                for (int i = 0; i < methods.Length; i++)
                {
                    try { harmony.Patch(methods[i], prefix: new HarmonyMethod(typeof(WalletTransferPlugin), prefixes[i])); }
                    catch (Exception)
                    {
                        harmony.UnpatchSelf();
                        compatibility.Require("联机转账", typeof(InputManager).Name, callbacks[i], false);
                        available = false;
                        break;
                    }
                }
            }
            if (available)
            {
                transport = new SteamTransfer(error => Logger.LogWarning("转账已结算，本机余额同步失败 " + error),
                    value => facilities.RoomAllows(transport.Room, value), value => facilities.CanReceive(transport.Room, value),
                    line => Logger.LogInfo(line));
                transport.Settled += OnSettled;
                transport.Failed += () => ShowResult(false, default(Transfer), false);
                active = this;
            }
            compatibility.Complete();
        }

        private void LateUpdate()
        {
            compatibility.Show(CurrentHud(), 56f);
            if (transport == null) return;
            try
            {
                transport.Update();
                UpdateView();
                previousError = null;
            }
            catch (Exception error)
            {
                if (previousError != error.Message)
                    Logger.LogWarning(error);
                previousError = error.Message;
                Close();
            }
        }

        private void UpdateView()
        {
            var player = LocalPlayer();
            var hud = CurrentHud();
            if (hud == null || hud.isDisposed || (view != null && !view.IsAttachedTo(hud)))
            {
                if (view != null)
                {
                    view.Dispose();
                    view = null;
                }
            }
            int room = transport.Room;
            uint peer = transport.PeerNetId;
            if (!HasTeammate(player, peer) || !CanHandleInput(hud) || room <= 0)
            {
                ResetInteraction();
                if (view != null)
                {
                    view.Dispose();
                    view = null;
                }
                return;
            }

            Currency nearbyCurrency;
            Transform target;
            bool nativeInteraction;
            bool nearby = facilities.TryNearby(player, room, out nearbyCurrency, out target, out nativeInteraction);
            if (captured && (pressedRoom != room || pressedPeer != peer || !nearby || pressedTarget != target))
                pressCanceled = true;
            bool samePress = nearby && captured && !pressCanceled;
            float progress = samePress ? Mathf.Clamp01((Time.unscaledTime - heldAt) / HoldTime) : 0f;
            if (open && (room != openedRoom || peer != openedPeer || !facilities.RoomAllows(room, currency)))
                Close();
            else if (!open && samePress && progress >= 1f)
            {
                OpenPanel(pressedCurrency, room, peer);
                Logger.LogInfo("转账面板已打开：" + (currency == Currency.Coins ? "金币" : "碎片"));
            }

            CloseOnMovement();
            if (view == null && (nearby || open))
                CreateView(hud);
            if (view == null)
                return;
            if (controller != InputManager.手柄)
            {
                controller = InputManager.手柄;
                view.ApplyBindings();
            }
            view.TickFeedback();
            if (open)
                UpdateAmountInput();
            bool showHint = nearby && !open;
            if ((open || showHint) && (peer != displayedPeer || Time.unscaledTime >= snapshotAt))
            {
                ReadPeer(open ? currency : nearbyCurrency);
                displayedPeer = peer;
                snapshotAt = Time.unscaledTime + .15f;
            }
            string localRole = player.data == null ? null : player.data.id;
            view.UpdatePanel(open, currency, amount, Balance(player, currency), peerBalance,
                peerNumber, localRole, peerRole, transport.Pending);
            view.UpdateHint(showHint, nearbyCurrency, target, nativeInteraction, progress, peerRole, peerNumber);
        }

        private void OpenPanel(Currency resource, int room, uint peer)
        {
            currency = resource;
            openedRoom = room;
            openedPeer = peer;
            captured = false;
            pressedTarget = null;
            open = true;
            amount = 10;
            snapshotAt = 0;
        }

        private void CreateView(UI_主界面 hud)
        {
            view = new TransferView(hud, ChangeAmount, Send, Close);
            controller = InputManager.手柄;
        }

        private static UI_主界面 CurrentHud()
        {
            return Game.Inst ? Game.Inst.UI : null;
        }

        private void ReadPeer(Currency resource)
        {
            peerBalance = null;
            peerRole = null;
            peerNumber = 0;
            var net = GameNetworkState.Inst;
            if (!net)
                return;
            uint id = transport.PeerNetId;
            if (id == 0)
                return;
            int index = net.玩家netId列表.IndexOf(id);
            if (index >= 0)
                peerNumber = index + 1;
            foreach (var snapshot in net.获取当前玩家信息快照列表())
            {
                if (snapshot.netId != id)
                    continue;
                peerRole = snapshot.角色Id;
                if (snapshot.联机槽位 > 0)
                    peerNumber = snapshot.联机槽位;
                peerBalance = resource == Currency.Fragments ? snapshot.道具碎片 : snapshot.钱;
                break;
            }
            if (string.IsNullOrEmpty(peerRole))
            {
                foreach (var teammate in net.玩家实例列表)
                    if (teammate && teammate.netId == id && teammate.data != null)
                    {
                        peerRole = teammate.data.id;
                        break;
                    }
            }
        }

        private void UpdateAmountInput()
        {
            if (InputManager.手柄)
            {
                var pad = Gamepad.current;
                if (pad == null)
                    return;
                if (pad.dpad.left.wasPressedThisFrame) ChangeAmount(-10);
                if (pad.dpad.right.wasPressedThisFrame) ChangeAmount(10);
                if (pad.dpad.down.wasPressedThisFrame) ChangeAmount(-100);
                if (pad.dpad.up.wasPressedThisFrame) ChangeAmount(100);
                return;
            }
            var keyboard = Keyboard.current;
            if (keyboard == null)
                return;
            if (keyboard.leftArrowKey.wasPressedThisFrame) ChangeAmount(-10);
            if (keyboard.rightArrowKey.wasPressedThisFrame) ChangeAmount(10);
            if (keyboard.downArrowKey.wasPressedThisFrame) ChangeAmount(-100);
            if (keyboard.upArrowKey.wasPressedThisFrame) ChangeAmount(100);
        }

        private void ChangeAmount(int delta)
        {
            if (open && !transport.Pending)
                amount = (int)Math.Max(10L, Math.Min(int.MaxValue / 10 * 10, (long)amount + delta));
        }

        private void Send()
        {
            CloseOnMovement();
            if (!open || captured)
                return;
            if (!LocalPlayer() || transport.Pending || openedRoom != transport.Room || openedPeer != transport.PeerNetId)
                return;
            if (!transport.Begin(currency, amount))
                ShowResult(false, default(Transfer), false);
        }

        private void OnSettled(Transfer transfer, bool received)
        {
            ShowResult(true, transfer, received);
        }

        private void ShowResult(bool success, Transfer transfer, bool received)
        {
            if (success && !received)
                Close();
            try
            {
                var hud = CurrentHud();
                if (hud == null || hud.isDisposed || !HasTeammate(LocalPlayer(), transport.PeerNetId))
                    return;
                if (view != null && !view.IsAttachedTo(hud))
                {
                    view.Dispose();
                    view = null;
                }
                if (view == null)
                    CreateView(hud);
                if (success)
                {
                    ReadPeer(transfer.Currency);
                    view.ShowTransfer(transfer.Currency, transfer.Amount, received, peerRole, peerNumber);
                }
                else
                    view.ShowFailure();
            }
            catch (Exception error)
            {
                Logger.LogWarning(error);
            }
        }

        private void Close()
        {
            open = false;
        }

        private void CloseOnMovement()
        {
            if (open && InputManager.当前移动输入方向() != Vector3.zero)
                Close();
        }

        private static Character LocalPlayer()
        {
            return Game.Inst && Game.局内 ? Game.Inst.Character : null;
        }

        private static bool HasTeammate(Character player, uint peer)
        {
            var network = GameNetworkState.Inst;
            return player && player.netId != 0 && peer != 0 && peer != player.netId && network
                && network.玩家netId列表.IndexOf(player.netId) >= 0 && network.玩家netId列表.IndexOf(peer) >= 0;
        }

        private static int Balance(Character player, Currency currency)
        {
            return currency == Currency.Coins ? player.Money : player.碎片;
        }

        private static bool InterceptInteraction(InputManager __instance, InputValue __0)
        {
            var plugin = ForInput();
            if (plugin == null)
                return true;
            int room = plugin.transport.Room;
            uint peer = plugin.transport.PeerNetId;
            if (!__0.isPressed && plugin.captured)
            {
                plugin.captured = false;
                if (!plugin.pressCanceled && plugin.pressedNativeInteraction && plugin.pressedRoom == room
                    && plugin.pressedPeer == peer)
                {
                    Currency nearbyCurrency;
                    Transform target;
                    bool nativeInteraction;
                    if (plugin.facilities.TryNearby(LocalPlayer(), room, out nearbyCurrency, out target,
                        out nativeInteraction) && nativeInteraction && nearbyCurrency == plugin.pressedCurrency
                        && target == plugin.pressedTarget)
                        __instance.模拟交互短按(null).Forget();
                }
                plugin.pressedTarget = null;
                return false;
            }
            if (plugin.captured)
                return false;
            if (plugin.open)
            {
                if (__0.isPressed && !InputManager.手柄)
                    plugin.Send();
                return false;
            }
            if (!__0.isPressed)
                return true;
            return !plugin.TryCaptureInteraction(LocalPlayer(), room, peer);
        }

        private bool TryCaptureInteraction(Character player, int room, uint peer)
        {
            Currency currency;
            Transform facility;
            bool preserveShortPress;
            if (!HasTeammate(player, peer) || !facilities.TryNearby(player, room, out currency, out facility, out preserveShortPress))
                return false;
            pressedCurrency = currency;
            pressedTarget = facility;
            pressedNativeInteraction = preserveShortPress;
            pressedRoom = room;
            pressedPeer = peer;
            heldAt = Time.unscaledTime;
            captured = true;
            pressCanceled = false;
            return true;
        }

        private static bool InterceptConfirm(InputValue __0)
        {
            var plugin = ForInput();
            if (plugin == null || !plugin.open)
                return true;
            var keyboard = Keyboard.current;
            if (__0.isPressed && (InputManager.手柄 || (keyboard != null && keyboard.fKey.wasPressedThisFrame)))
                plugin.Send();
            return false;
        }

        private static bool InterceptCancel(InputValue __0)
        {
            var plugin = ForInput();
            if (plugin == null || !plugin.open)
                return true;
            if (__0.isPressed)
                plugin.Close();
            return false;
        }

        private static WalletTransferPlugin ForInput()
        {
            var plugin = active;
            if (plugin == null || (!plugin.open && !plugin.captured)
                || (CanHandleInput(CurrentHud()) && HasTeammate(LocalPlayer(), plugin.transport.PeerNetId)))
                return plugin;
            plugin.ResetInteraction();
            return null;
        }

        private static bool CanHandleInput(UI_主界面 hud)
        {
            return hud != null && !hud.isDisposed && hud.m_c界面 != null && hud.m_c界面.selectedPage == "战斗"
                && InputManager.处于战斗界面;
        }

        private void ResetInteraction()
        {
            captured = pressCanceled = false;
            pressedTarget = null;
            Close();
            if (view != null)
                view.HideInteraction();
        }

        private void OnDisable() { ResetInteraction(); }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && captured)
            {
                captured = pressCanceled = false;
                pressedTarget = null;
            }
        }

        private void OnDestroy()
        {
            if (compatibility != null) compatibility.Dispose();
            if (active == this)
                active = null;
            if (harmony != null)
                harmony.UnpatchSelf();
            if (transport != null)
                transport.Dispose();
            if (view != null)
                view.Dispose();
        }
    }
}
