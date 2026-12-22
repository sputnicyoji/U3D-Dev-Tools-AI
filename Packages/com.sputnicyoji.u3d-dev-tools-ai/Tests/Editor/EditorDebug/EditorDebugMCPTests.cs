using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.TestTools;
using Yoji.EditorCore;

namespace Yoji.EditorDebug.Tests
{
    public sealed class EditorDebugMCPTests
    {
        [Test]
        public void Eval_IsEnabledByDefault()
        {
            var field = typeof(EditorDebugMCP).GetField("c_AllowEval", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(field);
            Assert.IsTrue((bool)field.GetValue(null));
        }

        [Test]
        public void RequestBodyReader_RejectsContentLengthOverLimit()
        {
            var stream = new MemoryStream(Encoding.UTF8.GetBytes("{}"));

            Assert.Throws<InvalidDataException>(
                () => RequestBodyReader.ReadUtf8(stream, RequestBodyReader.MaxBodyBytes + 1));
        }

        [TestCase("/invoke")]
        [TestCase("/batch")]
        [TestCase("/eval")]
        [TestCase("/recompile")]
        [TestCase("/ui/act")]
        public void Guard_GetOnMutatingRoute_IsRejected(string path)
        {
            Assert.AreEqual(path + " requires POST", RequestGuard.Check("GET", path, null, EditorDebugMCP.MutatingRoutes));
            Assert.IsNull(RequestGuard.Check("POST", path, null, EditorDebugMCP.MutatingRoutes));
        }

        [TestCase("/ping")]
        [TestCase("/describe")]
        [TestCase("/console")]
        [TestCase("/ui/snapshot")]
        [TestCase("/ui/hit")]
        public void Guard_GetOnReadOnlyRoute_IsAllowed(string path)
        {
            Assert.IsNull(RequestGuard.Check("GET", path, null, EditorDebugMCP.MutatingRoutes));
        }

        [Test]
        public void RunDeferred_QueuesAfterResponseAndExecutesOnPumpDeferredWithoutDelayCall()
        {
            InvokeProbe.Reset();
            var delayBefore = EditorApplication.delayCall;
            try
            {
                var req = new JObject
                {
                    ["type"] = typeof(InvokeProbe).FullName,
                    ["member"] = nameof(InvokeProbe.StaticField),
                    ["kind"] = "set",
                    ["args"] = new JArray(99),
                };

                var reply = EditorDebugMCP.RunDeferred(req, out Action afterResponse);

                Assert.IsTrue((bool)reply["ok"]);
                Assert.IsTrue((bool)reply["deferred"]);
                Assert.IsNotNull(afterResponse);
                Assert.AreEqual(7, InvokeProbe.StaticField, "deferred work must not run before HTTP response closes");
                Assert.IsTrue(ReferenceEquals(delayBefore, EditorApplication.delayCall),
                    "deferred work must not rely on EditorApplication.delayCall (throttled when unfocused)");

                afterResponse();
                Assert.AreEqual(7, InvokeProbe.StaticField);

                EditorDebugMCP.PumpDeferred();
                Assert.AreEqual(99, InvokeProbe.StaticField);
            }
            finally
            {
                EditorDebugMCP.PumpDeferred();
                InvokeProbe.Reset();
            }
        }

        [Test]
        public void PumpDeferred_LogsErrorWhenTargetThrows()
        {
            var req = new JObject
            {
                ["type"] = typeof(InvokeProbe).FullName,
                ["member"] = "DoesNotExistMember",
                ["kind"] = "call",
            };

            var reply = EditorDebugMCP.RunDeferred(req, out Action afterResponse);
            Assert.IsTrue((bool)reply["ok"]);
            afterResponse();

            LogAssert.Expect(LogType.Error, new Regex(@"^\[EditorDebugMCP\] deferred invoke failed:"));
            EditorDebugMCP.PumpDeferred();
        }

        [Test]
        public void UiBackgroundScope_RefcountsUnfocusedPlayModeAndRestoresOriginalValue()
        {
            var origPlaying = Ui.UiBackgroundScope.IsPlayingAndUnpaused;
            var origFocused = Ui.UiBackgroundScope.IsEditorFocused;
            var origGet = Ui.UiBackgroundScope.GetRunInBackground;
            var origSet = Ui.UiBackgroundScope.SetRunInBackground;
            var origNudge = Ui.UiBackgroundScope.NudgePlayerLoop;

            bool focused = true;
            bool bg = false;
            int nudgeCount = 0;
            try
            {
                Ui.UiBackgroundScope.IsPlayingAndUnpaused = () => true;
                Ui.UiBackgroundScope.IsEditorFocused = () => focused;
                Ui.UiBackgroundScope.GetRunInBackground = () => bg;
                Ui.UiBackgroundScope.SetRunInBackground = v => bg = v;
                Ui.UiBackgroundScope.NudgePlayerLoop = () => nudgeCount++;

                Assert.IsFalse(Ui.UiBackgroundScope.Acquire(), "focused Editor does not need runInBackground override");
                Assert.IsFalse(bg);
                Assert.AreEqual(0, nudgeCount);

                focused = false;
                Assert.IsTrue(Ui.UiBackgroundScope.Acquire());
                Assert.IsTrue(bg);
                Assert.AreEqual(1, nudgeCount);

                Assert.IsTrue(Ui.UiBackgroundScope.Acquire(), "nested acquire shares override via refcount");
                Assert.IsTrue(bg);
                Assert.AreEqual(2, nudgeCount);

                Ui.UiBackgroundScope.Release();
                Assert.IsTrue(bg, "must stay enabled until outermost scope releases");

                Ui.UiBackgroundScope.Release();
                Assert.IsFalse(bg, "must restore false when refcount drops to 0");

                Assert.IsTrue(Ui.UiBackgroundScope.Acquire());
                Assert.IsTrue(Ui.UiBackgroundScope.Acquire());
                Ui.UiBackgroundScope.ReleaseAll();
                Assert.IsFalse(bg);
            }
            finally
            {
                Ui.UiBackgroundScope.ReleaseAll();
                Ui.UiBackgroundScope.IsPlayingAndUnpaused = origPlaying;
                Ui.UiBackgroundScope.IsEditorFocused = origFocused;
                Ui.UiBackgroundScope.GetRunInBackground = origGet;
                Ui.UiBackgroundScope.SetRunInBackground = origSet;
                Ui.UiBackgroundScope.NudgePlayerLoop = origNudge;
            }
        }

        [Test]
        public void ParseJsonBody_PreservesIso8601StringsAndRejectsTrailingTokens()
        {
            var obj = EditorDebugMCP.ParseJsonBody("{\"ts\":\"2026-12-03T10:00:00Z\"}");
            Assert.AreEqual(JTokenType.String, obj["ts"].Type);
            Assert.AreEqual("2026-12-03T10:00:00Z", obj["ts"].Value<string>());
            Assert.AreEqual("2026-12-03T10:00:00Z", ArgumentCoercer.Coerce(obj["ts"], typeof(object)));

            Assert.Throws<JsonReaderException>(() => EditorDebugMCP.ParseJsonBody("{} trailing"));
            Assert.Throws<JsonReaderException>(() => EditorDebugMCP.ParseJsonBody("[1,2]"));
        }

        [Test]
        public void RecompileHandler_RefreshesAssetDatabaseBeforeScriptCompilation()
        {
            var packagePath = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(EditorDebugMCP).Assembly).resolvedPath;
            var source = File.ReadAllText(Path.Combine(
                packagePath,
                "Editor",
                "EditorDebug",
                "RecompileHandler.cs"));

            var refreshIdx = source.IndexOf("AssetDatabase.Refresh();", StringComparison.Ordinal);
            var compileIdx = source.IndexOf("CompilationPipeline.RequestScriptCompilation();", StringComparison.Ordinal);
            Assert.GreaterOrEqual(refreshIdx, 0, "Expected AssetDatabase.Refresh() in EditorDebug RecompileHandler");
            Assert.Greater(compileIdx, refreshIdx, "AssetDatabase.Refresh() must precede RequestScriptCompilation()");
        }
    }
}
