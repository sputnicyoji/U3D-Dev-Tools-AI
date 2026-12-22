using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.LowLevel;
using Yoji.EditorCore;

namespace Yoji.EditorDebug.Ui
{
    /// POST /ui/wait：在 advancing PlayMode 帧上每帧评估一次确定性 UI / 引导谓词，
    /// 满足即刻返回 {satisfied: true, elapsedMs, frames, frame, node|guide}，
    /// 超时返回 {satisfied: false, reason: "timeout", elapsedMs, frames, frame, last}。
    internal static class UiWaiter
    {
        internal const int DefaultTimeoutMs = 5000;
        internal const int MinTimeoutMs = 1;
        internal const int MaxTimeoutMs = 15000;

        internal enum PredicateKind
        {
            Clickable,
            Visible,
            Gone,
            TextContains,
            TextEquals,
            GuideActive,
            GuideInactive,
        }

        internal sealed class WaitSpec
        {
            public PredicateKind Kind;
            public string Id;
            public int? Iid;
            public string TextExpected;
            public int TimeoutMs;
        }

        private sealed class WaitSession
        {
            public WaitSpec Spec;
            public Stopwatch Timer;
            public int Frames;
            public int LastFrameEvaluated = -1;
            public JToken LastObservation = JValue.CreateNull();
            public int LastFrame;
            public bool HoldsBackground;
            public readonly TaskCompletionSource<JObject> Completion = new TaskCompletionSource<JObject>();
        }

        private static readonly List<WaitSession> s_Pending = new List<WaitSession>();

        private static void ReleaseBackground(WaitSession session)
        {
            if (session != null && session.HoldsBackground)
            {
                session.HoldsBackground = false;
                UiBackgroundScope.Release();
            }
        }

        internal static WaitSpec ParseSpec(JObject req)
        {
            if (req == null)
                throw new ArgumentException("ui/wait requires a JSON object body");

            int timeoutMs = IntArg(req, "timeoutMs") ?? DefaultTimeoutMs;
            if (timeoutMs < MinTimeoutMs || timeoutMs > MaxTimeoutMs)
                throw new ArgumentException("ui/wait 'timeoutMs' must be " + MinTimeoutMs + ".." + MaxTimeoutMs);

            string id = StringArg(req, "id");
            int? iid = IntArg(req, "iid");
            string until = StringArg(req, "until");
            string textContains = StringArg(req, "textContains");
            string textEquals = StringArg(req, "textEquals");
            string guide = StringArg(req, "guide");

            int familyCount = (until != null ? 1 : 0)
                + (textContains != null ? 1 : 0)
                + (textEquals != null ? 1 : 0)
                + (guide != null ? 1 : 0);
            if (familyCount != 1)
                throw new ArgumentException("ui/wait requires exactly one predicate: 'until', 'textContains', 'textEquals', or 'guide'");

            if (guide != null)
            {
                if (!string.IsNullOrEmpty(id) || iid.HasValue)
                    throw new ArgumentException("ui/wait 'guide' predicate cannot be combined with 'id' or 'iid'");
                if (guide != "active" && guide != "inactive")
                    throw new ArgumentException("ui/wait 'guide' must be 'active' or 'inactive', got '" + guide + "'");
                return new WaitSpec
                {
                    Kind = guide == "active" ? PredicateKind.GuideActive : PredicateKind.GuideInactive,
                    TimeoutMs = timeoutMs,
                };
            }

            if (string.IsNullOrEmpty(id))
                throw new ArgumentException("ui/wait node predicates require 'id'");

            PredicateKind kind;
            string expected = null;
            if (!string.IsNullOrEmpty(until))
            {
                switch (until)
                {
                    case "clickable": kind = PredicateKind.Clickable; break;
                    case "visible": kind = PredicateKind.Visible; break;
                    case "gone": kind = PredicateKind.Gone; break;
                    default:
                        throw new ArgumentException("ui/wait 'until' must be clickable, visible, or gone, got '" + until + "'");
                }
            }
            else if (textContains != null)
            {
                kind = PredicateKind.TextContains;
                expected = textContains;
            }
            else
            {
                kind = PredicateKind.TextEquals;
                expected = textEquals;
            }

            return new WaitSpec
            {
                Kind = kind,
                Id = id,
                Iid = iid,
                TextExpected = expected,
                TimeoutMs = timeoutMs,
            };
        }

