using System;
using System.Collections.Generic;
using System.Reflection;
using Rogue;
using Rogue.Items;
using Rogue.NPCs;
using Rogue.Units;
using Rogue.Units.AI;
using UnityEngine;

namespace CinderiaWalletTransfer
{
    internal sealed class TransferFacilities
    {
        private const float DummyRange = 3f;
        private static readonly FieldInfo ForgeStage = typeof(火盆).GetField("吃过鸡了",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo RoomReady = typeof(Game).GetProperty("当前联机房间全员Ready",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo ShopRanges = typeof(商店刷新).GetProperty("商店范围",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            check.Require("锻炉碎片转账", typeof(火盆), "吃过鸡了", ForgeStage);
            check.Require("无假人商店的范围提示", typeof(商店刷新), "商店范围", ShopRanges);
            return check.Require("联机转账", typeof(Game), "当前联机房间全员Ready", RoomReady);
        }

        private 火盆[] forges = new 火盆[0];
        private readonly List<Transform> dummies = new List<Transform>();
        private int cachedRoom;
        private float searchAt;

        internal bool TryNearby(Character player, int room, out Currency currency, out Transform target,
            out bool nativeInteraction)
        {
            currency = Currency.Fragments;
            target = null;
            nativeInteraction = false;
            if (!player || !CanUseRoom(room) || !player.Select || !InputManager.处于战斗界面)
                return false;
            bool inShop = IsShopRoom();
            Refresh(room);
            bool hasDummy = inShop && dummies.Exists(IsActiveDummy);
            var selected = Select.Selected;
            if (selected != null)
            {
                var refresh = selected as 商店刷新;
                if (inShop && !hasDummy && refresh && refresh.isActiveAndEnabled)
                {
                    currency = Currency.Coins;
                    target = refresh.transform;
                    nativeInteraction = true;
                    return true;
                }
                var forge = selected as 火盆;
                if (!IsForge(forge) || !NativeForgePrompt())
                    return false;
                target = forge.transform;
                nativeInteraction = true;
                return true;
            }

            if (!inShop || NPC旧.当前选中NPC)
                return false;
            var origin = player.transform.position;
            Transform dummyTarget = FindDummy(origin, dummies);
            if (dummyTarget)
            {
                currency = Currency.Coins;
                target = dummyTarget;
                return true;
            }
            if (!hasDummy)
            {
                currency = Currency.Coins;
                var ranges = ShopRanges == null ? null
                    : ShopRanges.GetValue(null, null) as System.Collections.Generic.IEnumerable<Collider>;
                target = FindShopAnchor(player.transform, 商店刷新.Inst, ranges);
                return target;
            }
            return false;
        }

        private static bool IsActiveDummy(Transform dummy)
        {
            return dummy && dummy.gameObject.activeInHierarchy;
        }

        private static Transform FindDummy(Vector3 origin, List<Transform> candidates)
        {
            float distance = DummyRange * DummyRange;
            Transform target = null;
            foreach (var dummy in candidates)
            {
                if (!IsActiveDummy(dummy))
                    continue;
                float candidate = (dummy.position - origin).sqrMagnitude;
                if (candidate > distance)
                    continue;
                distance = candidate;
                target = dummy;
            }
            return target;
        }

        internal bool RoomAllows(int room, Currency currency)
        {
            if (!CanUseRoom(room))
                return false;
            if (currency == Currency.Coins)
                return IsShopRoom();
            Refresh(room);
            foreach (var forge in forges)
                if (IsForge(forge))
                    return true;
            return false;
        }

        internal bool CanReceive(int room, Currency currency)
        {
            // The sender has to use the unlocked facility. Receiving does not require selecting it locally.
            return CanUseRoom(room) && (currency != Currency.Coins || IsShopRoom());
        }

        private void Refresh(int room)
        {
            if (cachedRoom == room && Time.unscaledTime < searchAt)
                return;
            cachedRoom = room;
            searchAt = Time.unscaledTime + .35f;
            forges = UnityEngine.Object.FindObjectsByType<火盆>(FindObjectsSortMode.None);
            dummies.Clear();
            if (!IsShopRoom())
                return;
            foreach (var actor in UnityEngine.Object.FindObjectsByType<Creep>(FindObjectsSortMode.None))
                if (actor.data != null && actor.data.id == "商店木桩")
                    dummies.Add(actor.transform);
            // The actor stays visible on clients even when the host owns and stops its AI.
            foreach (var ai in UnityEngine.Object.FindObjectsByType<木桩>(FindObjectsSortMode.None))
            {
                var actor = ai.GetComponentInParent<Creep>();
                var anchor = actor ? actor.transform : ai.transform;
                if (!dummies.Contains(anchor))
                    dummies.Add(anchor);
            }
        }

        private static bool CanUseRoom(int room)
        {
            return room > 0 && Game.Inst && Game.局内 && RoomReady != null && (bool)RoomReady.GetValue(null, null)
                && (!WavesManager.Inst || !WavesManager.Inst.战斗中);
        }

        private static bool IsForge(火盆 forge)
        {
            return forge && forge.isActiveAndEnabled && ForgeStage != null && (bool)ForgeStage.GetValue(forge);
        }

        private static bool IsShopRoom()
        {
            var room = Game.当前关卡数据;
            return room != null && room.Map != null && room.Map.mapType == Rogue.Data.MapType.商店;
        }

        internal static Transform FindShopAnchor(Transform player, 商店刷新 refresh,
            System.Collections.Generic.IEnumerable<Collider> ranges)
        {
            bool activeRefresh = refresh && refresh.isActiveAndEnabled;
            if (activeRefresh && (refresh.transform.position - player.position).sqrMagnitude <= 25f)
                return refresh.transform;
            if (ranges != null)
            {
                Transform anchor = null;
                float closest = float.PositiveInfinity;
                foreach (var range in ranges)
                {
                    if (!range || !range.enabled || !range.gameObject.activeInHierarchy || !range.bounds.Contains(player.position))
                        continue;
                    float distance = (range.bounds.center - player.position).sqrMagnitude;
                    if (distance >= closest)
                        continue;
                    closest = distance;
                    anchor = range.transform;
                }
                return anchor && activeRefresh ? refresh.transform : anchor;
            }
            return null;
        }

        private static bool NativeForgePrompt()
        {
            var hud = Game.Inst.UI;
            var prompt = hud == null ? null : hud.m_确认按钮_2;
            string page = prompt == null ? null : prompt.m_干什么.selectedPage;
            return page != null && page.StartsWith("锻造", StringComparison.Ordinal) && page != "锻造战斗中";
        }
    }
}
