using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Yoji.EditorDebug.Ui;

namespace Yoji.EditorDebug.Tests
{
    /// 合成 Canvas：全屏背景图 + 两个按钮 + 一层在 BtnOpen 上开洞的引导遮罩。
    /// 排序或命中逻辑一坏，hitTop / coveredBy / guide 就对不上。
    public sealed class UiObserverTests
    {
        private readonly List<GameObject> m_Created = new List<GameObject>();
        private RectTransform m_Open;
        private RectTransform m_Covered;
        private TestGuideMask m_Mask;

        [SetUp]
        public void SetUp()
        {
            var root = new GameObject("Base", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            m_Created.Add(root);
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

            var background = Child(root.transform, "Background", 0f, 0f, 1f, 1f);
            background.gameObject.AddComponent<Image>();

            m_Open = Child(root.transform, "BtnOpen", 0.1f, 0.1f, 0.4f, 0.3f);
            m_Open.gameObject.AddComponent<Image>();
            m_Open.gameObject.AddComponent<Button>();
            var label = Child(m_Open, "Label", 0f, 0f, 1f, 1f);
            var text = label.gameObject.AddComponent<Text>();
            text.text = "Open";
            text.raycastTarget = false;

            m_Covered = Child(root.transform, "BtnCovered", 0.6f, 0.6f, 0.9f, 0.8f);
            m_Covered.gameObject.AddComponent<Image>();
            m_Covered.gameObject.AddComponent<Button>();

            var guideLayer = Child(root.transform, "GuideLayer", 0f, 0f, 1f, 1f);
            var guideCanvas = guideLayer.gameObject.AddComponent<Canvas>();
            guideLayer.gameObject.AddComponent<GraphicRaycaster>();
            guideCanvas.overrideSorting = true;
            guideCanvas.sortingOrder = 100;
            var maskRect = Child(guideLayer, "GuideMask", 0f, 0f, 1f, 1f);
            m_Mask = maskRect.gameObject.AddComponent<TestGuideMask>();
            m_Mask.Target = m_Open;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in m_Created)
                Object.DestroyImmediate(go);
            m_Created.Clear();
        }

        [Test]
        public void Snapshot_OrdersLayersTopFirst_AndMarksTheMaskAsBlocking()
        {
            var snapshot = UiObserver.Snapshot(new JObject());
            var layers = (JArray)snapshot["layers"];

            Assert.AreEqual("Base/GuideLayer", (string)layers[0]["id"]);
            Assert.IsTrue((bool)layers[0]["topmost"]);
            Assert.IsTrue((bool)layers[0]["blocksBelow"]);
            Assert.AreEqual("Base", (string)layers[1]["id"]);
        }

