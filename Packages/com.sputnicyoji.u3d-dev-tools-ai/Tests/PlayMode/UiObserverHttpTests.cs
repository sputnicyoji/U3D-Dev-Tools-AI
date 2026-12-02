#if UNITY_EDITOR
using System.Collections;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Yoji.EditorDebug.Tests
{
    public sealed class UiObserverHttpTests
    {
        private GameObject m_Root;
        private GameObject m_EventRoot;
        private UnityEditor.EditorWindow m_View;
        private object m_Group;
        private int m_PreviousSize;
        private int m_CustomSize;

        private const string k_DeferTestKey = "__u3d_http_defer_test";

        [TearDown]
        public void TearDown()
        {
            PlayerPrefs.DeleteKey(k_DeferTestKey);
            if (m_Root != null) Object.DestroyImmediate(m_Root);
            if (m_EventRoot != null) Object.DestroyImmediate(m_EventRoot);
            if (m_View == null) return;
            m_View.GetType().GetProperty("selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(m_View, m_PreviousSize);
            m_Group.GetType().GetMethod("RemoveCustomSize").Invoke(m_Group, new object[] { m_CustomSize });
        }

        [UnityTest]
        public IEnumerator HttpObservation_MatchesGameFrameViewportAndRaycast()
        {
            SetViewport();
            yield return null;
            yield return null;
            var root = new GameObject("HttpViewport", typeof(Canvas), typeof(GraphicRaycaster));
            m_Root = root;
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            root.GetComponent<Canvas>().sortingOrder = short.MaxValue;
            var button = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
            button.transform.SetParent(root.transform, false);
            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(100, 100);
            var eventRoot = EventSystem.current == null ? new GameObject("HttpEvents", typeof(EventSystem)) : null;
            m_EventRoot = eventRoot;
            var probe = root.AddComponent<TestViewportProbe>();
            var deadline = UnityEditor.EditorApplication.timeSinceStartup + 10;
            while ((probe.Top == null || probe.Width != 1080 || probe.Height != 1920) && UnityEditor.EditorApplication.timeSinceStartup < deadline)
                yield return null;
            var width = probe.Width;
            var height = probe.Height;
            Assert.That(probe.Top, Is.SameAs(button));
            var port = (int)System.Type.GetType("Yoji.EditorDebug.EditorDebugMCP, Yoji.EditorDebug.Editor").GetField("s_Port", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var snapshotTask = Task.Run(() => Read(port, "/ui/snapshot"));
            while (!snapshotTask.IsCompleted) yield return null;
            var snapshot = snapshotTask.GetAwaiter().GetResult();
            var hitTask = Task.Run(() => Read(port, "/ui/hit?x=" + width / 2 + "&y=" + height / 2));
            while (!hitTask.IsCompleted) yield return null;
            var hit = hitTask.GetAwaiter().GetResult();
            WriteReceipt("frame", new JObject { ["width"] = width, ["height"] = height, ["nativeTop"] = probe.Top.name });
            Assert.That(width, Is.EqualTo(1080));
            Assert.That(height, Is.EqualTo(1920));
            Assert.That((bool)snapshot["ok"], Is.True, snapshot.ToString());
            Assert.That((bool)hit["ok"], Is.True, hit.ToString());
            Assert.That((int)snapshot["result"]["meta"]["screen"]["w"], Is.EqualTo(width));
            Assert.That((int)snapshot["result"]["meta"]["screen"]["h"], Is.EqualTo(height));
            Assert.That((int)hit["result"]["screen"]["w"], Is.EqualTo(width));
            Assert.That((int)hit["result"]["screen"]["h"], Is.EqualTo(height));
            Assert.That((string)hit["result"]["top"], Is.EqualTo("HttpViewport/Button"));
            var node = ((JArray)snapshot["result"]["nodes"]).First;
            foreach (var candidate in (JArray)snapshot["result"]["nodes"])
                if ((string)candidate["id"] == "HttpViewport/Button") node = candidate;
            Assert.That((string)node["id"], Is.EqualTo("HttpViewport/Button"));
            Assert.That((bool)node["hitTop"], Is.True);

            // Live /ui/act runs in PlayMode game frame matching the 1080x1920 GameView
            int clicked = 0;
            button.GetComponent<Button>().onClick.AddListener(() => clicked++);
            var actTask = Task.Run(() => PostJson(port, "/ui/act", new JObject { ["id"] = "HttpViewport/Button" }));
            while (!actTask.IsCompleted) yield return null;
            var actReply = actTask.GetAwaiter().GetResult();
            Assert.That((bool)actReply["ok"], Is.True, actReply.ToString());
            Assert.That((bool)actReply["result"]["acted"], Is.True, actReply.ToString());
            Assert.That(clicked, Is.EqualTo(1));

            // Semantic --to-id drag over HTTP in PlayMode game frame
            var dragSrc = new GameObject("DragSrc", typeof(RectTransform), typeof(Image), typeof(TestDragReceiver));
            dragSrc.transform.SetParent(root.transform, false);
            var srcRt = dragSrc.GetComponent<RectTransform>();
            srcRt.anchorMin = srcRt.anchorMax = new Vector2(0.2f, 0.2f);
            srcRt.sizeDelta = new Vector2(120, 120);

            var dropDst = new GameObject("DropDst", typeof(RectTransform), typeof(Image), typeof(TestPointerRecorder));
            dropDst.transform.SetParent(root.transform, false);
            var dstRt = dropDst.GetComponent<RectTransform>();
            dstRt.anchorMin = dstRt.anchorMax = new Vector2(0.8f, 0.2f);
            dstRt.sizeDelta = new Vector2(120, 120);
            yield return null;

            var dragTask = Task.Run(() => PostJson(port, "/ui/act", new JObject
            {
                ["id"] = "HttpViewport/DragSrc",
                ["action"] = "drag",
                ["toId"] = "HttpViewport/DropDst",
            }));
            while (!dragTask.IsCompleted) yield return null;
            var dragReply = dragTask.GetAwaiter().GetResult();
            Assert.That((bool)dragReply["ok"], Is.True, dragReply.ToString());
            Assert.That((bool)dragReply["result"]["acted"], Is.True, dragReply.ToString());
            Assert.That((string)dragReply["result"]["dropHandler"], Is.EqualTo("HttpViewport/DropDst"));
            Assert.That(dropDst.GetComponent<TestPointerRecorder>().Drops, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator HttpViewport_QueriesSwitchesSettlesAndResetsCleanly()
        {
            var root = new GameObject("ViewportRoot", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            m_Root = root;
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            yield return null;

            int port = (int)System.Type.GetType("Yoji.EditorDebug.EditorDebugMCP, Yoji.EditorDebug.Editor")
                .GetField("s_Port", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

            System.Exception failure = null;
            JObject initial = null;
            JObject portrait = null;
            JObject landscape = null;
            JObject reset = null;

            var queryTask = Task.Run(() => ReadRaw(port, "/ui/viewport"));
            while (!queryTask.IsCompleted) yield return null;
            try { initial = queryTask.GetAwaiter().GetResult(); }
            catch (System.Exception ex) { failure = ex; }

            if (failure == null)
            {
                var portraitTask = Task.Run(() => PostJson(port, "/ui/viewport", new JObject { ["w"] = 1081, ["h"] = 1921 }));
                while (!portraitTask.IsCompleted) yield return null;
                try { portrait = portraitTask.GetAwaiter().GetResult(); }
                catch (System.Exception ex) { failure = ex; }
            }

            if (failure == null)
            {
                var landscapeTask = Task.Run(() => PostJson(port, "/ui/viewport", new JObject { ["w"] = 1280, ["h"] = 720 }));
                while (!landscapeTask.IsCompleted) yield return null;
                try { landscape = landscapeTask.GetAwaiter().GetResult(); }
                catch (System.Exception ex) { failure = ex; }
            }

            var resetTask = Task.Run(() => PostJson(port, "/ui/viewport", new JObject { ["reset"] = true }));
            while (!resetTask.IsCompleted) yield return null;
            try { reset = resetTask.GetAwaiter().GetResult(); }
            catch (System.Exception ex) { if (failure == null) failure = ex; }

            if (failure != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();

            Assert.That((bool)initial["ok"], Is.True, initial.ToString());
            int initialIndex = (int)initial["result"]["selectedIndex"];
            Assert.That((bool)portrait["ok"], Is.True, portrait.ToString());
            Assert.That((int)portrait["result"]["screen"]["w"], Is.EqualTo(1081), portrait.ToString());
            Assert.That((int)portrait["result"]["screen"]["h"], Is.EqualTo(1921), portrait.ToString());
            Assert.That((bool)portrait["result"]["customSlotActive"], Is.True, portrait.ToString());

            Assert.That((bool)landscape["ok"], Is.True, landscape.ToString());
            Assert.That((int)landscape["result"]["screen"]["w"], Is.EqualTo(1280), landscape.ToString());
            Assert.That((int)landscape["result"]["screen"]["h"], Is.EqualTo(720), landscape.ToString());

            Assert.That((bool)reset["ok"], Is.True, reset.ToString());
            Assert.That((bool)reset["result"]["customSlotActive"], Is.False, reset.ToString());
            Assert.That((int)reset["result"]["selectedIndex"], Is.EqualTo(initialIndex), reset.ToString());
        }

        [UnityTest]
        public IEnumerator HttpWait_EvaluatesDelayedCoroutinesAndBoundedTimeouts()
        {
            var root = new GameObject("WaitRoot", typeof(Canvas), typeof(GraphicRaycaster));
            m_Root = root;
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            if (EventSystem.current == null)
                m_EventRoot = new GameObject("WaitEvents", typeof(EventSystem));

            var btnGo = new GameObject("ClaimBtn", typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(root.transform, false);
            var btnRt = btnGo.GetComponent<RectTransform>();
            btnRt.anchorMin = btnRt.anchorMax = new Vector2(0.5f, 0.5f);
            btnRt.sizeDelta = new Vector2(180, 80);

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelGo.transform.SetParent(btnGo.transform, false);
            var labelText = labelGo.GetComponent<Text>();
            labelText.text = "Loading...";

            var blockerGo = new GameObject("Cover", typeof(RectTransform), typeof(TestGuideMask));
            blockerGo.transform.SetParent(root.transform, false);
            var blockerRt = blockerGo.GetComponent<RectTransform>();
            blockerRt.anchorMin = Vector2.zero;
            blockerRt.anchorMax = Vector2.one;
            blockerRt.offsetMin = blockerRt.offsetMax = Vector2.zero;

            yield return null;
            int port = (int)System.Type.GetType("Yoji.EditorDebug.EditorDebugMCP, Yoji.EditorDebug.Editor")
                .GetField("s_Port", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

            // Flip cover off & update text after 4 PlayMode frames via coroutine
            var runner = root.AddComponent<TestPointerRecorder>();
            runner.StartCoroutine(FlipAfterFrames(blockerGo, labelText, 4, "Ready!"));

            var clickTask = Task.Run(() => PostJson(port, "/ui/wait", new JObject
            {
                ["id"] = "WaitRoot/ClaimBtn",
                ["until"] = "clickable",
                ["timeoutMs"] = 5000,
            }));
            while (!clickTask.IsCompleted) yield return null;
            var clickReply = clickTask.GetAwaiter().GetResult();
            Assert.That((bool)clickReply["ok"], Is.True, clickReply.ToString());
            Assert.That((bool)clickReply["result"]["satisfied"], Is.True, clickReply.ToString());
            Assert.That((int)clickReply["result"]["frames"], Is.GreaterThanOrEqualTo(2));

            var textTask = Task.Run(() => PostJson(port, "/ui/wait", new JObject
            {
                ["id"] = "WaitRoot/ClaimBtn",
                ["textContains"] = "Ready",
                ["timeoutMs"] = 2000,
            }));
            while (!textTask.IsCompleted) yield return null;
            var textReply = textTask.GetAwaiter().GetResult();
            Assert.That((bool)textReply["result"]["satisfied"], Is.True, textReply.ToString());

            var guideTask = Task.Run(() => PostJson(port, "/ui/wait", new JObject
            {
                ["guide"] = "inactive",
                ["timeoutMs"] = 2000,
            }));
            while (!guideTask.IsCompleted) yield return null;
            var guideReply = guideTask.GetAwaiter().GetResult();
            Assert.That((bool)guideReply["result"]["satisfied"], Is.True, guideReply.ToString());

            // Unmet predicate times out within bounded timeoutMs and returns last observation
            var timeoutTask = Task.Run(() => PostJson(port, "/ui/wait", new JObject
            {
                ["id"] = "WaitRoot/ClaimBtn",
                ["until"] = "gone",
                ["timeoutMs"] = 120,
            }));
            while (!timeoutTask.IsCompleted) yield return null;
            var timeoutReply = timeoutTask.GetAwaiter().GetResult();
            Assert.That((bool)timeoutReply["ok"], Is.True, timeoutReply.ToString());
            Assert.That((bool)timeoutReply["result"]["satisfied"], Is.False, timeoutReply.ToString());
            Assert.That((string)timeoutReply["result"]["reason"], Is.EqualTo("timeout"));
            Assert.That((string)timeoutReply["result"]["last"]["id"], Is.EqualTo("WaitRoot/ClaimBtn"));
        }

        [UnityTest]
        public IEnumerator Invoke_DeferExecutesOnEditorUpdateOverHttp()
        {
            PlayerPrefs.DeleteKey(k_DeferTestKey);
            var port = (int)System.Type.GetType("Yoji.EditorDebug.EditorDebugMCP, Yoji.EditorDebug.Editor").GetField("s_Port", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var req = new JObject
            {
                ["type"] = "UnityEngine.PlayerPrefs, UnityEngine.CoreModule",
                ["member"] = "SetString",
                ["kind"] = "call",
                ["args"] = new JArray(k_DeferTestKey, "ran"),
                ["defer"] = true,
            };

            var task = Task.Run(() => PostJson(port, "/invoke", req));
            while (!task.IsCompleted) yield return null;
            var reply = task.GetAwaiter().GetResult();
            Assert.That((bool)reply["ok"], Is.True, reply.ToString());
            Assert.That((bool)reply["deferred"], Is.True, reply.ToString());

            var deadline = UnityEditor.EditorApplication.timeSinceStartup + 5;
            while (PlayerPrefs.GetString(k_DeferTestKey, "") != "ran" && UnityEditor.EditorApplication.timeSinceStartup < deadline)
                yield return null;

            Assert.That(PlayerPrefs.GetString(k_DeferTestKey, ""), Is.EqualTo("ran"));
        }

        private static IEnumerator FlipAfterFrames(GameObject cover, Text label, int frames, string nextText)
        {
            for (int i = 0; i < frames; i++)
                yield return null;
            cover.SetActive(false);
            label.text = nextText;
        }

        private void SetViewport()
        {
            var assembly = typeof(UnityEditor.Editor).Assembly;
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes");
            var singleton = typeof(UnityEditor.ScriptableSingleton<>).MakeGenericType(sizesType);
            var sizes = singleton.GetProperty("instance").GetValue(null);
            var groupType = sizesType.GetProperty("currentGroupType").GetValue(sizes);
            var group = sizesType.GetMethod("GetGroup").Invoke(sizes, new[] { groupType });
            var sizeType = assembly.GetType("UnityEditor.GameViewSize");
            var kind = System.Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType"), "FixedResolution");
            var size = System.Activator.CreateInstance(sizeType, new object[] { kind, 1080, 1920, "HTTP viewport test" });
            m_Group = group;
            m_CustomSize = (int)group.GetType().GetMethod("GetCustomCount").Invoke(group, null);
            group.GetType().GetMethod("AddCustomSize").Invoke(group, new[] { size });
            var count = (int)group.GetType().GetMethod("GetTotalCount").Invoke(group, null);
            var viewType = assembly.GetType("UnityEditor.GameView");
            var view = UnityEditor.EditorWindow.GetWindow(viewType);
            m_View = view;
            var selected = viewType.GetProperty("selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            m_PreviousSize = (int)selected.GetValue(view);
            selected.SetValue(view, count - 1);
            view.Focus();
            view.Repaint();
        }

        private static void WriteReceipt(string name, JObject receipt)
        {
            var folder = System.IO.Path.Combine(System.Environment.CurrentDirectory, "Logs", "UiObserverHttp");
            System.IO.Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, name + ".json"), receipt.ToString());
        }

        private static JObject Read(int port, string path)
        {
            var request = WebRequest.CreateHttp("http://127.0.0.1:" + port + path);
            request.Timeout = 15000;
            using (var response = request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream()))
            {
                var result = JObject.Parse(reader.ReadToEnd());
                WriteReceipt(path.StartsWith("/ui/snapshot") ? "snapshot" : "hit", new JObject { ["request"] = path, ["response"] = result });
                return result;
            }
        }

        private static JObject ReadRaw(int port, string path)
        {
            var request = WebRequest.CreateHttp("http://127.0.0.1:" + port + path);
            request.Timeout = 15000;
            using (var response = request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream()))
                return JObject.Parse(reader.ReadToEnd());
        }

        private static JObject PostJson(int port, string path, JObject body)
        {
            var request = WebRequest.CreateHttp("http://127.0.0.1:" + port + path);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.Timeout = 15000;
            var bytes = System.Text.Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None));
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream())
                stream.Write(bytes, 0, bytes.Length);
            using (var response = request.GetResponse())
            using (var reader = new System.IO.StreamReader(response.GetResponseStream()))
                return JObject.Parse(reader.ReadToEnd());
        }
    }
}

#endif
