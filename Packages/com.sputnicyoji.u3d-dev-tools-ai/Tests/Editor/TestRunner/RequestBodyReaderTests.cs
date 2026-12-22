using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Yoji.EditorCore;

namespace Yoji.TestRunner.Tests
{
    public sealed class RequestBodyReaderTests
    {
        [Test]
        public void ReadUtf8_RejectsContentLengthOverLimit()
        {
            var stream = new MemoryStream(Encoding.UTF8.GetBytes("{}"));

            Assert.Throws<InvalidDataException>(
                () => RequestBodyReader.ReadUtf8(stream, RequestBodyReader.MaxBodyBytes + 1));
        }

        [Test]
        public void ValidateRequestHeaders_RejectsNonEmptyOriginOnAllEndpoints()
        {
            foreach (var path in new[] { "/ping", "/recompile", "/run-tests" })
            {
                foreach (var origin in new[] { "https://evil.example", "null" })
                {
                    var res = TestRunnerMCP.ValidateRequestHeaders("POST", path, origin, "application/json");
                    Assert.IsTrue(res.HasValue, "Expected rejection for " + path + " origin=" + origin);
                    Assert.AreEqual(403, res.Value.status);
                    Assert.AreEqual("cross-origin request rejected", res.Value.body.Value<string>("error"));
                }
            }
        }

        [Test]
        public void ValidateRequestHeaders_EnforcesJsonContentTypeOnPostRunTests()
        {
            var missing = TestRunnerMCP.ValidateRequestHeaders("POST", "/run-tests", null, null);
            Assert.IsTrue(missing.HasValue);
            Assert.AreEqual(403, missing.Value.status);

            var form = TestRunnerMCP.ValidateRequestHeaders("POST", "/run-tests", null, "application/x-www-form-urlencoded");
            Assert.IsTrue(form.HasValue);
            Assert.AreEqual(403, form.Value.status);

            Assert.IsNull(TestRunnerMCP.ValidateRequestHeaders("POST", "/run-tests", null, "application/json"));
            Assert.IsNull(TestRunnerMCP.ValidateRequestHeaders("POST", "/run-tests", null, "application/json; charset=utf-8"));
        }

        [Test]
        public void ValidateRequestHeaders_AllowsGetsWithoutOriginOrContentType()
        {
            foreach (var path in new[] { "/ping", "/list-tests", "/test-status" })
                Assert.IsNull(TestRunnerMCP.ValidateRequestHeaders("GET", path, null, null));
        }

        [Test]
        public void ValidateRequestHeaders_RejectsGetOnMutatingRoutes()
        {
            foreach (var path in new[] { "/recompile", "/run-tests" })
                Assert.AreEqual(400, TestRunnerMCP.ValidateRequestHeaders("GET", path, null, null).Value.status);
            Assert.IsNull(TestRunnerMCP.ValidateRequestHeaders("POST", "/recompile", null, null));
        }

        [Test]
        public void ParseJsonBody_PreservesIso8601StringsAndRejectsInvalidRootsOrTrailingTokens()
        {
            var obj = TestRunnerMCP.ParseJsonBody("{\"ts\":\"2026-12-03T10:00:00Z\"}");
            Assert.AreEqual(JTokenType.String, obj["ts"].Type);
            Assert.AreEqual("2026-12-03T10:00:00Z", obj["ts"].Value<string>());

            Assert.Throws<JsonReaderException>(() => TestRunnerMCP.ParseJsonBody("{} trailing"));
            Assert.Throws<JsonReaderException>(() => TestRunnerMCP.ParseJsonBody("[1,2]"));
        }
    }
}
