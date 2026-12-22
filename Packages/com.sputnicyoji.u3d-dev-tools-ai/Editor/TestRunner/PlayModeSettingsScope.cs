using System;
using System.IO;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace Yoji.TestRunner
{
    /// The user's Enter Play Mode settings as a PlayMode run found them.
    internal sealed class PlayModeSettings
    {
        public bool Enabled;
        public EnterPlayModeOptions Options;
    }

    /// TR-1a: a PlayMode run temporarily adds DisableDomainReload to the live EditorSettings, not to the file on disk.
    /// The originals are kept in memory for the normal path and in a backup file, so a run cut off by a
    /// domain reload or an editor crash (both drop the memory copy) is undone when the service starts again.
    /// The file lives under Library, not Temp: Unity empties Temp when it opens the project, Library survives.
    internal sealed class PlayModeSettingsScope
    {
        private readonly string m_BackupPath;
        private readonly Func<PlayModeSettings> m_Read;
        private readonly Action<PlayModeSettings, bool> m_Write; // bool: temporary, must not be saved to disk
        private PlayModeSettings m_Saved;

        public PlayModeSettingsScope(string backupPath, Func<PlayModeSettings> read, Action<PlayModeSettings, bool> write)
        {
            m_BackupPath = backupPath;
            m_Read = read;
            m_Write = write;
        }

        public static PlayModeSettingsScope ForEditor(string backupPath) => new PlayModeSettingsScope(
            backupPath,
            () => new PlayModeSettings
            {
                Enabled = EditorSettings.enterPlayModeOptionsEnabled,
                Options = EditorSettings.enterPlayModeOptions,
            },
            (s, temporary) =>
            {
                EditorSettings.enterPlayModeOptionsEnabled = s.Enabled;
                EditorSettings.enterPlayModeOptions = s.Options;
                // The Test Framework calls AssetDatabase.SaveAssets when a PlayMode run starts. That skips settings that
                // are not dirty, so the override never reaches disk. The restore marks them dirty again, so changes the
                // user had not saved yet are still saved later.
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/EditorSettings.asset"))
                    if (temporary) EditorUtility.ClearDirty(asset);
                    else EditorUtility.SetDirty(asset);
            });

        /// Saves the originals (memory, then file) before overriding, so a crash between the two cannot lose them.
        public void Apply()
        {
            // A pending snapshot or backup already holds the user's value; the live settings may be our override.
            m_Saved = m_Saved ?? LoadPendingBackup() ?? m_Read();
            WriteBackup(m_Saved);
            m_Write(Override(m_Saved), true);
        }

        /// Puts the originals back and drops the backup (a stale one too); writes nothing when nothing is pending.
        public void Restore()
        {
            var original = m_Saved ?? LoadPendingBackup();
            m_Saved = null;
            if (original != null) m_Write(original, false);
            if (!File.Exists(m_BackupPath)) return;
            try { File.Delete(m_BackupPath); }
            catch (Exception e) { Debug.LogWarning("[TestRunnerMCP] could not delete the Play Mode settings backup: " + e.Message); }
        }

        // Add to the user's options (e.g. keep DisableSceneReload) instead of replacing them.
        private static PlayModeSettings Override(PlayModeSettings original) =>
            new PlayModeSettings { Enabled = true, Options = original.Options | EnterPlayModeOptions.DisableDomainReload };

        // A backup is pending only while the override it implies is still live. One left behind by a failed delete
        // is stale and must not undo later user changes (a user who picks exactly that override cannot be told apart).
        private PlayModeSettings LoadPendingBackup()
        {
            var backup = LoadBackup();
            if (backup == null) return null;
            var live = m_Read();
            var expected = Override(backup);
            return live.Enabled == expected.Enabled && live.Options == expected.Options ? backup : null;
        }

        private void WriteBackup(PlayModeSettings settings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(m_BackupPath));
                File.WriteAllText(m_BackupPath, JsonConvert.SerializeObject(settings));
            }
            catch (Exception e)
            {
                // Not fatal: the memory copy still restores on the normal path; only crash recovery is lost.
                Debug.LogWarning("[TestRunnerMCP] could not write the Play Mode settings backup: " + e.Message);
            }
        }

        private PlayModeSettings LoadBackup()
        {
            if (!File.Exists(m_BackupPath)) return null;
            try { return JsonConvert.DeserializeObject<PlayModeSettings>(File.ReadAllText(m_BackupPath)); }
            catch { return null; }
        }
    }
}