        public static JObject Wait(JObject req, out long elapsedMs)
        {
            var spec = ParseSpec(req);
            var session = new WaitSession { Spec = spec, Timer = Stopwatch.StartNew() };

            MainThreadDispatcher.Run(() =>
            {
                if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                    throw new InvalidOperationException("ui/wait requires an active, unpaused PlayMode session");

                Install();
                session.HoldsBackground = UiBackgroundScope.Acquire();
                s_Pending.Add(session);
                EditorApplication.QueuePlayerLoopUpdate();
                return null;
            }, out _);

            if (!session.Completion.Task.Wait(spec.TimeoutMs + 3000))
            {
                MainThreadDispatcher.Run(() =>
                {
                    s_Pending.Remove(session);
                    ReleaseBackground(session);
                    TryCompleteTimeout(session, Time.frameCount);
                    return null;
                }, out _);
            }

            elapsedMs = session.Timer.ElapsedMilliseconds;
            return session.Completion.Task.GetAwaiter().GetResult();
        }

        private static void Install()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var children = new List<PlayerLoopSystem>(loop.subSystemList);
            children.RemoveAll(system => system.type == typeof(UiWaiter));
            children.Add(new PlayerLoopSystem { type = typeof(UiWaiter), updateDelegate = Pump });
            loop.subSystemList = children.ToArray();
            PlayerLoop.SetPlayerLoop(loop);

            EditorApplication.update -= BackupTimeoutPump;
            EditorApplication.update += BackupTimeoutPump;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= CancelAll;
            AssemblyReloadEvents.beforeAssemblyReload += CancelAll;
        }

        private static void BackupTimeoutPump()
        {
            if (s_Pending.Count == 0)
                return;
            int frame = Time.frameCount;
            for (int i = s_Pending.Count - 1; i >= 0; i--)
            {
                var session = s_Pending[i];
                if (session.Timer.ElapsedMilliseconds >= session.Spec.TimeoutMs)
                {
                    s_Pending.RemoveAt(i);
                    ReleaseBackground(session);
                    TryCompleteTimeout(session, frame);
                }
            }
        }

        private static void Pump()
        {
            if (s_Pending.Count == 0)
                return;

            int frame = Time.frameCount;
            for (int i = s_Pending.Count - 1; i >= 0; i--)
            {
                var session = s_Pending[i];
                if (session.LastFrameEvaluated == frame)
                    continue;

                session.LastFrameEvaluated = frame;
                session.LastFrame = frame;
                session.Frames++;

                bool satisfied;
                JToken observation;
                try
                {
                    satisfied = Evaluate(session.Spec, out observation);
                    session.LastObservation = observation;
                }
                catch (Exception ex)
                {
                    s_Pending.RemoveAt(i);
                    ReleaseBackground(session);
                    session.Completion.TrySetException(ex);
                    continue;
                }

                if (satisfied)
                {
                    s_Pending.RemoveAt(i);
                    ReleaseBackground(session);
                    string key = IsGuideKind(session.Spec.Kind) ? "guide" : "node";
                    session.Completion.TrySetResult(new JObject
                    {
                        ["satisfied"] = true,
                        ["elapsedMs"] = session.Timer.ElapsedMilliseconds,
                        ["frames"] = session.Frames,
                        ["frame"] = frame,
                        [key] = observation ?? JValue.CreateNull(),
                    });
                }
                else if (session.Timer.ElapsedMilliseconds >= session.Spec.TimeoutMs)
                {
                    s_Pending.RemoveAt(i);
                    ReleaseBackground(session);
                    TryCompleteTimeout(session, frame);
                }
            }

            if (s_Pending.Count > 0 && EditorApplication.isPlaying && !EditorApplication.isPaused)
                EditorApplication.QueuePlayerLoopUpdate();
        }

        private static void TryCompleteTimeout(WaitSession session, int frame)
        {
            if (session.Completion.Task.IsCompleted)
                return;
            session.Completion.TrySetResult(new JObject
            {
                ["satisfied"] = false,
                ["reason"] = "timeout",
                ["elapsedMs"] = session.Timer.ElapsedMilliseconds,
                ["frames"] = session.Frames,
                ["frame"] = session.LastFrame > 0 ? session.LastFrame : frame,
                ["last"] = session.LastObservation ?? JValue.CreateNull(),
            });
        }

