using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Yoji.U3DAILinker;
using Yoji.U3DAILinker.Settings;

namespace Yoji.U3DAILinker.Tests
{
    public sealed class U3DAILinkerSettingsStoreTests
    {
        [Test]
        public void ProjectSettingsPath_IsUnderProjectSettingsFolder()
        {
            StringAssert.StartsWith("ProjectSettings/", U3DAILinkerSettingsStore.ProjectSettingsAssetPath);
            StringAssert.EndsWith("U3DAILinkerSettings.asset", U3DAILinkerSettingsStore.ProjectSettingsAssetPath);
        }

        [Test]
        public void UserSettingsPath_IsUnderUserSettingsFolder()
        {
            StringAssert.StartsWith("UserSettings/", U3DAILinkerSettingsStore.UserSettingsAssetPath);
            StringAssert.EndsWith("U3DAILinkerUserSettings.asset", U3DAILinkerSettingsStore.UserSettingsAssetPath);
        }

        [Test]
        public void SaveProjectSettings_RejectsAbsolutePathPollution()
        {
            var s = ScriptableObject.CreateInstance<U3DAILinkerSettings>();
            s.DesiredVersions.Add(new DesiredVersion
            {
                ToolId = "bad", Revision = "file:C:/Example/U3D-Dev-Tools-AI/Packages/com.sputnicyoji.x",
            });
            Assert.IsFalse(U3DAILinkerSettingsStore.TrySaveProjectSettings(s, out var error));
            StringAssert.Contains("bad", error);
            Object.DestroyImmediate(s);
        }

        [Test]
        public void LoadOrCreateProjectSettings_WhenFileMissing_SeedsDefaultEnabledTools()
        {
            var missingPath = Path.Combine(Path.GetTempPath(), "yoji-missing-settings-" + Path.GetRandomFileName() + ".asset");
            U3DAILinkerSettings settings = null;
            try
            {
                settings = U3DAILinkerSettingsStore.LoadOrCreateProjectSettings(missingPath);
                CollectionAssert.Contains(settings.EnabledToolIds, "u3d-dev-tools-ai");
                Assert.IsFalse(File.Exists(missingPath));
            }
            finally
            {
                if (settings != null)
                    Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void LoadOrCreateProjectSettings_WhenFileExistsWithEmptyTools_PreservesEmptySelection()
        {
            var tempPath = Path.Combine(Path.GetTempPath(), "yoji-empty-settings-" + Path.GetRandomFileName() + ".asset");
            var empty = ScriptableObject.CreateInstance<U3DAILinkerSettings>();
            U3DAILinkerSettings loaded = null;
            try
            {
                File.WriteAllText(tempPath, EditorJsonUtility.ToJson(empty, true));
                loaded = U3DAILinkerSettingsStore.LoadOrCreateProjectSettings(tempPath);
                Assert.AreEqual(0, loaded.EnabledToolIds.Count);
            }
            finally
            {
                if (empty != null)
                    Object.DestroyImmediate(empty);
                if (loaded != null)
                    Object.DestroyImmediate(loaded);
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }
    }
}
