using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Yoji.EditorCore;

namespace Yoji.EditorDebug.Ui
{
    /// GET|POST /ui/viewport：查询或切换 GameView 固定像素分辨率（单个可复用临时槽 "u3d-ai-viewport"），
    /// 并在 PlayMode 下等待 2 帧让 CanvasScaler / LayoutGroup 稳定后回读 screen / safeArea；支持 reset 恢复。
    internal static class UiViewport
    {
        internal const string TemporarySlotName = "u3d-ai-viewport";
        internal const int MinDimension = 64;
        internal const int MaxDimension = 8192;
        private const string k_SavedIndexKey = "Yoji.EditorDebug.UiViewport.SavedSizeIndex";

        private static readonly Assembly s_EditorAssembly = typeof(Editor).Assembly;
        private static readonly Type s_GameViewType = s_EditorAssembly.GetType("UnityEditor.GameView");
        private static readonly PropertyInfo s_SelectedIndexProp = s_GameViewType?.GetProperty(
            "selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Type s_SizesType = s_EditorAssembly.GetType("UnityEditor.GameViewSizes");
        private static readonly Type s_GroupType = s_EditorAssembly.GetType("UnityEditor.GameViewSizeGroup");
        private static readonly Type s_SizeType = s_EditorAssembly.GetType("UnityEditor.GameViewSize");
        private static readonly Type s_SizeKindType = s_EditorAssembly.GetType("UnityEditor.GameViewSizeType");

        private static readonly PropertyInfo s_CurrentGroupTypeProp = s_SizesType?.GetProperty(
            "currentGroupType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo s_GetGroupMethod = s_SizesType?.GetMethod(
            "GetGroup", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo s_GetTotalCountMethod = s_GroupType?.GetMethod("GetTotalCount");
        private static readonly MethodInfo s_IsCustomSizeMethod = s_GroupType?.GetMethod("IsCustomSize");
        private static readonly MethodInfo s_GetGameViewSizeMethod = s_GroupType?.GetMethod("GetGameViewSize");
        private static readonly MethodInfo s_AddCustomSizeMethod = s_GroupType?.GetMethod("AddCustomSize");
        private static readonly MethodInfo s_RemoveCustomSizeMethod = s_GroupType?.GetMethod("RemoveCustomSize");

        private static readonly PropertyInfo s_BaseTextProp = s_SizeType?.GetProperty("baseText");
        private static readonly PropertyInfo s_SizeKindProp = s_SizeType?.GetProperty("sizeType");
        private static readonly PropertyInfo s_WidthProp = s_SizeType?.GetProperty("width");
        private static readonly PropertyInfo s_HeightProp = s_SizeType?.GetProperty("height");

        public static JObject Execute(JObject req, bool allowMutate, out long elapsedMs)
        {
            if (!allowMutate)
                return RunInFrame(ReadState, out elapsedMs, minFrames: 1);

            bool reset = req["reset"] != null && req["reset"].Type != JTokenType.Null && req.Value<bool>("reset");
            int? w = IntArg(req, "w");
            int? h = IntArg(req, "h");

            if (reset)
            {
                if (w.HasValue || h.HasValue)
                    throw new ArgumentException("ui/viewport 'reset' cannot be combined with 'w' or 'h'");
                MainThreadDispatcher.Run(() =>
                {
                    if (EditorApplication.isPlaying && EditorApplication.isPaused)
                        throw new InvalidOperationException("ui/viewport requires EditMode or an advancing PlayMode frame; resume the Editor");
                    ApplyReset();
                    return null;
                }, out _);
                return RunInFrame(() => ReadState(resetFlag: true), out elapsedMs, minFrames: 2);
            }

            if (!w.HasValue && !h.HasValue)
                return RunInFrame(ReadState, out elapsedMs, minFrames: 1);

            if (!w.HasValue || !h.HasValue)
                throw new ArgumentException("ui/viewport requires both 'w' and 'h' integers");
            if (w.Value < MinDimension || w.Value > MaxDimension || h.Value < MinDimension || h.Value > MaxDimension)
                throw new ArgumentException("ui/viewport 'w' and 'h' must be in " + MinDimension + ".." + MaxDimension);

            MainThreadDispatcher.Run(() =>
            {
                if (EditorApplication.isPlaying && EditorApplication.isPaused)
                    throw new InvalidOperationException("ui/viewport requires EditMode or an advancing PlayMode frame; resume the Editor");
                ApplyResolution(w.Value, h.Value);
                return null;
            }, out _);
            return RunInFrame(ReadState, out elapsedMs, minFrames: 2);
        }

        private static JObject RunInFrame(Func<JObject> work, out long elapsedMs, int minFrames)
            => (JObject)UiFrameDispatcher.Run(() => work(), out elapsedMs, minFrames);

        internal static JObject QueryForTests()
            => ReadState();

        internal static void ApplyResolution(int width, int height)
        {
            var group = GetCurrentSizeGroup();
            var view = EnsureGameView();
            int currentSelected = GetSelectedIndex(view);
            int slotIndex = FindCustomSlotIndex(group);

            if (SessionState.GetInt(k_SavedIndexKey, -1) < 0 && (slotIndex < 0 || currentSelected != slotIndex))
                SessionState.SetInt(k_SavedIndexKey, currentSelected);

            int matchingIndex = FindMatchingFixedIndex(group, width, height, skipIndex: slotIndex);
            int targetIndex;
            if (matchingIndex >= 0)
            {
                int removedCountBefore = RemoveAllTemporarySlots(group, out int lowestRemoved);
                if (removedCountBefore > 0 && lowestRemoved >= 0)
                {
                    AdjustSavedIndexAfterRemoval(lowestRemoved);
                    if (matchingIndex > lowestRemoved)
                        matchingIndex--;
                }
                targetIndex = matchingIndex;
            }
            else
            {
                int removed = RemoveAllTemporarySlots(group, out int lowestRemoved);
                if (removed > 0 && lowestRemoved >= 0)
                    AdjustSavedIndexAfterRemoval(lowestRemoved);

                var fixedKind = Enum.Parse(s_SizeKindType, "FixedResolution");
                var customSize = Activator.CreateInstance(s_SizeType, new[] { fixedKind, width, height, (object)TemporarySlotName });
                s_AddCustomSizeMethod.Invoke(group, new[] { customSize });
                targetIndex = GetTotalCount(group) - 1;
            }

            SetSelectedIndex(view, targetIndex);
            RepaintGameView(view);
        }

        internal static void ApplyReset()
        {
            var group = GetCurrentSizeGroup();
            var view = FindExistingGameView();
            int savedIndex = SessionState.GetInt(k_SavedIndexKey, -1);

            int removed = RemoveAllTemporarySlots(group, out int lowestRemoved);
            if (removed > 0 && lowestRemoved >= 0 && savedIndex > lowestRemoved)
                savedIndex--;

            SessionState.SetInt(k_SavedIndexKey, -1);

            if (view != null)
            {
                int total = GetTotalCount(group);
                if (savedIndex >= 0 && savedIndex < total)
                    SetSelectedIndex(view, savedIndex);
                else if (GetSelectedIndex(view) >= total && total > 0)
                    SetSelectedIndex(view, total - 1);
                RepaintGameView(view);
            }
        }

        private static JObject ReadState() => ReadState(resetFlag: false);

        private static JObject ReadState(bool resetFlag)
        {
            Canvas.ForceUpdateCanvases();
            var ctx = new UiContext();
            var group = GetCurrentSizeGroup();
            var view = FindExistingGameView() ?? EnsureGameView();
            int selected = view != null ? GetSelectedIndex(view) : -1;
            int slotIndex = FindCustomSlotIndex(group);

            var state = new JObject
            {
                ["screen"] = new JObject { ["w"] = ctx.Width, ["h"] = ctx.Height },
                ["safeArea"] = ctx.RectJson(ctx.SafeArea),
                ["selectedIndex"] = selected,
                ["customSlotActive"] = slotIndex >= 0,
            };
            if (resetFlag)
                state["reset"] = true;
            return state;
        }

        private static void AdjustSavedIndexAfterRemoval(int removedTotalIndex)
        {
            int saved = SessionState.GetInt(k_SavedIndexKey, -1);
            if (saved > removedTotalIndex)
                SessionState.SetInt(k_SavedIndexKey, saved - 1);
        }

        private static object GetCurrentSizeGroup()
        {
            var singletonType = typeof(ScriptableSingleton<>).MakeGenericType(s_SizesType);
            var sizes = singletonType.GetProperty("instance").GetValue(null);
            var groupType = s_CurrentGroupTypeProp.GetValue(sizes);
            return s_GetGroupMethod.Invoke(sizes, new[] { groupType });
        }

        private static EditorWindow FindExistingGameView()
        {
            var found = Resources.FindObjectsOfTypeAll(s_GameViewType);
            return found != null && found.Length > 0 ? found[0] as EditorWindow : null;
        }

        private static EditorWindow EnsureGameView()
            => FindExistingGameView() ?? EditorWindow.GetWindow(s_GameViewType, false, null, false);

        private static int GetSelectedIndex(EditorWindow view)
            => (int)s_SelectedIndexProp.GetValue(view);

        private static void SetSelectedIndex(EditorWindow view, int index)
            => s_SelectedIndexProp.SetValue(view, index);

        private static void RepaintGameView(EditorWindow view)
        {
            view.ShowTab(); // a Game view behind another tab never applies a new size
            view.Repaint();
            InternalEditorUtility.RepaintAllViews();
            if (EditorApplication.isPlaying)
                EditorApplication.QueuePlayerLoopUpdate();
        }

        private static int GetTotalCount(object group)
            => (int)s_GetTotalCountMethod.Invoke(group, null);

        private static int FindCustomSlotIndex(object group)
        {
            int total = GetTotalCount(group);
            for (int i = 0; i < total; i++)
            {
                if (!(bool)s_IsCustomSizeMethod.Invoke(group, new object[] { i }))
                    continue;
                var size = s_GetGameViewSizeMethod.Invoke(group, new object[] { i });
                var name = s_BaseTextProp.GetValue(size) as string;
                if (string.Equals(name, TemporarySlotName, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private static int RemoveAllTemporarySlots(object group, out int lowestRemoved)
        {
            int removed = 0;
            lowestRemoved = -1;
            int total = GetTotalCount(group);
            for (int i = total - 1; i >= 0; i--)
            {
                if (!(bool)s_IsCustomSizeMethod.Invoke(group, new object[] { i }))
                    continue;
                var size = s_GetGameViewSizeMethod.Invoke(group, new object[] { i });
                var name = s_BaseTextProp.GetValue(size) as string;
                if (!string.Equals(name, TemporarySlotName, StringComparison.Ordinal))
                    continue;
                s_RemoveCustomSizeMethod.Invoke(group, new object[] { i });
                removed++;
                lowestRemoved = i;
            }
            return removed;
        }

        private static int FindMatchingFixedIndex(object group, int width, int height, int skipIndex)
        {
            int fixedKind = Convert.ToInt32(Enum.Parse(s_SizeKindType, "FixedResolution"));
            int total = GetTotalCount(group);
            for (int i = 0; i < total; i++)
            {
                if (i == skipIndex)
                    continue;
                var size = s_GetGameViewSizeMethod.Invoke(group, new object[] { i });
                int kind = Convert.ToInt32(s_SizeKindProp.GetValue(size));
                if (kind == fixedKind
                    && (int)s_WidthProp.GetValue(size) == width
                    && (int)s_HeightProp.GetValue(size) == height)
                    return i;
            }
            return -1;
        }

        private static int? IntArg(JObject req, string key)
        {
            var token = req[key];
            if (token == null || token.Type == JTokenType.Null)
                return null;
            if (token.Type == JTokenType.Integer && (long)token >= int.MinValue && (long)token <= int.MaxValue)
                return (int)token;
            if (token.Type == JTokenType.String && int.TryParse((string)token, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed))
                return parsed;
            throw new ArgumentException("ui/viewport '" + key + "' must be an integer, got " + token.ToString(Newtonsoft.Json.Formatting.None));
        }
    }
}