        private static bool IsGuideKind(PredicateKind kind)
            => kind == PredicateKind.GuideActive || kind == PredicateKind.GuideInactive;

        private static bool Evaluate(WaitSpec spec, out JToken observation)
        {
            Canvas.ForceUpdateCanvases();
            var ctx = new UiContext();
            var layers = UiObserver.CollectLayers();

            if (IsGuideKind(spec.Kind))
            {
                var layerIndex = new Dictionary<Canvas, int>();
                for (int i = 0; i < layers.Count; i++)
                    layerIndex[layers[i]] = i;
                var nodes = UiObserver.CollectNodes(ctx, layers, includeAll: false);
                var nodeSet = new HashSet<Transform>();
                foreach (var n in nodes) nodeSet.Add(n.Transform);
                foreach (var n in nodes) UiObserver.ResolveHit(ctx, n, nodeSet);
                var mask = UiObserver.FindGuideMask(ctx, layers, layerIndex);
                var guideJson = UiGuideProbe.Probe(ctx, mask, nodes, UiGuideProbe.DefaultStep);
                observation = guideJson;
                bool active = (bool)guideJson["active"];
                return spec.Kind == PredicateKind.GuideActive ? active : !active;
            }

            var matches = UiActor.Resolve(ctx, spec.Id);
            if (spec.Iid.HasValue)
                matches.RemoveAll(t => t.gameObject.GetInstanceID() != spec.Iid.Value);

            if (matches.Count == 0)
            {
                observation = JValue.CreateNull();
                return spec.Kind == PredicateKind.Gone;
            }
            if (matches.Count > 1)
                throw new ArgumentException("ui/wait 'id' is ambiguous (" + matches.Count + " objects match); pass 'iid'");

            var target = matches[0];
            var handler = UiObserver.FirstEnabledHandler(target);
            var node = UiObserver.BuildNode(ctx, target, target.GetComponent<UnityEngine.UI.Graphic>(), handler);
            var interactiveNodes = UiObserver.CollectNodes(ctx, layers, includeAll: false);
            var owners = new HashSet<Transform>();
            foreach (var item in interactiveNodes)
                owners.Add(item.Transform);
            UiObserver.ResolveHit(ctx, node, owners);
            observation = UiObserver.NodeJson(ctx, node);

            switch (spec.Kind)
            {
                case PredicateKind.Visible:
                    return node.Visible;
                case PredicateKind.Clickable:
                    return node.Visible && node.Interactable && node.HitTop;
                case PredicateKind.Gone:
                    return !node.Visible;
                case PredicateKind.TextContains:
                    return node.Text != null && node.Text.IndexOf(spec.TextExpected, StringComparison.Ordinal) >= 0;
                case PredicateKind.TextEquals:
                    return string.Equals(node.Text, spec.TextExpected, StringComparison.Ordinal);
                default:
                    return false;
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
                CancelAll();
        }

        private static void CancelAll()
        {
            for (int i = 0; i < s_Pending.Count; i++)
            {
                ReleaseBackground(s_Pending[i]);
                s_Pending[i].Completion.TrySetCanceled();
            }
            s_Pending.Clear();
        }

        private static string StringArg(JObject req, string key)
        {
            var token = req[key];
            if (token == null || token.Type == JTokenType.Null)
                return null;
            if (token.Type == JTokenType.String)
                return (string)token;
            throw new ArgumentException("ui/wait '" + key + "' must be a string, got " + token.ToString(Formatting.None));
        }

        private static int? IntArg(JObject req, string key)
        {
            var token = req[key];
            if (token == null || token.Type == JTokenType.Null)
                return null;
            if (token.Type == JTokenType.Integer && (long)token >= int.MinValue && (long)token <= int.MaxValue)
                return (int)token;
            if (token.Type == JTokenType.String && int.TryParse((string)token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                return parsed;
            throw new ArgumentException("ui/wait '" + key + "' must be an integer, got " + token.ToString(Formatting.None));
        }
    }
}
