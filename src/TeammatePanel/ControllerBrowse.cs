using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using FairyGUI;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal enum BrowseArea { Passive, Equipment, Curse, Skill, LocalCurse }

    internal sealed class ControllerBrowse
    {
        private static readonly FieldInfo DirectionCommands = typeof(UI导航上下文).GetField("方向命令",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly UI导航方向[] Directions =
            { UI导航方向.上, UI导航方向.下, UI导航方向.左, UI导航方向.右 };
        private static readonly BrowseArea[] Areas =
            { BrowseArea.Passive, BrowseArea.Equipment, BrowseArea.Curse, BrowseArea.Skill };

        private readonly ConditionalWeakTable<UI导航上下文, UI导航组> groups = new ConditionalWeakTable<UI导航上下文, UI导航组>();
        private readonly Dictionary<GObject, BrowseTarget> nodes = new Dictionary<GObject, BrowseTarget>();
        private readonly HashSet<GObject> shown = new HashSet<GObject>();
        private readonly List<GObject> hidden = new List<GObject>();
        private readonly List<DirectionRoute> routes = new List<DirectionRoute>();
        private IDictionary<UI导航方向, Func<bool>> commands;
        private UI_主界面 hud;
        private UI导航器 navigator;
        private UI导航上下文 context;
        private UI导航组 group;
        private GObject returnFrom;
        private GObject returnTo;
        private UI导航方向 returnDirection;

        internal bool Available = true;
        internal static bool Check(CinderiaCompatibility.CompatibilityNotice check)
        {
            return check.Require("手柄队友图标浏览", typeof(UI导航上下文), "方向命令", DirectionCommands);
        }

        internal bool Active { get { return context != null; } }
        internal GObject Focus { get { return Active ? navigator.当前焦点 : null; } }

        internal void Begin(UI_主界面 hud, bool enabled)
        {
            var navigation = Available && enabled && hud.手柄浏览主界面中 ? hud.导航器 : null;
            var current = navigation == null || navigation.当前是鼠标 ? null : navigation.当前上下文;
            if (current != null && current.名称 != "游戏主界面" && current.名称 != "游戏主界面浏览")
                current = null;
            if (context != current)
            {
                Reset();
                if (current != null)
                {
                    this.hud = hud;
                    navigator = navigation;
                    context = current;
                    group = groups.GetValue(current, value => value.创建组("队友构筑"));
                    InstallRoutes();
                }
            }
            shown.Clear();
        }

        internal void Add(GObject widget, BrowseArea area)
        {
            if (!Active)
                return;
            shown.Add(widget);
            if (nodes.ContainsKey(widget))
                return;
            var node = context.添加节点(widget.name, widget, group);
            node.允许不可触摸对象 = true;
            nodes.Add(widget, new BrowseTarget(node, area));
        }

        internal void Finish()
        {
            hidden.Clear();
            foreach (var entry in nodes)
            {
                if (shown.Contains(entry.Key))
                    continue;
                context.移除节点(entry.Value.Node);
                hidden.Add(entry.Key);
            }
            bool lostFocus = hidden.Contains(Focus);
            foreach (var widget in hidden)
                nodes.Remove(widget);
            if (lostFocus)
            {
                navigator.取消焦点();
                navigator.选择默认焦点();
            }
            if (Focus != returnFrom)
                ClearReturn();
        }

        internal void Reset()
        {
            if (!Active)
                return;
            var focus = navigator.当前上下文 == context ? Focus : null;
            if (focus != null && nodes.ContainsKey(focus))
                navigator.取消焦点();
            foreach (var node in nodes.Values)
                context.移除节点(node.Node);
            RestoreRoutes();
            ClearReturn();
            nodes.Clear();
            shown.Clear();
            hidden.Clear();
            context = null;
            navigator = null;
            group = null;
            hud = null;
        }

        private void InstallRoutes()
        {
            commands = DirectionCommands == null ? null : DirectionCommands.GetValue(context) as IDictionary<UI导航方向, Func<bool>>;
            if (commands == null)
                return;
            foreach (var direction in Directions)
            {
                Func<bool> original;
                commands.TryGetValue(direction, out original);
                Func<bool> handler = () => Navigate(direction) || (original != null && original());
                routes.Add(new DirectionRoute(direction, original, handler));
                context.设置方向命令(direction, handler);
            }
        }

        private void RestoreRoutes()
        {
            foreach (var route in routes)
            {
                Func<bool> current;
                if (!commands.TryGetValue(route.Direction, out current) || current != route.Handler)
                    continue;
                if (route.Original == null)
                    commands.Remove(route.Direction);
                else
                    commands[route.Direction] = route.Original;
            }
            routes.Clear();
            commands = null;
        }

        private bool Navigate(UI导航方向 direction)
        {
            var source = Focus;
            if (!Active || context != navigator.当前上下文 || !HudLayout.IsShown(source))
                return false;

            var previous = source == returnFrom && direction == returnDirection ? returnTo : null;
            ClearReturn();
            if (MoveTo(source, previous, direction, true))
                return true;

            Vector2 origin = HudLayout.Bounds(hud, source).center;
            if (IsLocalCurse(source))
            {
                GObject next = LocalCurseNeighbor(origin, direction);
                if (MoveTo(source, next, direction, false))
                    return true;
                if (direction == UI导航方向.下)
                    return MoveTo(source, NextArea(-1, 1, origin), direction, true);
                if (direction == UI导航方向.左)
                    return MoveTo(source, NearestLocal(origin, IsLocalEquipment), direction, true);
                return false;
            }
            BrowseTarget current;
            if (!nodes.TryGetValue(source, out current))
            {
                if (direction == UI导航方向.右 && IsLocalEquipment(source))
                {
                    var erosion = hud.m_侵蚀度 == null ? null : hud.m_侵蚀度.m_侵蚀图标;
                    var curseList = erosion == null ? null : erosion.m_n0;
                    var local = curseList != null && curseList.parent != erosion ? NearestLocal(origin, IsLocalCurse) : null;
                    return MoveTo(source, local ?? NearestEdge(BrowseArea.Equipment, origin, 0), direction, true);
                }
                return false;
            }

            var neighbor = Neighbor(current.Area, origin, direction);
            if (MoveTo(source, neighbor, direction, false))
                return true;

            GObject target = null;
            if (direction == UI导航方向.上 || direction == UI导航方向.下)
            {
                int step = direction == UI导航方向.下 ? 1 : -1;
                target = NextArea(Array.IndexOf(Areas, current.Area), step, origin);
                if (target == null && step == -1)
                    target = NearestLocal(origin, IsLocalCurse);
            }
            else if (current.Area == BrowseArea.Equipment && direction == UI导航方向.左)
                target = NearestEdge(BrowseArea.Curse, origin, 0) ?? NearestLocal(origin, IsLocalEquipment);
            else if (current.Area == BrowseArea.Curse && direction == UI导航方向.右)
                target = NearestEdge(BrowseArea.Equipment, origin, 0);
            return MoveTo(source, target, direction, true);
        }

        private GObject NextArea(int index, int step, Vector2 origin)
        {
            for (index += step; index >= 0 && index < Areas.Length; index += step)
            {
                var target = NearestEdge(Areas[index], origin, step);
                if (target != null)
                    return target;
            }
            return null;
        }

        private GObject Neighbor(BrowseArea area, Vector2 origin, UI导航方向 direction)
        {
            GObject best = null;
            float bestScore = float.PositiveInfinity;
            foreach (var entry in nodes)
            {
                if (entry.Value.Area != area || !CanFocus(entry.Key, entry.Value.Node))
                    continue;
                float score = DirectionScore(HudLayout.Bounds(hud, entry.Key).center - origin, direction, area == BrowseArea.Passive);
                if (score < bestScore)
                {
                    best = entry.Key;
                    bestScore = score;
                }
            }
            return best;
        }

        private GObject LocalCurseNeighbor(Vector2 origin, UI导航方向 direction)
        {
            GObject best = null;
            float bestScore = float.PositiveInfinity;
            foreach (var node in context.节点)
            {
                var widget = node.对象;
                if (!CanFocus(widget, node) || !IsLocalCurse(widget))
                    continue;
                float score = DirectionScore(HudLayout.Bounds(hud, widget).center - origin, direction, false);
                if (score < bestScore)
                {
                    best = widget;
                    bestScore = score;
                }
            }
            return best;
        }

        private static float DirectionScore(Vector2 delta, UI导航方向 direction, bool strictHorizontal)
        {
            bool vertical = direction == UI导航方向.上 || direction == UI导航方向.下;
            int sign = direction == UI导航方向.上 || direction == UI导航方向.左 ? -1 : 1;
            float forward = (vertical ? delta.y : delta.x) * sign;
            float across = Mathf.Abs(vertical ? delta.x : delta.y);
            return forward <= 2f || (strictHorizontal && !vertical && across > forward)
                ? float.PositiveInfinity : forward + across * 3f;
        }

        private GObject NearestEdge(BrowseArea area, Vector2 origin, int verticalStep)
        {
            GObject best = null;
            float bestEdge = float.PositiveInfinity;
            float bestDistance = float.PositiveInfinity;
            foreach (var entry in nodes)
            {
                if (entry.Value.Area != area || !CanFocus(entry.Key, entry.Value.Node))
                    continue;
                Vector2 center = HudLayout.Bounds(hud, entry.Key).center;
                float edge = center.y * verticalStep;
                float distance = verticalStep == 0 ? Mathf.Abs(center.y - origin.y) : Mathf.Abs(center.x - origin.x);
                if (edge < bestEdge - 2f || (Mathf.Abs(edge - bestEdge) <= 2f && distance < bestDistance))
                {
                    best = entry.Key;
                    bestEdge = edge;
                    bestDistance = distance;
                }
            }
            return best;
        }

        private GObject NearestLocal(Vector2 origin, Func<GObject, bool> matches)
        {
            GObject best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (var node in context.节点)
            {
                var widget = node.对象;
                if (!CanFocus(widget, node) || !matches(widget))
                    continue;
                float distance = (HudLayout.Bounds(hud, widget).center - origin).sqrMagnitude;
                if (distance < bestDistance)
                {
                    best = widget;
                    bestDistance = distance;
                }
            }
            return best;
        }

        private bool IsLocalCurse(GObject widget)
        {
            BrowseTarget target;
            if (nodes.TryGetValue(widget, out target))
                return target.Area == BrowseArea.LocalCurse;
            var curse = hud.m_侵蚀度 == null ? null : hud.m_侵蚀度.m_侵蚀图标;
            return curse != null && curse.m_n0 != null && widget.parent == curse.m_n0;
        }

        private bool IsLocalEquipment(GObject widget)
        {
            var equipment = hud.m_左侧道具栏相关;
            return equipment != null && ((equipment.m_道具栏 != null && widget.parent == equipment.m_道具栏)
                || (widget is UI_左侧道具悬停框 && equipment.所有背包外发光 != null
                    && equipment.所有背包外发光.Contains((UI_左侧道具悬停框)widget)));
        }

        private bool CanFocus(GObject widget, UI导航节点 node)
        {
            return HudLayout.IsShown(widget) && navigator.焦点控制器.可选择(node);
        }

        private bool MoveTo(GObject source, GObject target, UI导航方向 direction, bool acrossAreas)
        {
            if (target == source || !HudLayout.IsShown(target))
                return false;
            navigator.选择焦点(target);
            if (Focus != target)
                return false;
            if (acrossAreas)
            {
                returnFrom = target;
                returnTo = source;
                returnDirection = Opposite(direction);
            }
            return true;
        }

        private void ClearReturn()
        {
            returnFrom = null;
            returnTo = null;
        }

        private static UI导航方向 Opposite(UI导航方向 direction)
        {
            switch (direction)
            {
                case UI导航方向.上: return UI导航方向.下;
                case UI导航方向.下: return UI导航方向.上;
                case UI导航方向.左: return UI导航方向.右;
                default: return UI导航方向.左;
            }
        }

        private sealed class BrowseTarget
        {
            internal readonly UI导航节点 Node;
            internal readonly BrowseArea Area;

            internal BrowseTarget(UI导航节点 node, BrowseArea area)
            {
                Node = node;
                Area = area;
            }
        }

        private sealed class DirectionRoute
        {
            internal readonly UI导航方向 Direction;
            internal readonly Func<bool> Original;
            internal readonly Func<bool> Handler;

            internal DirectionRoute(UI导航方向 direction, Func<bool> original, Func<bool> handler)
            {
                Direction = direction;
                Original = original;
                Handler = handler;
            }
        }
    }
}
