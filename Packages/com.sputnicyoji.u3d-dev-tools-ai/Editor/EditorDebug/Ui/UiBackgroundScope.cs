using System;
using UnityEditor;
using UnityEngine;

namespace Yoji.EditorDebug.Ui
{
    /// Editor 失焦且 runInBackground=false 时，Windows 上的 Unity PlayMode PlayerLoop 会停在 frame=1，
    /// QueuePlayerLoopUpdate / RepaintAllViews 都无法推进。这里在活跃的 UI 观察/等待/手势期间
    /// 引用计数地临时开启运行态 Application.runInBackground，结束或退出 Play / Reload 时立即还原，
    /// 不修改 ProjectSettings 资产。
    internal static class UiBackgroundScope
    {
        internal static Func<bool> IsPlayingAndUnpaused = () => EditorApplication.isPlaying && !EditorApplication.isPaused;
        internal static Func<bool> IsEditorFocused = () => EditorApplication.isFocused;
        internal static Func<bool> GetRunInBackground = () => Application.runInBackground;
        internal static Action<bool> SetRunInBackground = value => Application.runInBackground = value;
        internal static Action NudgePlayerLoop = () => EditorApplication.QueuePlayerLoopUpdate();

        private static int s_ActiveCount;
        private static bool s_Overridden;
        private static bool s_SavedValue;

        public static bool Acquire()
        {
            if (!IsPlayingAndUnpaused())
                return false;

            if (s_ActiveCount == 0 && (IsEditorFocused() || GetRunInBackground()))
                return false;

            if (s_ActiveCount == 0)
            {
                s_SavedValue = GetRunInBackground();
                s_Overridden = true;
                SetRunInBackground(true);
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload -= ReleaseAll;
                AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
            }

            s_ActiveCount++;
            NudgePlayerLoop();
            return true;
        }

        public static void Release()
        {
            if (s_ActiveCount <= 0)
                return;

            s_ActiveCount--;
            if (s_ActiveCount == 0 && s_Overridden)
            {
                s_Overridden = false;
                SetRunInBackground(s_SavedValue);
            }
        }

        public static void ReleaseAll()
        {
            s_ActiveCount = 0;
            if (s_Overridden)
            {
                s_Overridden = false;
                SetRunInBackground(s_SavedValue);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode)
                ReleaseAll();
        }
    }
}
