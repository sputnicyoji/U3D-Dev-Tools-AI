using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.LowLevel;
using Yoji.EditorCore;

namespace Yoji.EditorDebug.Ui
{
    // Screen and GraphicRaycaster must see the same GameView context as the player.
    internal static class UiFrameDispatcher
    {
        private sealed class Request
        {
            public Func<object> Work;
            public int RemainingFrames;
            public int LastFrameSeen;
            public bool HoldsBackground;
            public readonly TaskCompletionSource<object> Completion = new TaskCompletionSource<object>();
        }

        private static readonly List<Request> s_Pending = new List<Request>();

        private static void ReleaseBackground(Request request)
        {
            if (request != null && request.HoldsBackground)
            {
                request.HoldsBackground = false;
                UiBackgroundScope.Release();
            }
        }

        public static object Run(Func<object> work, out long elapsedMs)
            => Run(work, out elapsedMs, 1);

        public static object Run(Func<object> work, out long elapsedMs, int minFrames)
        {
            var timer = Stopwatch.StartNew();
            var request = new Request { Work = work, RemainingFrames = Math.Max(1, minFrames) };
            MainThreadDispatcher.Run(() =>
            {
                if (!EditorApplication.isPlaying)
                    Complete(request);
                else if (EditorApplication.isPaused)
                    request.Completion.TrySetException(new InvalidOperationException("UI observation requires an advancing PlayMode frame; resume the Editor"));
                else
                {
                    Install();
                    request.LastFrameSeen = Time.frameCount;
                    request.HoldsBackground = UiBackgroundScope.Acquire();
                    s_Pending.Add(request);
                    EditorApplication.QueuePlayerLoopUpdate();
                }
                return null;
            }, out _);
            if (!request.Completion.Task.Wait(TimeSpan.FromSeconds(10)))
            {
                try
                {
                    MainThreadDispatcher.Run(() =>
                    {
                        s_Pending.Remove(request);
                        ReleaseBackground(request);
                        return null;
                    }, out _);
                }
                catch { }
                request.Completion.TrySetCanceled();
                throw new TimeoutException("PlayMode did not produce a UI observation frame within 10 seconds");
            }
            elapsedMs = timer.ElapsedMilliseconds;
            return request.Completion.Task.GetAwaiter().GetResult();
        }

        private static void Install()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var children = new List<PlayerLoopSystem>(loop.subSystemList);
            children.RemoveAll(system => system.type == typeof(UiFrameDispatcher));
            children.Add(new PlayerLoopSystem { type = typeof(UiFrameDispatcher), updateDelegate = Pump });
            loop.subSystemList = children.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Cancel;
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
        }

        private static void Pump()
        {
            int frame = Time.frameCount;
            for (int i = s_Pending.Count - 1; i >= 0; i--)
            {
                var request = s_Pending[i];
                if (request.LastFrameSeen != frame)
                {
                    request.LastFrameSeen = frame;
                    request.RemainingFrames--;
                }
                if (request.RemainingFrames <= 0)
                {
                    s_Pending.RemoveAt(i);
                    ReleaseBackground(request);
                    Complete(request);
                }
            }
            if (s_Pending.Count > 0)
                EditorApplication.QueuePlayerLoopUpdate();
        }

        private static void Complete(Request request)
        {
            if (request.Completion.Task.IsCompleted) return;
            try { request.Completion.TrySetResult(request.Work()); }
            catch (Exception error) { request.Completion.TrySetException(error); }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Cancel();
        }

        private static void Cancel()
        {
            for (int i = 0; i < s_Pending.Count; i++)
            {
                ReleaseBackground(s_Pending[i]);
                s_Pending[i].Completion.TrySetCanceled();
            }
            s_Pending.Clear();
        }
    }
}
