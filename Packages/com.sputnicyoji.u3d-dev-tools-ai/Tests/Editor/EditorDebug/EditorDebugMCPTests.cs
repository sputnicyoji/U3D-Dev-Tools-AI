using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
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
    }
}
