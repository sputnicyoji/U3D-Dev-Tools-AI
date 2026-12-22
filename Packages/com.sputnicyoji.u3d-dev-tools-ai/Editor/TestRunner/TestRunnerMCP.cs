using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Yoji.EditorCore.Ports;
using Yoji.EditorCore;
using Process = System.Diagnostics.Process;

namespace Yoji.TestRunner
{
    /// TestRunnerMCP HTTP 服务。端口 21890（fallback 21896/21897），只绑 127.0.0.1。
    /// 真 HTTP 状态码 + 每端点独立 JSON 形状（与 editor-debug 恒 200 flat envelope 不同）。
    /// EditMode 直接跑；PlayMode 经临时叠加 EnterPlayModeOptions.DisableDomainReload 跑（TR-1a），run 结束还原用户设置。
    [InitializeOnLoad]
    internal static class TestRunnerMCP
    {
        private const int k_StaleJobMs = 600_000; // 孤儿任务清扫阈值
        private static readonly ServicePortDefinition k_PortDefinition = ServicePortDefinition.Create(
            "test-runner-mcp",
            "TestRunnerMCP",
            0,
            new int[] { 21890, 21896, 21897 });
        internal static readonly HashSet<string> MutatingRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "/recompile", "/run-tests",
        };

        private static HttpListener s_Listener;
        private static Thread s_Thread;
        private static int s_Port;
        private static string s_UnityVersion;
        private static string s_ProjectName;
        private static JobStore s_Jobs;
        private static TestRunService s_Service;
        private static EditorServiceEndpoint s_Endpoint;
        private static double s_NextHeartbeatAt;
        private static double s_NextHeartbeatErrorLogAt;

        internal static ServicePortDefinition PortDefinitionForTests
        {
            get { return k_PortDefinition; }
        }

        static TestRunnerMCP()
        {
            EditorServiceLifecycle.Bind(Start, Stop);
        }

        private static void Start()
        {
            if (s_Endpoint != null)
            {
                s_Endpoint.Heartbeat();
                return;
            }

            try
            {
                s_UnityVersion = Application.unityVersion;
                s_ProjectName = Application.productName;
                var projectPath = Directory.GetParent(Application.dataPath).FullName;
                var resultDir = Path.Combine(projectPath, "Temp", "TestRunnerMCP");

                s_Jobs = new JobStore(resultDir, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                // Reached only when this domain creates the service (the early return above). A run's identity
                // (TestRunService.m_ActiveJobId, JobStore.m_Current) is memory-only, so a run that crossed a reload can
                // never be completed here, even if the Test Framework resumes it: close its record instead of leaving it
                // 'running' forever. Unity empties Temp on launch, so these records only come from reloads in this session.
                s_Jobs.FailOrphanedJobs("orphaned: a domain reload dropped this run's tracking before it reported a result");
                var playModeSettings = PlayModeSettingsScope.ForEditor(
                    Path.Combine(projectPath, "Library", "TestRunnerMCP", "playmode-settings-backup.json"));
                playModeSettings.Restore(); // undo a PlayMode run's override left by a reload or crash mid-run
                s_Service = new TestRunService(s_Jobs, resultDir, playModeSettings);
                s_Service.EnsureRegistered(); // 域重载后重建时重注册 TestRunnerApi 回调

                s_Endpoint = EditorServiceEndpoint.Start(k_PortDefinition, StartHttpListener);

                s_NextHeartbeatAt = EditorApplication.timeSinceStartup + 10.0;
                s_NextHeartbeatErrorLogAt = 0.0;
                EditorApplication.update += Heartbeat;
                Debug.Log("[TestRunnerMCP] 服务已启动，监听 http://127.0.0.1:" + s_Port + "/");
            }
            catch (Exception e)
            {
                Stop();
                Debug.LogError("[TestRunnerMCP] 服务启动失败: " + e.Message);
            }
        }

        private static IDisposable StartHttpListener(ServicePortAssignment assignment)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + assignment.Port + "/");
            listener.Start();
            s_Listener = listener;
            s_Port = assignment.Port;

            s_Thread = new Thread(Loop) { IsBackground = true, Name = "TestRunnerMCP" };
            s_Thread.Start();