        [Test]
        public void Snapshot_ButtonInTheHoleIsHitTop_CoveredButtonNamesTheMask()
        {
            var snapshot = UiObserver.Snapshot(new JObject());

            var open = Node(snapshot, "Base/BtnOpen");
            Assert.IsTrue((bool)open["hitTop"], open.ToString());
            Assert.AreEqual("Open", (string)open["text"]);
            Assert.AreEqual("Button", (string)open["type"]);

            var covered = Node(snapshot, "Base/BtnCovered");
            Assert.IsFalse((bool)covered["hitTop"]);
            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)covered["coveredBy"]);
        }

        [UnityTest]
        public IEnumerator Snapshot_InEditMode_UsesTheGameViewSizeNotAnEditorWindow()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("a Game view cannot open under -nographics");
            var gameViewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            var opened = Resources.FindObjectsOfTypeAll(gameViewType).Length == 0;
            if (!opened && (bool)UiViewport.QueryForTests()["customSlotActive"])
                Assert.Ignore("a /ui/viewport override is active and this test would drop it");
            m_Mask.transform.parent.gameObject.SetActive(false);
            var canvas = m_Created[0].GetComponent<Canvas>();
            var before = canvas.pixelRect.size;
            var size = new Vector2(1081, 1923);

            UiViewport.ApplyResolution(1081, 1923);
            for (int i = 0; i < 100 && canvas.pixelRect.size != size; i++)
                yield return null;
            var applied = canvas.pixelRect.size;
            var snapshot = UiObserver.Snapshot(new JObject());

            // Reset before asserting, and let the Game view apply it: canvases keep the last size once it is closed.
            UiViewport.ApplyReset();
            for (int i = 0; i < 100 && canvas.pixelRect.size == size && before != size; i++)
                yield return null;
            if (opened)
                foreach (var view in Resources.FindObjectsOfTypeAll(gameViewType))
                    ((UnityEditor.EditorWindow)view).Close();

            Assert.AreEqual(size, applied, "the Game view never took the size");
            Assert.AreEqual("1081x1923", snapshot["meta"]["screen"]["w"] + "x" + snapshot["meta"]["screen"]["h"]);
            Assert.AreEqual("1081x1923", snapshot["meta"]["safeArea"]["w"] + "x" + snapshot["meta"]["safeArea"]["h"]);
            // BtnCovered spans 0.6..0.8 of the height from the bottom, so its top edge is 20% below the top of the screen.
            var button = Node(snapshot, "Base/BtnCovered");
            Assert.AreEqual(1923 * 0.2f, (int)button["rect"]["y"], 1f, button.ToString());
            Assert.IsTrue((bool)button["hitTop"], button.ToString());
        }

        [Test]
        public void Snapshot_GuideReportsMaskHoleAndTarget()
        {
            var snapshot = UiObserver.Snapshot(new JObject());
            var guide = snapshot["guide"];

            Assert.IsTrue((bool)guide["active"]);
            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)guide["maskId"]);
            Assert.AreEqual("Base/BtnOpen", (string)guide["targetId"]);

            var hole = guide["holeRect"];
            var open = Node(snapshot, "Base/BtnOpen")["rect"];
            int step = (int)guide["step"];
            Assert.LessOrEqual(Mathf.Abs((int)hole["x"] - (int)open["x"]), step);
            Assert.LessOrEqual(Mathf.Abs((int)hole["y"] - (int)open["y"]), step);
            Assert.LessOrEqual(Mathf.Abs((int)hole["w"] - (int)open["w"]), step);
            Assert.LessOrEqual(Mathf.Abs((int)hole["h"] - (int)open["h"]), step);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Snapshot_SameLayerGuideMasks_SelectsTheLastSibling(bool originalLast)
        {
            var secondRect = Child(m_Mask.transform.parent, "SecondMask", 0f, 0f, 1f, 1f);
            secondRect.gameObject.AddComponent<TestGuideMask>().Target = m_Covered;
            if (originalLast)
                m_Mask.transform.SetAsLastSibling();

            var guide = UiObserver.Snapshot(new JObject())["guide"];

            Assert.AreEqual(originalLast ? "Base/GuideLayer/GuideMask" : "Base/GuideLayer/SecondMask", (string)guide["maskId"]);
        }

        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        public void Snapshot_OverrideSortingBoundsParentRaycastGroups(bool overrideSorting, bool ownBlocksRaycasts, bool expectedBlocking)
        {
            m_Created[0].AddComponent<CanvasGroup>().blocksRaycasts = false;
            var guideLayer = m_Mask.transform.parent;
            guideLayer.GetComponent<Canvas>().overrideSorting = overrideSorting;
            guideLayer.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = ownBlocksRaycasts;

            var snapshot = UiObserver.Snapshot(new JObject());

            Assert.AreEqual(expectedBlocking, (bool)snapshot["guide"]["active"]);
            Assert.AreEqual(expectedBlocking, (bool)snapshot["layers"][0]["blocksBelow"]);
            var rect = Node(snapshot, "Base/BtnCovered")["rect"];
            var hit = UiObserver.Hit(new JObject
            {
                ["x"] = (int)rect["x"] + (int)rect["w"] / 2,
                ["y"] = (int)rect["y"] + (int)rect["h"] / 2,
            });
            Assert.AreEqual(expectedBlocking ? "Base/GuideLayer/GuideMask" : null, (string)hit["top"]);
        }

        [Test]
        public void Snapshot_OverrideSortingStillInheritsParentVisibilityAndInteractability()
        {
            var group = m_Created[0].AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;

            var snapshot = UiObserver.Snapshot(new JObject());
            var mask = Node(snapshot, "Base/GuideLayer/GuideMask");

            Assert.IsFalse((bool)mask["visible"]);
            Assert.IsFalse((bool)mask["interactable"]);
        }

        [TestCase(RenderMode.ScreenSpaceOverlay)]
        [TestCase(RenderMode.ScreenSpaceCamera)]
        public void Snapshot_ExcludesNonPrimaryDisplayCanvases(RenderMode mode)
        {
            var secondary = new GameObject("Secondary", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            m_Created.Add(secondary);
            var canvas = secondary.GetComponent<Canvas>();
            canvas.renderMode = mode;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 1000;
            if (mode == RenderMode.ScreenSpaceOverlay)
                canvas.targetDisplay = 1;
            else
            {
                var cameraObject = new GameObject("SecondaryCamera", typeof(Camera));
                cameraObject.transform.SetParent(secondary.transform, false);
                canvas.worldCamera = cameraObject.GetComponent<Camera>();
                canvas.worldCamera.targetDisplay = 1;
            }
            var button = Child(secondary.transform, "Button", 0.1f, 0.1f, 0.4f, 0.3f);
            button.gameObject.AddComponent<Image>();
            button.gameObject.AddComponent<Button>();

            var snapshot = UiObserver.Snapshot(new JObject());
            Assert.AreEqual(1, mode == RenderMode.ScreenSpaceOverlay ? canvas.targetDisplay : canvas.worldCamera.targetDisplay);

            foreach (var layer in (JArray)snapshot["layers"])
                Assert.AreNotEqual("Secondary", (string)layer["id"]);
            foreach (var node in (JArray)snapshot["nodes"])
                Assert.IsFalse(((string)node["id"]).StartsWith("Secondary/"));
            Assert.AreEqual("not_found", (string)UiActor.Act(new JObject { ["id"] = "Secondary/Button" }, live: false)["reason"]);
        }

        [Test]
        public void Snapshot_NestedCanvasUsesItsEffectivePrimaryDisplay()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var layer = Child(m_Created[0].transform, "Secondary", 0f, 0f, 1f, 1f);
            var canvas = layer.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 1000;
            canvas.targetDisplay = 1;
            layer.gameObject.AddComponent<GraphicRaycaster>();
            var mask = Child(layer, "Mask", 0f, 0f, 1f, 1f).gameObject.AddComponent<TestGuideMask>();
            mask.Target = m_Open;
            var snapshot = UiObserver.Snapshot(new JObject());

            Assert.AreEqual(0, canvas.targetDisplay, "nested canvas inherits the root display after layout");
            Assert.IsTrue((bool)snapshot["guide"]["active"]);
            Assert.AreEqual("Base/Secondary/Mask", (string)snapshot["guide"]["maskId"]);
            Assert.IsFalse((bool)Node(snapshot, "Base/BtnCovered")["hitTop"]);
            Assert.AreEqual("covered", (string)UiActor.Act(new JObject { ["id"] = "Base/BtnCovered" }, live: false)["reason"]);
        }

        [Test]
        public void Snapshot_HoleOverNoControl_ReportsHoleWithoutTarget()
        {
            var empty = Child(m_Created[0].transform, "EmptySpot", 0.1f, 0.6f, 0.3f, 0.7f);
            m_Mask.Target = empty;

            var guide = UiObserver.Snapshot(new JObject())["guide"];

            Assert.IsTrue((bool)guide["active"]);
            Assert.AreEqual(JTokenType.Object, guide["holeRect"].Type);
            Assert.IsNull((string)guide["targetId"]);
        }

        [Test]
        public void Snapshot_FullScreenImageAloneIsNotAGuide()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);

            var snapshot = UiObserver.Snapshot(new JObject());

            Assert.IsFalse((bool)snapshot["guide"]["active"]);
            Assert.IsTrue((bool)Node(snapshot, "Base/BtnCovered")["hitTop"], snapshot.ToString());
        }

        [Test]
        public void Snapshot_PagesNodesWithTruncationMarker()
        {
            var snapshot = UiObserver.Snapshot(new JObject { ["max"] = "1" });

            Assert.AreEqual(1, ((JArray)snapshot["nodes"]).Count);
            Assert.AreEqual(3, (int)snapshot["total"]);
            Assert.IsTrue((bool)snapshot["truncated"]);
        }

        [Test]
        public void Hit_OnCoveredButton_TopIsTheMask()
        {
            var snapshot = UiObserver.Snapshot(new JObject());
            var rect = Node(snapshot, "Base/BtnCovered")["rect"];
            float x = (int)rect["x"] + (int)rect["w"] * 0.5f;
            float y = (int)rect["y"] + (int)rect["h"] * 0.5f;

            var hit = UiObserver.Hit(new JObject { ["x"] = x.ToString(System.Globalization.CultureInfo.InvariantCulture), ["y"] = y.ToString(System.Globalization.CultureInfo.InvariantCulture) });

            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)hit["top"]);
            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)hit["clickHandler"]);
        }

        [Test]
        public void MergeQuery_FillsMissingKeysOnly()
        {
            var req = new JObject { ["x"] = "1" };
            EditorDebugMCP.MergeQuery(new NameValueCollection { { "x", "9" }, { "y", "2" } }, req);

            Assert.AreEqual("1", (string)req["x"]);
            Assert.AreEqual("2", (string)req["y"]);
        }

        [Test]
        public void Snapshot_DecorativeCanvasAboveTheMask_IsNotTopmost()
        {
            // A tutorial finger overlay: higher sortingOrder, display only, no GraphicRaycaster
            var finger = Child(m_Created[0].transform, "Finger", 0.1f, 0.1f, 0.2f, 0.2f);
            var fingerCanvas = finger.gameObject.AddComponent<Canvas>();
            fingerCanvas.overrideSorting = true;
            fingerCanvas.sortingOrder = 101;

            var layers = (JArray)UiObserver.Snapshot(new JObject())["layers"];

            Assert.AreEqual("Base/Finger", (string)layers[0]["id"]);
            Assert.IsFalse((bool)layers[0]["receivesInput"]);
            Assert.IsFalse((bool)layers[0]["topmost"]);
            Assert.AreEqual("Base/GuideLayer", (string)layers[1]["id"]);
            Assert.IsTrue((bool)layers[1]["topmost"]);
        }

        [Test]
        public void Snapshot_SameNamedRootCanvasesUnderDifferentParents_GetDistinctIds()
        {
            foreach (var rig in new[] { "RigA", "RigB" })
            {
                var parent = new GameObject(rig);
                m_Created.Add(parent);
                var area = new GameObject("ClickArea", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                area.transform.SetParent(parent.transform, false);
                area.AddComponent<Image>();
                area.AddComponent<Button>();
            }

            var snapshot = UiObserver.Snapshot(new JObject());

            Node(snapshot, "RigA/ClickArea");
            Node(snapshot, "RigB/ClickArea");
        }

        [Test]
        public void GraphicsWithoutCanvasRenderer_AreSkipped()
        {
            // A base-building scene: world-space TextMeshPro outside the canvas; a Graphic inside it may lack a CanvasRenderer
            var world = new GameObject("WorldLabel", typeof(RectTransform), typeof(TestBareGraphic));
            m_Created.Add(world);
            var inCanvas = Child(m_Created[0].transform, "BareInCanvas", 0.6f, 0.6f, 0.9f, 0.8f);
            inCanvas.gameObject.AddComponent<TestBareGraphic>();
            Assert.IsNull(world.GetComponent<CanvasRenderer>());

            var snapshot = UiObserver.Snapshot(new JObject());
            var rect = Node(snapshot, "Base/BtnCovered")["rect"];
            float x = (int)rect["x"] + (int)rect["w"] * 0.5f;
            float y = (int)rect["y"] + (int)rect["h"] * 0.5f;
            var hit = UiObserver.Hit(new JObject { ["x"] = x.ToString(System.Globalization.CultureInfo.InvariantCulture), ["y"] = y.ToString(System.Globalization.CultureInfo.InvariantCulture) });

            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)hit["top"]);
        }

        // ---- /ui/act（live=false：EditMode 下没有 Play 与 EventSystem）----

        [Test]
        public void Act_ClickInTheHole_InvokesOnClick()
        {
            int clicks = 0;
            m_Open.GetComponent<Button>().onClick.AddListener(() => clicks++);

            var result = UiActor.Act(new JObject { ["id"] = "Base/BtnOpen" }, live: false);

            Assert.IsTrue((bool)result["acted"], result.ToString());
            Assert.AreEqual(1, clicks);
            Assert.AreEqual("Base/BtnOpen", (string)result["clickHandler"]);
        }

        [Test]
        public void Act_CoveredButton_RefusesAndNamesTheMask()
        {
            int clicks = 0;
            m_Covered.GetComponent<Button>().onClick.AddListener(() => clicks++);

            var result = UiActor.Act(new JObject { ["id"] = "Base/BtnCovered" }, live: false);

            Assert.IsFalse((bool)result["acted"]);
            Assert.AreEqual("covered", (string)result["reason"]);
            Assert.AreEqual("Base/GuideLayer/GuideMask", (string)result["coveredBy"]);
            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void Act_RefusesUnknownIdsAndNonInteractableControls()
        {
            Assert.AreEqual("not_found", (string)UiActor.Act(new JObject { ["id"] = "Base/Nope" }, live: false)["reason"]);

            int clicks = 0;
            var button = m_Open.GetComponent<Button>();
            button.onClick.AddListener(() => clicks++);
            button.interactable = false;
            Assert.AreEqual("not_interactable", (string)UiActor.Act(new JObject { ["id"] = "Base/BtnOpen" }, live: false)["reason"]);
            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void Act_LiveRequestOutsidePlayMode_IsRefused()
        {
            var result = UiActor.Act(new JObject { ["id"] = "Base/BtnOpen" }, live: true);

            Assert.IsFalse((bool)result["acted"]);
            Assert.AreEqual("not_playing", (string)result["reason"]);
        }

        [Test]
        public void Act_Drag_DeliversTheModuleSequenceAndEndsAtTo()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var area = Child(m_Created[0].transform, "DragArea", 0.1f, 0.6f, 0.3f, 0.7f);
            area.gameObject.AddComponent<Image>();
            var receiver = area.gameObject.AddComponent<TestDragReceiver>();
            var rect = Node(UiObserver.Snapshot(new JObject()), "Base/DragArea")["rect"];
            int toX = (int)rect["x"] + (int)rect["w"] / 2 + 100;
            int toY = (int)rect["y"] + (int)rect["h"] / 2 + 50;

            var result = UiActor.Act(new JObject
            {
                ["id"] = "Base/DragArea",
                ["action"] = "drag",
                ["to"] = new JObject { ["x"] = toX, ["y"] = toY },
                ["steps"] = 4,
            }, live: false);

            Assert.IsTrue((bool)result["acted"], result.ToString());
            Assert.AreEqual(1, receiver.Init);
            Assert.AreEqual(1, receiver.Begin);
            Assert.AreEqual(4, receiver.Drags);
            Assert.AreEqual(1, receiver.End);
            Assert.AreEqual(0, receiver.Clicks, "a drag must not also click");
            Assert.AreEqual(new Vector2(toX, UiContext.ScreenSize.y - toY), receiver.Last);
        }

        [Test]
        public void Act_ChildOfADisabledButton_IsRefusedOnTheReceiver()
        {
            // 命中落在子 Label 上、冒泡到禁用的 Button：真机点了也不触发 onClick
            var label = m_Open.Find("Label").GetComponent<Text>();
            label.raycastTarget = true;
            m_Open.GetComponent<Button>().interactable = false;

            var result = UiActor.Act(new JObject { ["id"] = "Base/BtnOpen/Label" }, live: false);

            Assert.AreEqual("not_interactable", (string)result["reason"], result.ToString());
            Assert.AreEqual("Base/BtnOpen", (string)result["receiver"]);
        }

        [Test]
        public void Act_Click_SendsEnterAndExitUpTheParentChain()
        {
            var recorder = m_Created[0].AddComponent<TestPointerRecorder>();

            Assert.IsTrue((bool)UiActor.Act(new JObject { ["id"] = "Base/BtnOpen" }, live: false)["acted"]);

            Assert.AreEqual(1, recorder.Enters, "the root sees the pointer arrive");
            Assert.AreEqual(1, recorder.Exits, "and leave when the finger lifts");
        }

        [TestCase(1)]
        [TestCase(8)]
        public void Act_Drag_DropsOnATargetRevealedByBeginDrag(int steps)
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var source = Child(m_Created[0].transform, "Source", 0.1f, 0.1f, 0.3f, 0.2f);
            source.gameObject.AddComponent<Image>();
            var receiver = source.gameObject.AddComponent<TestDragReceiver>();
            // 后建的兄弟画在上层，盖住背景；开始拖拽前未激活
            var zone = Child(m_Created[0].transform, "DropZone", 0.6f, 0.1f, 0.9f, 0.3f);
            zone.gameObject.AddComponent<Image>();
            var drop = zone.gameObject.AddComponent<TestPointerRecorder>();
            receiver.RevealOnBegin = zone.gameObject;
            var zoneRect = Node(UiObserver.Snapshot(new JObject { ["include"] = "all" }), "Base/DropZone")["rect"];
            zone.gameObject.SetActive(false);

            var result = UiActor.Act(new JObject
            {
                ["id"] = "Base/Source",
                ["action"] = "drag",
                ["to"] = new JObject { ["x"] = (int)zoneRect["x"] + (int)zoneRect["w"] / 2, ["y"] = (int)zoneRect["y"] + (int)zoneRect["h"] / 2 },
                ["steps"] = steps,
            }, live: false);

            Assert.IsTrue((bool)result["acted"], result.ToString());
            Assert.AreEqual("Base/DropZone", (string)result["release"]);
            Assert.AreEqual(1, drop.Drops);
            Assert.AreEqual(1, drop.Enters, "the drop zone is hovered during the drag");
            Assert.AreEqual(1, receiver.End);
        }

        [Test]
        public void Act_ClickHandlerEnabledByPointerDown_ReceivesClick()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var area = Child(m_Created[0].transform, "DynamicHandler", 0.1f, 0.1f, 0.3f, 0.2f);
            area.gameObject.AddComponent<Image>();
            var down = area.gameObject.AddComponent<TestPointerRecorder>();
            var receiver = area.gameObject.AddComponent<TestDragReceiver>();
            receiver.enabled = false;
            down.EnableOnDown = receiver;

            var result = UiActor.Act(new JObject { ["id"] = "Base/DynamicHandler" }, live: false);

            Assert.IsTrue((bool)result["acted"], result.ToString());
            Assert.AreEqual(1, receiver.Clicks);
            Assert.AreEqual(1, receiver.Init);
        }

        [Test]
        public void Act_DragHandlerDisabledByPointerDown_DoesNotDragOrThrow()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var area = Child(m_Created[0].transform, "DynamicHandler", 0.1f, 0.1f, 0.3f, 0.2f);
            area.gameObject.AddComponent<Image>();
            var down = area.gameObject.AddComponent<TestPointerRecorder>();
            var receiver = area.gameObject.AddComponent<TestDragReceiver>();
            down.DisableOnDown = receiver;

            var result = UiActor.Act(new JObject
            {
                ["id"] = "Base/DynamicHandler", ["action"] = "drag",
                ["to"] = new JObject { ["x"] = UiContext.ScreenSize.x * 0.8f, ["y"] = UiContext.ScreenSize.y * 0.2f },
            }, live: false);

            Assert.IsTrue((bool)result["acted"], result.ToString());
            Assert.IsFalse((bool)result["dragged"]);
            Assert.IsNull((string)result["dragHandler"]);
            Assert.AreEqual(0, receiver.Init);
            Assert.AreEqual(0, receiver.Begin);
            Assert.AreEqual(0, receiver.Drags);
            Assert.AreEqual(0, receiver.End);
            Assert.AreEqual(0, receiver.Clicks);
        }

        [Test]
        public void Act_Iid_FiltersTheIdMatches()
        {
            // 同 id 跨场景重名时靠 iid 消歧；EditMode 下未保存的 untitled 场景不能叠加新场景，这里只验证过滤本身
            int clicks = 0;
            m_Open.GetComponent<Button>().onClick.AddListener(() => clicks++);

            var stale = UiActor.Act(new JObject { ["id"] = "Base/BtnOpen", ["iid"] = m_Covered.gameObject.GetInstanceID() }, live: false);
            Assert.AreEqual("not_found", (string)stale["reason"]);

            var picked = UiActor.Act(new JObject { ["id"] = "Base/BtnOpen", ["iid"] = m_Open.gameObject.GetInstanceID() }, live: false);
            Assert.IsTrue((bool)picked["acted"], picked.ToString());
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void Act_MalformedParameters_NameTheKey()
        {
            var e = Assert.Throws<System.ArgumentException>(() => UiActor.Act(new JObject { ["id"] = "Base/BtnOpen", ["steps"] = "abc" }, live: false));
            StringAssert.Contains("'steps'", e.Message);
            e = Assert.Throws<System.ArgumentException>(() => UiActor.Act(new JObject { ["id"] = "Base/BtnOpen", ["at"] = new JObject { ["x"] = null, ["y"] = 1 } }, live: false));
            StringAssert.Contains("'at.x'", e.Message);
            Assert.IsTrue((bool)UiActor.Act(new JObject { ["id"] = "Base/BtnOpen", ["steps"] = null }, live: false)["acted"], "JSON null means absent");
        }

        [Test]
        public void GuardUiWrite_ActNeedsJsonPost_OtherPathsUntouched()
        {
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/act", "GET", null));
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/act", "POST", "application/x-www-form-urlencoded"));
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/act", "POST", "text/plain"));
            EditorDebugMCP.GuardUiWrite("/ui/act", "POST", "application/json; charset=utf-8");
            EditorDebugMCP.GuardUiWrite("/ui/snapshot", "GET", null);

            EditorDebugMCP.GuardUiWrite("/ui/viewport", "GET", null);
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/viewport", "PUT", "application/json"));
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/viewport", "POST", "text/plain"));
            EditorDebugMCP.GuardUiWrite("/ui/viewport", "POST", "application/json; charset=utf-8");

            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/wait", "GET", null));
            Assert.Throws<System.UnauthorizedAccessException>(() => EditorDebugMCP.GuardUiWrite("/ui/wait", "POST", "text/plain"));
            EditorDebugMCP.GuardUiWrite("/ui/wait", "POST", "application/json");
        }

        [Test]
        public void Viewport_RejectsInvalidArguments()
        {
            Assert.Throws<System.ArgumentException>(() => UiViewport.Execute(new JObject { ["w"] = 10 }, allowMutate: true, out _));
            Assert.Throws<System.ArgumentException>(() => UiViewport.Execute(new JObject { ["w"] = 1080 }, allowMutate: true, out _));
            Assert.Throws<System.ArgumentException>(() => UiViewport.Execute(new JObject { ["reset"] = true, ["w"] = 1080, ["h"] = 1920 }, allowMutate: true, out _));
        }

        [Test]
        public void Wait_ValidatesPredicateArgumentsAndRefusesEditMode()
        {
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject()));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["id"] = "A" }));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["guide"] = "active", ["id"] = "A" }));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["id"] = "A", ["until"] = "clickable", ["textContains"] = "x" }));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["id"] = "A", ["until"] = "", ["textEquals"] = "x" }));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["id"] = "A", ["until"] = "clickable", ["timeoutMs"] = 99999 }));
            Assert.Throws<System.ArgumentException>(() => UiWaiter.ParseSpec(new JObject { ["id"] = "A", ["until"] = "settled" }));

            var spec = UiWaiter.ParseSpec(new JObject { ["id"] = "Base/BtnOpen", ["until"] = "clickable", ["timeoutMs"] = 250 });
            Assert.AreEqual(UiWaiter.PredicateKind.Clickable, spec.Kind);
            Assert.AreEqual(250, spec.TimeoutMs);

            Assert.Throws<System.InvalidOperationException>(() =>
                UiWaiter.Wait(new JObject { ["id"] = "Base/BtnOpen", ["until"] = "clickable" }, out _));
        }

        [Test]
        public void Snapshot_InvalidPagingArgument_Throws()
        {
            Assert.Throws<System.ArgumentException>(() => UiObserver.Snapshot(new JObject { ["max"] = "10O" }));
            Assert.Throws<System.ArgumentException>(() => UiObserver.Hit(new JObject { ["x"] = "NaN", ["y"] = "1" }));
            Assert.Throws<System.ArgumentException>(() => UiObserver.Snapshot(new JObject { ["detail"] = "full" }));
        }

        [Test]
        public void Snapshot_EmitsSafeAreaAndScalerMetadata_WhileKeepingPlainNodesCompact()
        {
            var scaler = m_Created[0].AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;

            var snapshot = UiObserver.Snapshot(new JObject());
            var safeArea = snapshot["meta"]["safeArea"];
            Assert.IsNotNull(safeArea);
            Assert.Greater((int)safeArea["w"], 0);
            Assert.Greater((int)safeArea["h"], 0);

            var baseLayer = snapshot["layers"][1];
            Assert.AreEqual("Base", (string)baseLayer["id"]);
            var scalerJson = baseLayer["scaler"];
            Assert.AreEqual("ScaleWithScreenSize", (string)scalerJson["uiScaleMode"]);
            Assert.AreEqual(1080, (int)scalerJson["refW"]);
            Assert.AreEqual(1920, (int)scalerJson["refH"]);
            Assert.AreEqual(0.5d, (double)scalerJson["match"], 0.001);

            var guideLayer = snapshot["layers"][0];
            Assert.IsNull(guideLayer["scaler"]);

            var open = (JObject)Node(snapshot, "Base/BtnOpen");
            Assert.IsNull(open["clipped"]);
            Assert.IsNull(open["visibleRect"]);
            Assert.IsNull(open["textOverflow"]);
            Assert.IsNull(open["value"]);
            Assert.IsNull(open["sprite"]);
            Assert.IsNull(open["fontSize"]);
        }

        [Test]
        public void Snapshot_MaskClipping_EmitsClippedAndVisibleRectSparsely()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);
            var maskRect = Child(m_Created[0].transform, "Viewport", 0.2f, 0.2f, 0.6f, 0.6f);
            maskRect.gameObject.AddComponent<RectMask2D>();

            var partial = Child(maskRect, "PartialBtn", 0.5f, 0.25f, 1.5f, 0.75f);
            partial.gameObject.AddComponent<Image>();
            partial.gameObject.AddComponent<Button>();

            var hidden = Child(maskRect, "HiddenBtn", 1.2f, 0.25f, 1.8f, 0.75f);
            hidden.gameObject.AddComponent<Image>();
            hidden.gameObject.AddComponent<Button>();

            var snapshot = UiObserver.Snapshot(new JObject());
            var partialNode = (JObject)Node(snapshot, "Base/Viewport/PartialBtn");
            Assert.IsTrue((bool)partialNode["clipped"]);
            var vis = partialNode["visibleRect"];
            var full = partialNode["rect"];
            Assert.Less((int)vis["w"], (int)full["w"]);
            Assert.Greater((int)vis["w"], 0);

            var hiddenNode = (JObject)Node(snapshot, "Base/Viewport/HiddenBtn");
            Assert.IsTrue((bool)hiddenNode["clipped"]);
            Assert.AreEqual(0, (int)hiddenNode["visibleRect"]["w"]);
        }

        [Test]
        public void Snapshot_ControlValuesTextOverflowAndVisualDetail()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);

            var toggleRect = Child(m_Created[0].transform, "Toggle", 0.1f, 0.5f, 0.2f, 0.55f);
            toggleRect.gameObject.AddComponent<Image>();
            var toggle = toggleRect.gameObject.AddComponent<Toggle>();
            toggle.isOn = true;

            var sliderRect = Child(m_Created[0].transform, "Slider", 0.1f, 0.6f, 0.3f, 0.65f);
            var slider = sliderRect.gameObject.AddComponent<Slider>();
            slider.value = 0.75f;

            var scrollbarRect = Child(m_Created[0].transform, "Scrollbar", 0.5f, 0.5f, 0.8f, 0.55f);
            var scrollbar = scrollbarRect.gameObject.AddComponent<Scrollbar>();
            scrollbar.value = 0.6f;

            var scrollRect = Child(m_Created[0].transform, "Scroll", 0.1f, 0.7f, 0.4f, 0.9f);
            scrollRect.anchorMin = scrollRect.anchorMax = new Vector2(0.1f, 0.7f);
            scrollRect.sizeDelta = new Vector2(100f, 100f);
            var srContent = Child(scrollRect, "Content", 0f, 0f, 0f, 0f);
            srContent.sizeDelta = new Vector2(200f, 200f);
            var sr = scrollRect.gameObject.AddComponent<ScrollRect>();
            sr.viewport = scrollRect;
            sr.content = srContent;
            Canvas.ForceUpdateCanvases();
            sr.normalizedPosition = new Vector2(0.25f, 0.8f);

            var inputRect = Child(m_Created[0].transform, "Input", 0.5f, 0.7f, 0.8f, 0.8f);
            var inputTextGo = Child(inputRect, "Text", 0f, 0f, 1f, 1f);
            var inputText = inputTextGo.gameObject.AddComponent<Text>();
            var input = inputRect.gameObject.AddComponent<InputField>();
            input.textComponent = inputText;
            input.text = "hello";

            var tex = new Texture2D(8, 8);
            var sprite = Sprite.Create(tex, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f));
            sprite.name = "btn_open_sprite";
            m_Open.GetComponent<Image>().sprite = sprite;

            var labelText = m_Open.Find("Label").GetComponent<Text>();
            var font = Font.CreateDynamicFontFromOSFont("Arial", 24);
            labelText.font = font;
            labelText.fontSize = 24;
            labelText.horizontalOverflow = HorizontalWrapMode.Wrap;
            labelText.text = string.Join(" ", new string[] {
                "Overflow", "word", "overflow", "word", "overflow", "word", "overflow", "word",
                "overflow", "word", "overflow", "word", "overflow", "word", "overflow", "word",
            });
            m_Open.anchorMin = new Vector2(0.1f, 0.1f);
            m_Open.anchorMax = new Vector2(0.1f, 0.1f);
            m_Open.sizeDelta = new Vector2(80f, 20f);

            try
            {
                var compact = UiObserver.Snapshot(new JObject());
                Assert.AreEqual(true, (bool)Node(compact, "Base/Toggle")["value"]);
                Assert.AreEqual(0.75d, (double)Node(compact, "Base/Slider")["value"], 0.001);
                Assert.AreEqual(0.6d, (double)Node(compact, "Base/Scrollbar")["value"], 0.001);
                Assert.AreEqual(0.25d, (double)Node(compact, "Base/Scroll")["value"]["x"], 0.001);
                Assert.AreEqual("hello", (string)Node(compact, "Base/Input")["value"]);

                var openCompact = (JObject)Node(compact, "Base/BtnOpen");
                Assert.IsTrue((bool)openCompact["textOverflow"]);
                Assert.IsNull(openCompact["sprite"]);
                Assert.IsNull(openCompact["fontSize"]);

                var visual = UiObserver.Snapshot(new JObject { ["detail"] = "visual" });
                var openVisual = (JObject)Node(visual, "Base/BtnOpen");
                Assert.AreEqual("btn_open_sprite", (string)openVisual["sprite"]);
                Assert.AreEqual(24f, (float)openVisual["fontSize"], 0.01f);
            }
            finally
            {
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(font);
            }
        }

        [Test]
        public void Act_DragToId_DeliversDropHandlerAndRefusesInvalidDestinationsPrePress()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);

            var source = Child(m_Created[0].transform, "DragItem", 0.1f, 0.4f, 0.25f, 0.55f);
            source.gameObject.AddComponent<Image>();
            var receiver = source.gameObject.AddComponent<TestDragReceiver>();

            var dropZone = Child(m_Created[0].transform, "DropZone", 0.6f, 0.4f, 0.85f, 0.65f);
            dropZone.gameObject.AddComponent<Image>();
            var dropRecorder = dropZone.gameObject.AddComponent<TestPointerRecorder>();

            var coveredZone = Child(m_Created[0].transform, "CoveredZone", 0.6f, 0.7f, 0.85f, 0.9f);
            coveredZone.gameObject.AddComponent<Image>();
            var blocker = Child(m_Created[0].transform, "PopupBlocker", 0.55f, 0.68f, 0.9f, 0.92f);
            blocker.gameObject.AddComponent<Image>();

            var maskRoot = Child(m_Created[0].transform, "OrderScroll", 0.1f, 0.7f, 0.4f, 0.9f);
            maskRoot.gameObject.AddComponent<Image>();
            maskRoot.gameObject.AddComponent<RectMask2D>();
            maskRoot.gameObject.AddComponent<TestPointerRecorder>();
            var visibleCard = Child(maskRoot, "VisibleCard", 0.1f, 0.1f, 0.9f, 0.9f);
            var clippedOutCard = Child(maskRoot, "ClippedOutCard", 1.5f, 0.1f, 2.0f, 0.9f);

            // Argument validation
            Assert.Throws<System.ArgumentException>(() => UiActor.Act(new JObject
            {
                ["id"] = "Base/DragItem",
                ["action"] = "drag",
                ["to"] = new JObject { ["x"] = 100, ["y"] = 100 },
                ["toId"] = "Base/DropZone",
            }, live: false));
            Assert.Throws<System.ArgumentException>(() => UiActor.Act(new JObject
            {
                ["id"] = "Base/DragItem",
                ["toIid"] = 1,
            }, live: false));

            // Pre-press refusals leave source drag counts at zero
            var missing = UiActor.Act(new JObject { ["id"] = "Base/DragItem", ["action"] = "drag", ["toId"] = "Base/Nope" }, live: false);
            Assert.IsFalse((bool)missing["acted"]);
            Assert.AreEqual("to_not_found", (string)missing["reason"]);

            var rawOffscreen = UiActor.Act(new JObject
            {
                ["id"] = "Base/DragItem",
                ["action"] = "drag",
                ["to"] = new JObject { ["x"] = 99999, ["y"] = 50 },
            }, live: false);
            Assert.AreEqual("to_offscreen", (string)rawOffscreen["reason"]);

            var clippedRefused = UiActor.Act(new JObject { ["id"] = "Base/DragItem", ["action"] = "drag", ["toId"] = "Base/OrderScroll/ClippedOutCard" }, live: false);
            Assert.AreEqual("to_offscreen", (string)clippedRefused["reason"]);

            var coveredRefused = UiActor.Act(new JObject { ["id"] = "Base/DragItem", ["action"] = "drag", ["toId"] = "Base/CoveredZone" }, live: false);
            Assert.AreEqual("to_covered", (string)coveredRefused["reason"]);
            Assert.AreEqual("Base/PopupBlocker", (string)coveredRefused["toCoveredBy"]);
            Assert.AreEqual(0, receiver.Init, "invalid destination must refuse before pressing source");
            Assert.AreEqual(0, receiver.Begin);

            // Successful --to-id drop with dropHandler readback
            var dropped = UiActor.Act(new JObject { ["id"] = "Base/DragItem", ["action"] = "drag", ["toId"] = "Base/DropZone" }, live: false);
            Assert.IsTrue((bool)dropped["acted"], dropped.ToString());
            Assert.AreEqual("Base/DropZone", (string)dropped["toId"]);
            Assert.AreEqual("Base/DropZone", (string)dropped["dropHandler"]);
            Assert.AreEqual(1, dropRecorder.Drops);

            // Successful --to-id into non-graphic container inside unclipped ancestor raycast container
            var containerDrop = UiActor.Act(new JObject
            {
                ["id"] = "Base/DragItem",
                ["action"] = "drag",
                ["toId"] = "Base/OrderScroll/VisibleCard",
                ["toIid"] = visibleCard.gameObject.GetInstanceID(),
            }, live: false);
            Assert.IsTrue((bool)containerDrop["acted"], containerDrop.ToString());
            Assert.AreEqual("Base/OrderScroll", (string)containerDrop["dropHandler"]);
        }

        [Test]
        public void Snapshot_GuideProbe_DetectsStandaloneFilterAndIgnoresUnoverriddenImageSubclass()
        {
            m_Mask.transform.parent.gameObject.SetActive(false);

            var dimmedLayer = Child(m_Created[0].transform, "DimmedPopup", 0f, 0f, 1f, 1f);
            var dimmedCanvas = dimmedLayer.gameObject.AddComponent<Canvas>();
            dimmedCanvas.overrideSorting = true;
            dimmedCanvas.sortingOrder = 50;
            dimmedLayer.gameObject.AddComponent<GraphicRaycaster>();
            var customImgGo = Child(dimmedLayer, "Bg", 0f, 0f, 1f, 1f);
            customImgGo.gameObject.AddComponent<UnoverriddenCustomImage>();

            var withoutFilter = UiObserver.Snapshot(new JObject());
            Assert.IsFalse((bool)withoutFilter["guide"]["active"], "custom Image subclass without IsRaycastLocationValid override must not be a guide");
            dimmedLayer.gameObject.SetActive(false);

            var filterLayer = Child(m_Created[0].transform, "StandaloneGuide", 0f, 0f, 1f, 1f);
            var filterCanvas = filterLayer.gameObject.AddComponent<Canvas>();
            filterCanvas.overrideSorting = true;
            filterCanvas.sortingOrder = 120;
            filterLayer.gameObject.AddComponent<GraphicRaycaster>();
            var imageGo = Child(filterLayer, "MaskImage", 0f, 0f, 1f, 1f);
            imageGo.gameObject.AddComponent<Image>();
            imageGo.gameObject.AddComponent<StandaloneHoleFilter>().Target = m_Open;

            var withFilter = UiObserver.Snapshot(new JObject());
            var guide = withFilter["guide"];
            Assert.IsTrue((bool)guide["active"], withFilter.ToString());
            Assert.AreEqual("Base/StandaloneGuide/MaskImage", (string)guide["maskId"]);
            Assert.AreEqual("Base/BtnOpen", (string)guide["targetId"]);
        }

        private sealed class UnoverriddenCustomImage : Image
        {
        }

        private sealed class StandaloneHoleFilter : MonoBehaviour, ICanvasRaycastFilter
        {
            private readonly Vector3[] m_Corners = new Vector3[4];
            public RectTransform Target;

            public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
            {
                if (Target == null)
                    return true;
                Target.GetWorldCorners(m_Corners);
                var hole = Rect.MinMaxRect(m_Corners[0].x, m_Corners[0].y, m_Corners[2].x, m_Corners[2].y);
                return !hole.Contains(screenPoint);
            }
        }

        private static JToken Node(JObject snapshot, string id)
        {
            foreach (var node in (JArray)snapshot["nodes"])
            {
                if ((string)node["id"] == id)
                    return node;
            }
            Assert.Fail("node not found: " + id + "\n" + snapshot["nodes"]);
            return null;
        }

        private static RectTransform Child(Transform parent, string name, float minX, float minY, float maxX, float maxY)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }
    }
}
