using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Yoji.EditorDebug.Ui
{
    /// 一次观测请求的共享状态：屏幕尺寸、命中器、语义 id 缓存与坐标换算。只在主线程构造与使用。
    internal sealed class UiContext
    {
        // TMP 不是本包依赖（2022 在 com.unity.textmeshpro，Unity 6 并入 ugui）；只经反射按需读取。
        private static readonly Type s_TmpTextType = FindOptionalType("TMPro.TMP_Text", "Unity.TextMeshPro", "UnityEngine.UI");
        private static readonly PropertyInfo s_TmpTextProperty = s_TmpTextType != null ? s_TmpTextType.GetProperty("text", BindingFlags.Instance | BindingFlags.Public) : null;
        private static readonly PropertyInfo s_TmpOverflowProperty = s_TmpTextType != null ? s_TmpTextType.GetProperty("isTextOverflowing", BindingFlags.Instance | BindingFlags.Public) : null;
        private static readonly PropertyInfo s_TmpFontSizeProperty = s_TmpTextType != null ? s_TmpTextType.GetProperty("fontSize", BindingFlags.Instance | BindingFlags.Public) : null;
        private static readonly Type s_TmpInputType = FindOptionalType("TMPro.TMP_InputField", "Unity.TextMeshPro", "UnityEngine.UI");
        private static readonly PropertyInfo s_TmpInputTextProperty = s_TmpInputType != null ? s_TmpInputType.GetProperty("text", BindingFlags.Instance | BindingFlags.Public) : null;

        private static readonly List<CanvasGroup> s_Groups = new List<CanvasGroup>();
        private static readonly List<int> s_ChainA = new List<int>();
        private static readonly List<int> s_ChainB = new List<int>();

        /// Size the game is laid out for. Screen is that size only inside a player frame; on the Edit-mode tick it is
        /// whichever Editor window is current.
        public static Vector2 ScreenSize => EditorApplication.isPlaying
            ? new Vector2(Screen.width, Screen.height)
            : EditModeScreenSize();

        // Ask an overlay canvas: Handles.GetMainGameViewSize returns 640x480 when no Game view is open, while canvases
        // and cameras keep the last size.
        private static Vector2 EditModeScreenSize()
        {
            var probe = EditorUtility.CreateGameObjectWithHideFlags("UiScreenSizeProbe", HideFlags.HideAndDontSave, typeof(Canvas));
            try
            {
                var canvas = probe.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                return canvas.renderingDisplaySize;
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
        }

        public readonly int Width;
        public readonly int Height;
        public readonly UiRaycast Raycast = new UiRaycast();

        private readonly Dictionary<Transform, string> m_Ids = new Dictionary<Transform, string>();
        private readonly Vector3[] m_Corners = new Vector3[4];
        private readonly StringBuilder m_Builder = new StringBuilder();
        private readonly Dictionary<UnityEngine.SceneManagement.Scene, GameObject[]> m_SceneRoots = new Dictionary<UnityEngine.SceneManagement.Scene, GameObject[]>();

        public UiContext()
        {
            Width = (int)Raycast.ScreenSize.x;
            Height = (int)Raycast.ScreenSize.y;
        }

        /// Screen.safeArea is the simulated device's when a Device Simulator is open, also in Edit mode. Without one it
        /// covers exactly the window Screen describes, so it stands for "no cutouts".
        public Rect SafeArea
        {
            get
            {
                var safe = Screen.safeArea;
                return safe == new Rect(0f, 0f, Screen.width, Screen.height) ? new Rect(0f, 0f, Width, Height) : safe;
            }
        }

        /// 稳定语义 id：层级路径，同名兄弟（含同名场景根）才追加 [i]。
        /// 根 canvas 位于场景根时路径从它起（省掉无意义的前缀）；挂在别的节点下时（如世界空间点击区挂在各自的角色根下）
        /// 从场景根起，否则多个同名根 canvas 会撞成同一个 id。
        public string IdOf(Transform t)
        {
            if (t == null)
                return null;
            if (m_Ids.TryGetValue(t, out var id))
                return id;

            var canvas = t.GetComponentInParent<Canvas>();
            var root = canvas != null ? canvas.rootCanvas.transform : null;
            var stop = root != null && root.parent == null ? root : null;
            m_Builder.Length = 0;
            AppendSegments(t, stop, m_Builder);
            id = m_Builder.ToString();
            m_Ids[t] = id;
            return id;
        }

        private void AppendSegments(Transform t, Transform stop, StringBuilder sb)
        {
            if (t != stop && t.parent != null)
            {
                AppendSegments(t.parent, stop, sb);
                sb.Append('/');
            }
            sb.Append(t.name);

            int index = t.parent != null ? SiblingIndex(t) : SceneRootIndex(t);
            if (index >= 0)
                sb.Append('[').Append(index).Append(']');
        }

        // 同名兄弟中的序号；无同名兄弟返回 -1
        private static int SiblingIndex(Transform t)
        {
            var parent = t.parent;
            int same = 0, index = 0;
            for (int i = 0; i < parent.childCount; i++)
            {
                var sibling = parent.GetChild(i);
                if (sibling.name != t.name)
                    continue;
                if (sibling == t)
                    index = same;
                same++;
            }
            return same > 1 ? index : -1;
        }

        private int SceneRootIndex(Transform t)
        {
            var scene = t.gameObject.scene;
            if (!m_SceneRoots.TryGetValue(scene, out var roots))
            {
                roots = scene.IsValid() && scene.isLoaded ? scene.GetRootGameObjects() : new GameObject[0];
                m_SceneRoots[scene] = roots;
            }
            int same = 0, index = 0;
            foreach (var go in roots)
            {
                if (go.name != t.name)
                    continue;
                if (go.transform == t)
                    index = same;
                same++;
            }
            return same > 1 ? index : -1;
        }

        /// 场景根起的完整层级路径（不带下标），给 /invoke 或人工定位用。
        public static string FullPath(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent)
                sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        /// RectTransform 的屏幕包围矩形，Unity 屏幕坐标（左下原点）。
        public Rect ScreenRect(RectTransform rt)
            => ScreenRectWithPadding(rt, Vector4.zero);

        /// 带 RectMask2D padding (x=left, y=bottom, z=right, w=top) 的屏幕包围矩形（左下原点）。
        public Rect ScreenRectWithPadding(RectTransform rt, Vector4 padding)
        {
            var canvas = rt.GetComponentInParent<Canvas>();
            var camera = canvas != null ? EventCamera(canvas) : null;
            if (padding == Vector4.zero)
            {
                rt.GetWorldCorners(m_Corners);
            }
            else
            {
                var r = rt.rect;
                float xMin = r.xMin + padding.x;
                float yMin = r.yMin + padding.y;
                float xMax = r.xMax - padding.z;
                float yMax = r.yMax - padding.w;
                if (xMax <= xMin || yMax <= yMin)
                {
                    Vector2 c = RectTransformUtility.WorldToScreenPoint(camera, rt.TransformPoint(r.center));
                    return new Rect(c.x, c.y, 0f, 0f);
                }
                m_Corners[0] = rt.TransformPoint(new Vector3(xMin, yMin, 0f));
                m_Corners[1] = rt.TransformPoint(new Vector3(xMin, yMax, 0f));
                m_Corners[2] = rt.TransformPoint(new Vector3(xMax, yMax, 0f));
                m_Corners[3] = rt.TransformPoint(new Vector3(xMax, yMin, 0f));
            }
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, m_Corners[0]);
            Vector2 max = min;
            for (int i = 1; i < 4; i++)
            {
                Vector2 p = RectTransformUtility.WorldToScreenPoint(camera, m_Corners[i]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// 计算祖先 RectMask2D / Mask 对节点的屏幕裁剪交集（左下原点）；无遮罩返回 false。
        public bool TryGetClipRect(Transform t, out Rect clipScreen)
        {
            clipScreen = default;
            if (t == null)
                return false;
            if (t.TryGetComponent<MaskableGraphic>(out var maskable) && !maskable.maskable)
                return false;
            if (t.TryGetComponent<Canvas>(out var ownCanvas) && ownCanvas.overrideSorting)
                return false;

            bool hasMask = false;
            for (var p = t.parent; p != null; p = p.parent)
            {
                if (p.TryGetComponent<RectMask2D>(out var rectMask) && rectMask.isActiveAndEnabled)
                    IntersectMask(ref clipScreen, ref hasMask, ScreenRectWithPadding(rectMask.rectTransform, rectMask.padding));
                if (p.TryGetComponent<Mask>(out var mask) && mask.isActiveAndEnabled && mask.MaskEnabled())
                    IntersectMask(ref clipScreen, ref hasMask, ScreenRect(mask.rectTransform));

                if (p.TryGetComponent<Canvas>(out var canvas) && (canvas.isRootCanvas || canvas.overrideSorting))
                    break;
            }
            return hasMask;
        }

        private static void IntersectMask(ref Rect clip, ref bool hasMask, Rect next)
        {
            if (!hasMask)
            {
                clip = next;
                hasMask = true;
                return;
            }
            float xMin = Mathf.Max(clip.xMin, next.xMin);
            float yMin = Mathf.Max(clip.yMin, next.yMin);
            float xMax = Mathf.Min(clip.xMax, next.xMax);
            float yMax = Mathf.Min(clip.yMax, next.yMax);
            clip = xMax <= xMin || yMax <= yMin
                ? new Rect(next.center.x, next.center.y, 0f, 0f)
                : Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        /// 输出坐标统一为左上原点整数像素，与截图一致。
        public JObject RectJson(Rect r) => new JObject
        {
            ["x"] = Mathf.RoundToInt(r.xMin),
            ["y"] = Mathf.RoundToInt(Height - r.yMax),
            ["w"] = Mathf.RoundToInt(r.width),
            ["h"] = Mathf.RoundToInt(r.height),
        };

        public bool OnScreen(Vector2 p) => p.x >= 0f && p.y >= 0f && p.x < Width && p.y < Height;

        /// 矩形与屏幕交集占屏幕面积的比例。
        public float Coverage(Rect r)
        {
            if (Width <= 0 || Height <= 0)
                return 0f;
            float w = Mathf.Min(r.xMax, Width) - Mathf.Max(r.xMin, 0f);
            float h = Mathf.Min(r.yMax, Height) - Mathf.Max(r.yMin, 0f);
            return w <= 0f || h <= 0f ? 0f : w * h / ((float)Width * Height);
        }

        /// 按 overlay 绘制：ScreenSpaceCamera 没挂相机时 Unity 也走 overlay 通道。
        public static bool DrawsAsOverlay(Canvas root) =>
            root.renderMode == RenderMode.ScreenSpaceOverlay
            || (root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera == null);

        /// 不参与 uGUI 绘制与命中。Graphic 本身不 RequireComponent CanvasRenderer：世界空间 TMPro.TextMeshPro
        /// 走 MeshRenderer、没有 CanvasRenderer，直接读 canvasRenderer.cull 会抛 MissingComponentException。
        public static bool Culled(Graphic graphic) =>
            !graphic.TryGetComponent(out CanvasRenderer renderer) || renderer.cull;

        /// 与 GraphicRaycaster.eventCamera 同规则；嵌套 canvas 继承根 canvas 的渲染模式与相机。
        public static Camera EventCamera(Canvas canvas)
        {
            var root = canvas.rootCanvas;
            if (root.renderMode == RenderMode.ScreenSpaceOverlay
                || (root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera == null))
                return null;
            return root.worldCamera != null ? root.worldCamera : Camera.main;
        }

        /// single-screen API 只观测主显示器，显示器选择与 GraphicRaycaster 一致。
        public static bool OnPrimaryDisplay(Canvas canvas)
        {
            var camera = EventCamera(canvas);
            return (camera != null ? camera.targetDisplay : canvas.targetDisplay) == 0;
        }

        /// CanvasGroup 链遇 ignoreParentGroups 截断；overrideSorting 只截断父级 blocksRaycasts。
        public static void GroupState(Transform t, out float alpha, out bool interactable, out bool blocksRaycasts)
        {
            alpha = 1f;
            interactable = true;
            blocksRaycasts = true;
            bool collectRaycasts = true;
            for (var x = t; x != null; x = x.parent)
            {
                x.GetComponents(s_Groups);
                bool stop = false;
                for (int i = 0; i < s_Groups.Count; i++)
                {
                    var group = s_Groups[i];
                    if (!group.enabled)
                        continue;
                    alpha *= group.alpha;
                    interactable &= group.interactable;
                    if (collectRaycasts)
                        blocksRaycasts &= group.blocksRaycasts;
                    stop |= group.ignoreParentGroups;
                }
                if (stop)
                    break;
                var canvas = x.GetComponent<Canvas>();
                if (canvas != null && canvas.overrideSorting)
                    collectRaycasts = false;
            }
        }

        public static string TextOf(Graphic graphic)
        {
            if (graphic is Text text)
                return text.text;
            if (s_TmpTextProperty != null && s_TmpTextType.IsInstanceOfType(graphic))
                return s_TmpTextProperty.GetValue(graphic) as string;
            return null;
        }

        public static bool IsTextOverflowing(Graphic graphic)
        {
            if (graphic == null || !graphic.isActiveAndEnabled)
                return false;
            if (s_TmpOverflowProperty != null && s_TmpTextType.IsInstanceOfType(graphic))
                return s_TmpOverflowProperty.GetValue(graphic) is bool overflowing && overflowing;
            if (graphic is Text uiText)
            {
                if (string.IsNullOrEmpty(uiText.text) || uiText.font == null)
                    return false;
                var size = uiText.rectTransform.rect.size;
                if (size.x <= 0.5f || size.y <= 0.5f)
                    return true;
                if (uiText.preferredHeight > size.y + 0.5f)
                    return true;
                if (uiText.horizontalOverflow == HorizontalWrapMode.Overflow && uiText.preferredWidth > size.x + 0.5f)
                    return true;
            }
            return false;
        }

        public static float? FontSizeOf(Graphic graphic)
        {
            if (graphic == null)
                return null;
            if (graphic is Text uiText)
                return uiText.fontSize;
            if (s_TmpFontSizeProperty != null && s_TmpTextType.IsInstanceOfType(graphic)
                && s_TmpFontSizeProperty.GetValue(graphic) is float fontSize)
                return (float)Math.Round(fontSize, 2);
            return null;
        }

        public static JToken ValueOf(Transform t, int maxChars = 80)
        {
            if (t == null)
                return null;
            if (t.TryGetComponent<Toggle>(out var toggle))
                return toggle.isOn;
            if (t.TryGetComponent<Slider>(out var slider))
                return Math.Round((double)slider.value, 4);
            if (t.TryGetComponent<Scrollbar>(out var scrollbar))
                return Math.Round((double)scrollbar.value, 4);
            if (t.TryGetComponent<ScrollRect>(out var scrollRect) && scrollRect.content != null)
            {
                var pos = scrollRect.normalizedPosition;
                return new JObject
                {
                    ["x"] = Math.Round((double)pos.x, 4),
                    ["y"] = Math.Round((double)pos.y, 4),
                };
            }
            if (t.TryGetComponent<InputField>(out var inputField))
                return BoundString(inputField.text, maxChars);
            if (s_TmpInputTextProperty != null)
            {
                foreach (var comp in t.GetComponents<Component>())
                {
                    if (comp != null && s_TmpInputType.IsInstanceOfType(comp))
                        return BoundString(s_TmpInputTextProperty.GetValue(comp) as string, maxChars);
                }
            }
            return null;
        }

        private static string BoundString(string value, int maxChars)
        {
            var text = value ?? string.Empty;
            return text.Length > maxChars ? text.Substring(0, maxChars) : text;
        }

        private static Type FindOptionalType(string fullName, params string[] assemblyNames)
        {
            foreach (var asm in assemblyNames)
            {
                var found = Type.GetType(fullName + ", " + asm);
                if (found != null)
                    return found;
            }
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                var found = loaded.GetType(fullName, false);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// 层级先后：a 在 b 之前返回负数。跨场景按加载序（DontDestroyOnLoad 不在列表里，排最后），同场景按逐级 sibling index 字典序。
        public static int CompareHierarchy(Transform a, Transform b)
        {
            var sceneA = a.gameObject.scene;
            var sceneB = b.gameObject.scene;
            if (sceneA != sceneB)
                return SceneOrder(sceneA).CompareTo(SceneOrder(sceneB));
            Chain(a, s_ChainA);
            Chain(b, s_ChainB);
            int n = Mathf.Min(s_ChainA.Count, s_ChainB.Count);
            for (int i = 0; i < n; i++)
            {
                if (s_ChainA[i] != s_ChainB[i])
                    return s_ChainA[i].CompareTo(s_ChainB[i]);
            }
            return s_ChainA.Count.CompareTo(s_ChainB.Count);
        }

        // Scene.handle 在 Unity 6.3 起不再是 int，不能拿来比
        private static int SceneOrder(UnityEngine.SceneManagement.Scene scene)
        {
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i) == scene)
                    return i;
            }
            return int.MaxValue;
        }

        private static void Chain(Transform t, List<int> chain)
        {
            chain.Clear();
            for (var x = t; x != null; x = x.parent)
                chain.Add(x.GetSiblingIndex());
            chain.Reverse();
        }
    }
}