            return new CallbackDisposable(StopHttpListenerOnly);
        }

        private static void Stop()
        {
            EditorApplication.update -= Heartbeat;

            if (s_Endpoint != null)
            {
                s_Endpoint.Dispose();
                s_Endpoint = null;
            }

            s_Jobs = null;
            s_Service = null;
            s_Port = 0;
            s_UnityVersion = null;
            s_ProjectName = null;
            s_NextHeartbeatAt = 0.0;
            s_NextHeartbeatErrorLogAt = 0.0;
        }

        private static void StopHttpListenerOnly()
        {
            if (s_Listener != null)
                RecompileHandler.WaitForPendingResponse(2000);

            if (s_Listener != null)
            {
                try { s_Listener.Stop(); s_Listener.Close(); } catch (Exception) { }
                s_Listener = null;
            }

            s_Thread = null;
        }

        private static void Loop()
        {
            var listener = s_Listener;
            while (listener != null && listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch (Exception) { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }

        private static void Handle(HttpListenerContext ctx)
        {
            int status;
            JObject body;
            try
            {
                var path = ctx.Request.Url.AbsolutePath;
                var method = ctx.Request.HttpMethod;
                var rejected = ValidateRequestHeaders(
                    method,
                    path,
                    ctx.Request.Headers["Origin"],
                    ctx.Request.ContentType);
                if (rejected.HasValue)
                {
                    WriteResponse(ctx, rejected.Value.status, rejected.Value.body);
                    return;
                }
                JObject req = null;
                if (method == "POST")
                {
                    var raw = RequestBodyReader.ReadUtf8(ctx.Request.InputStream, ctx.Request.ContentLength64);
                    req = ParseJsonBody(raw);
                }
                (status, body) = Route(path, req, ctx.Request.QueryString, s_Jobs, s_Service);
            }
            catch (JsonException e)
            {
                status = 400;
                body = Err("bad JSON: " + e.Message);
            }
            catch (InvalidDataException e)
            {
                status = 413;
                body = Err(e.Message);
            }
            catch (Exception e)
            {
                status = 500;
                body = Err(e.GetType().Name + ": " + e.Message);
            }
            WriteResponse(ctx, status, body);
        }

        internal static (int status, JObject body)? ValidateRequestHeaders(
            string method,
            string path,
            string origin,
            string contentType)
        {
            var rejection = RequestGuard.Check(method, path, origin, MutatingRoutes);
            if (rejection != null)
                return (rejection == RequestGuard.CrossOriginRejected ? 403 : 400, Err(rejection));
            if (path == "/run-tests")
            {
                if (string.IsNullOrEmpty(contentType) ||
                    !contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
                    return (403, Err("/run-tests requires Content-Type: application/json"));
            }
            return null;
        }

        internal static JObject ParseJsonBody(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new JObject();
            using (var reader = new JsonTextReader(new StringReader(raw)) { DateParseHandling = DateParseHandling.None })
            {
                var token = JToken.Load(reader);
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment)
                        throw new JsonReaderException("Additional text encountered after finished reading JSON content.");
                }
                if (token.Type != JTokenType.Object)
                    throw new JsonReaderException("JSON request body must be an object.");
                return (JObject)token;
            }
        }

        private static (int status, JObject body) Route(
            string path,
            JObject req,
            NameValueCollection query,
            JobStore jobs,
            TestRunService service)
        {
            switch (path)
            {
                case "/ping":
                    if (jobs == null) return (503, Err("service is stopping"));
                    return (200, Ping(jobs));
                case "/recompile":
                    if (jobs == null) return (503, Err("service is stopping"));
                    return RecompileHandler.Run(jobs);
                case "/run-tests":
                    if (service == null) return (503, Err("service is stopping"));
                    return RunTests(req, service);
                case "/test-status":
                    if (jobs == null) return (503, Err("service is stopping"));
                    return TestStatus(query["jobId"], jobs);
                case "/list-tests":
                    if (service == null) return (503, Err("service is stopping"));
                    return ListTests(query["mode"], service);
                default: return (404, Err("unknown endpoint: " + path));
            }
        }

        private static JObject Ping(JobStore jobs)
        {
            jobs.SweepStale(k_StaleJobMs);
            var record = s_Endpoint != null ? s_Endpoint.Record : null;
            var port = record != null ? record.Port : s_Port;
            var unityVersion = s_UnityVersion;
            var projectName = s_ProjectName;
            return new JObject
            {
                ["service"] = k_PortDefinition.DisplayName,
                ["state"] = jobs.State.ToString(),
                ["listening"] = true,
                ["timestamp"] = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz"),
                ["unityVersion"] = unityVersion,
                ["projectName"] = projectName,
                ["serviceId"] = record != null ? record.ServiceId : k_PortDefinition.ServiceId,
                ["instanceId"] = record != null ? record.InstanceId : string.Empty,
                ["processId"] = record != null ? record.ProcessId : Process.GetCurrentProcess().Id,
                ["projectId"] = record != null ? record.ProjectId : string.Empty,
                ["projectRoot"] = record != null ? record.ProjectRoot : string.Empty,
                ["port"] = port,
                ["portSource"] = record != null ? record.PortSource : "unknown",
            };
        }

        private static (int status, JObject body) RunTests(JObject req, TestRunService service)
        {
            FilterSpec spec;
            try { spec = TestFilterBuilder.Parse(req ?? new JObject()); }
            catch (ArgumentException e) { return (400, Err(e.Message)); }

            try
            {
                var jobId = (string)MainThreadDispatcher.Run(() => service.StartRun(spec), out _);
                return (202, new JObject
                {
                    ["success"] = true,
                    ["jobId"] = jobId,
                    ["status"] = "running",
                    ["message"] = "测试已发起，请轮询 /test-status?jobId=" + jobId,
                });
            }
            catch (InvalidOperationException e)
            {
                // 含：run/编译进行中（JobStore）、已在 Play 中、脏场景未存（PlayMode 前置守卫）。
                return (409, Err(e.Message));
            }
            catch (Exception e)
            {
                return (400, Err("failed to start run: " + e.Message));
            }
        }

        private static (int status, JObject body) TestStatus(string jobId, JobStore jobs)
        {
            jobs.SweepStale(k_StaleJobMs);
            var rec = string.IsNullOrEmpty(jobId) ? jobs.ActiveOrLast() : jobs.Find(jobId);
            if (rec == null) return (404, Err("no such job: " + (jobId ?? "<none active or cached>")));
            return (200, JobJson(rec));
        }

        // 发现端点：列出可跑的测试用例全名（EditMode 或 PlayMode；仅枚举，不进 Play）。
        private static (int status, JObject body) ListTests(string mode, TestRunService service)
        {
            var m = string.IsNullOrEmpty(mode) ? "EditMode" : mode;
            if (m != "EditMode" && m != "PlayMode")
                return (400, Err("mode '" + m + "' must be EditMode or PlayMode"));
            try
            {
                var names = service.ListTests(m);
                var arr = new JArray();
                foreach (var n in names) arr.Add(n);
                return (200, new JObject { ["tests"] = arr, ["count"] = names.Count });
            }
            catch (Exception e)
            {
                return (500, Err("list-tests failed: " + e.Message));
            }
        }

        private static JObject JobJson(JobRecord r)
        {
            var o = new JObject
            {
                ["jobId"] = r.JobId,
                ["status"] = r.Status,
                ["message"] = r.Message,
            };
            if (!string.IsNullOrEmpty(r.OverallResult))
                o["overallResult"] = r.OverallResult; // completed 与 error 都带（error -> "Error"）
            if (r.Status == "completed")
            {
                o["resultFilePath"] = r.ResultFilePath;
                o["passed"] = r.Passed;
                o["failed"] = r.Failed;
                o["skipped"] = r.Skipped;
                if (r.Failures != null && r.Failures.Count > 0)
                {
                    var arr = new JArray();
                    foreach (var f in r.Failures)
                        arr.Add(new JObject
                        {
                            ["name"] = f.Name,
                            ["message"] = f.Message,
                            ["stackTrace"] = f.StackTrace,
                        });
                    o["failures"] = arr;
                }
            }
            return o;
        }

        private static JObject Err(string message) => new JObject { ["success"] = false, ["error"] = message };

        private static void Heartbeat()
        {
            if (s_Endpoint == null)
                return;

            var now = EditorApplication.timeSinceStartup;
            if (now < s_NextHeartbeatAt)
                return;

            s_NextHeartbeatAt = now + 10.0;

            // 同一个信号也给活跃任务续命: 这个回调挂在 EditorApplication.update 上, 帧还在泵就说明
            // Editor 没死。这样 k_StaleJobMs 量的是「Editor 失联多久」, 而不是「run 跑了多久」或
            // 「两个测试之间隔了多久」—— 后两者会把长 run 和长单测误判成孤儿并让出坑位。
            var jobs = s_Jobs;
            if (jobs != null) jobs.TouchActive();

            try
            {
                s_Endpoint.Heartbeat(true);
            }
            catch (Exception e)
            {
                if (now >= s_NextHeartbeatErrorLogAt)
                {
                    s_NextHeartbeatErrorLogAt = now + 60.0;
                    Debug.LogError("[TestRunnerMCP] 心跳刷新失败: " + e.Message);
                }
            }
        }

        private static void WriteResponse(HttpListenerContext ctx, int status, JObject body)
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
            try
            {
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.OutputStream.Close();
            }
            catch (Exception) { }
        }
    }
}
