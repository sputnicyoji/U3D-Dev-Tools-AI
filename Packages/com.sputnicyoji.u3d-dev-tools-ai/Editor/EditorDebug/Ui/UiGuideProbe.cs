using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Yoji.EditorDebug.Ui
{
    /// 引导抢占判定。host 的遮罩把洞与目标藏在私有字段里，这里只用公开的 ICanvasRaycastFilter 反推：
    /// 网格 + 各控件中心逐点问 IsRaycastLocationValid，返回 false（点击穿透）的点即洞。
    internal static class UiGuideProbe
    {
        internal const int DefaultStep = 24;
        private static readonly List<ICanvasRaycastFilter> s_Filters = new List<ICanvasRaycastFilter>();

        /// 挂着自定义射线过滤逻辑的全屏 Graphic 才算引导遮罩：
        /// 1) 同 GameObject 上有独立的非引擎 ICanvasRaycastFilter 组件（标准 Image + 独立过滤脚本）；
        /// 2) 或 Graphic 自身位于非引擎命名空间，且确有非引擎类型覆写 IsRaycastLocationValid。
        /// 未覆写过滤的自定义 Image 子类与自带 Image 本身都不会被误报为遮罩。
        internal static bool IsHostFilter(Graphic graphic)
        {
            if (graphic == null)
                return false;
            graphic.GetComponents(s_Filters);
            for (int i = 0; i < s_Filters.Count; i++)
            {
                var filter = s_Filters[i];
                if (filter is Behaviour behaviour && !behaviour.isActiveAndEnabled)
                    continue;
                if (!ReferenceEquals(filter, graphic))
                {
                    if (!IsEngineNamespace(filter.GetType().Namespace))
                        return true;
                }
                else
                {
                    var graphicType = graphic.GetType();
                    if (!IsEngineNamespace(graphicType.Namespace) && OverridesRaycastFilter(graphicType))
                        return true;
                }
            }
            return false;
        }

        private static bool IsEngineNamespace(string ns)
        {
            if (string.IsNullOrEmpty(ns))
                return false;
            return ns.StartsWith("UnityEngine", StringComparison.Ordinal)
                || ns.StartsWith("TMPro", StringComparison.Ordinal)
                || ns.StartsWith("Unity.", StringComparison.Ordinal);
        }

        private static bool OverridesRaycastFilter(Type graphicType)
        {
            if (!typeof(ICanvasRaycastFilter).IsAssignableFrom(graphicType))
                return false;
            var map = graphicType.GetInterfaceMap(typeof(ICanvasRaycastFilter));
            for (int i = 0; i < map.TargetMethods.Length; i++)
            {
                var declaringNs = map.TargetMethods[i].DeclaringType != null
                    ? map.TargetMethods[i].DeclaringType.Namespace
                    : null;
                if (!IsEngineNamespace(declaringNs))
                    return true;
            }
            return false;
        }

        internal static List<ICanvasRaycastFilter> CollectActiveFilters(Graphic mask)
        {
            var filters = new List<ICanvasRaycastFilter>();
            if (mask == null)
                return filters;
            mask.GetComponents(filters);
            for (int i = filters.Count - 1; i >= 0; i--)
            {
                if (filters[i] is Behaviour behaviour && !behaviour.isActiveAndEnabled)
                    filters.RemoveAt(i);
            }
            return filters;
        }

        private static bool IsBlockedByFilters(List<ICanvasRaycastFilter> filters, Vector2 screenPoint, Camera camera)
        {
            for (int i = 0; i < filters.Count; i++)
            {
                if (!filters[i].IsRaycastLocationValid(screenPoint, camera))
                    return false;
            }
            return true;
        }

        /// 网格步长 step 决定 holeRect 精度（±step）；小于 step 的洞靠控件中心采样补上，targetId 不受步长影响。
        internal static JObject Probe(UiContext ctx, Graphic mask, List<UiObserver.Node> nodes, int step)
        {
            if (mask == null)
                return new JObject { ["active"] = false };

            var filters = CollectActiveFilters(mask);
            var camera = UiContext.EventCamera(mask.canvas);
            float half = step * 0.5f;
            var hole = new Rect();
            bool any = false;

            for (float y = half; y < ctx.Height; y += step)
            {
                for (float x = half; x < ctx.Width; x += step)
                {
                    if (!IsBlockedByFilters(filters, new Vector2(x, y), camera))
                        Grow(ref hole, ref any, Rect.MinMaxRect(x - half, y - half, x + half, y + half));
                }
            }

            UiObserver.Node target = null;
            foreach (var node in nodes)
            {
                var center = node.Screen.center;
                if (!node.Visible || !ctx.OnScreen(center) || IsBlockedByFilters(filters, center, camera))
                    continue;
                Grow(ref hole, ref any, new Rect(center, Vector2.zero));
                if (node.HitTop && (target == null || Area(node.Screen) < Area(target.Screen)))
                    target = node;
            }

            return new JObject
            {
                ["active"] = true,
                ["maskId"] = ctx.IdOf(mask.transform),
                ["step"] = step,
                // 全屏吃点击（无洞）时为 null；洞下无 uGUI 控件（世界空间目标）时 targetId 为 null 而 holeRect 有值
                ["holeRect"] = any ? ctx.RectJson(hole) : null,
                ["targetId"] = target != null ? target.Id : null,
            };
        }

        private static void Grow(ref Rect hole, ref bool any, Rect cell)
        {
            hole = any
                ? Rect.MinMaxRect(Mathf.Min(hole.xMin, cell.xMin), Mathf.Min(hole.yMin, cell.yMin), Mathf.Max(hole.xMax, cell.xMax), Mathf.Max(hole.yMax, cell.yMax))
                : cell;
            any = true;
        }

        private static float Area(Rect r) => r.width * r.height;
    }
}
