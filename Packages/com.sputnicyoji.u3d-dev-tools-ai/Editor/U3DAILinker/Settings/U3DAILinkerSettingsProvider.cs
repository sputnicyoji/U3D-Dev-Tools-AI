using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Yoji.U3DAILinker.Operations;
using Yoji.U3DAILinker.Registry;

namespace Yoji.U3DAILinker.Settings
{
    /// Project Settings 入口 Project/U3D Dev Tools AI。
    /// 渲染顶部状态区 / 工具列表 / 底部操作区。所有状态计算委托 PanelStateModel 等纯逻辑类;
    /// 真实 UPM/Junction 动作由其它子系统接入(此处仅触发其入口)。
    internal static class U3DAILinkerSettingsProvider
    {
        internal const string ProviderPath = U3DAILinkerPackage.SettingsPath;
        internal const bool ActionsWired = true;

        private static U3DAILinkerSettings _project;
        private static U3DAILinkerUserSettings _user;
        private static Vector2 _pageScroll;
        private static Vector2 _toolScroll;
        private static AgentSkillStatusRow[] _agentSkillRows;
        private static string _agentSkillError;
        private static bool _agentSkillDirty = true;
        private static string _agentRootInput;
        private static string _agentRootInputError;

        [SettingsProvider]
        public static SettingsProvider CreateProvider()
        {
            return new SettingsProvider(ProviderPath, SettingsScope.Project)
            {
                label = U3DAILinkerPackage.DisplayName,
                guiHandler = OnGui,
                keywords = new[] { "linker", "agent", "skill", "upm", "registry" },
                activateHandler = (searchContext, root) =>
                {
                    _project = U3DAILinkerSettingsStore.LoadOrCreateProjectSettings();
                    _user = U3DAILinkerSettingsStore.LoadOrCreateUserSettings();
                    _agentRootInput = string.IsNullOrEmpty(_project.AgentRootRelativePath)
                        ? "."
                        : _project.AgentRootRelativePath;
                    _agentRootInputError = null;
                    MarkAgentSkillsDirty();
                },
            };
        }

        private static void OnGui(string searchContext)
        {
            EnsureSettingsLoaded();

            using (var scope = new EditorGUILayout.ScrollViewScope(_pageScroll))
            {
                _pageScroll = scope.scrollPosition;

                DrawStatusSection();
                EditorGUILayout.Space();
                DrawAgentSkillsSection();
                EditorGUILayout.Space();
                DrawToolList();
                EditorGUILayout.Space();
                DrawLocalChannelWarning();
                EditorGUILayout.Space();
                DrawPortsSection();
                EditorGUILayout.Space();
                DrawActionSection();
            }
        }

        private static void DrawStatusSection()
        {
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope())
            {
                var newChannel = (LinkerChannel)EditorGUILayout.EnumPopup("Channel", _project.Channel);
                if (newChannel != _project.Channel)
                {
                    _project.Channel = newChannel;
                    _registry = null;
                    _currentRevision = null;
                    _devSha = null;
                    _installed.Clear();
                    _agentStates.Clear();
                    MarkAgentSkillsDirty();
                    if (U3DAILinkerSettingsStore.TrySaveProjectSettings(_project, out var error))
                    {
                        // saved
                    }
                    else
                    {
                        Debug.LogError("[U3DAILinker] " + error);
                    }
                }

                EditorGUILayout.LabelField("Registry Source", _registrySource.ToString());
                EditorGUILayout.LabelField("Schema Version",
                    _registry != null ? _registry.SchemaVersion.ToString() : "-");
                EditorGUILayout.LabelField("Current Revision", _currentRevision ?? "-");
                EditorGUILayout.LabelField("Operation", _operationState.ToString());

                EditorGUILayout.LabelField("Git Available", _gitAvailable ? "yes" : "no");
                EditorGUILayout.LabelField("Network Available", _networkAvailable ? "yes" : "no");
                EditorGUILayout.LabelField("Package Manager", _upmIdle ? "idle" : "busy");
            }

            if (_project.Channel == LinkerChannel.Local)
            {
                var newRoot = EditorGUILayout.TextField("Local Repo Root", _user.LocalRepoRoot);
                if (newRoot != _user.LocalRepoRoot)
                {
                    _user.LocalRepoRoot = newRoot;
                    U3DAILinkerSettingsStore.SaveUserSettings(_user);
                }
            }
        }

        private static void DrawToolList()
        {
            EditorGUILayout.LabelField("Tools", EditorStyles.boldLabel);
            if (_registry == null)
            {
                EditorGUILayout.HelpBox("Registry not loaded. Press Refresh Registry.", MessageType.Info);
                return;
            }

            if (_agentSkillDirty)
                RefreshAgentSkillsCache();

            var rows = PanelStateModel.Build(
                _registry, _installed, _project.EnabledToolIds, _agentStates,
                _project.Channel, _user.LocalRepoRoot);

            using (var scope = new EditorGUILayout.ScrollViewScope(_toolScroll))
            {
                _toolScroll = scope.scrollPosition;
                foreach (var row in rows)
                    DrawToolRow(row);
            }
        }

        private static void DrawToolRow(ToolRow row)
        {
            using (new EditorGUILayout.VerticalScope("box"))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (row.EnabledVisible)
                    {
                        var enabled = EditorGUILayout.Toggle(row.Enabled, GUILayout.Width(20));
                        if (enabled != row.Enabled)
                            ToggleTool(row.Id, enabled);
                    }
                    else
                    {
                        GUILayout.Space(24);
                    }

                    EditorGUILayout.LabelField(row.DisplayName, GUILayout.Width(160));
                    EditorGUILayout.LabelField(row.Kind.ToString(), GUILayout.Width(60));
                    EditorGUILayout.LabelField(row.Status.ToString(), GUILayout.Width(70));
                    EditorGUILayout.LabelField(row.Installed.ToString(), GUILayout.Width(80));
                    EditorGUILayout.LabelField(row.Agent.ToString(), GUILayout.Width(90));

                    if (row.Kind == ToolKind.Infra && row.RequiredBy != null && row.RequiredBy.Length > 0)
                        EditorGUILayout.LabelField("req by: " + string.Join(",", row.RequiredBy));
                }

                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.LabelField("Current", string.IsNullOrEmpty(row.Current) ? "-" : row.Current);
                    EditorGUILayout.LabelField("Target", string.IsNullOrEmpty(row.Desired) ? "-" : row.Desired);
                    EditorGUILayout.LabelField("Current Hash", string.IsNullOrEmpty(row.CurrentHash) ? "-" : row.CurrentHash);
                    EditorGUILayout.LabelField("Target Hash", string.IsNullOrEmpty(row.ExpectedHash) ? "-" : row.ExpectedHash);
                }
            }
        }

        private static void DrawLocalChannelWarning()
        {
            if (_project.Channel != LinkerChannel.Local)
                return;

            EditorGUILayout.HelpBox(
                "Local channel writes file: dependencies into Packages/manifest.json. " +
                "These must not be committed. Absolute paths live only in UserSettings.",
                MessageType.Warning);

            if (RestorePlanner.HasLocalFileDependencies(_installed))
            {
                EditorGUILayout.HelpBox(
                    "manifest.json currently contains managed file: dependencies.",
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Restore Stable"))
                    RequestRestore(LinkerChannel.Stable);
                using (new EditorGUI.DisabledScope(_devSha == null))
                {
                    if (GUILayout.Button("Restore Dev"))
                        RequestRestore(LinkerChannel.Dev);
                }
            }
        }

        private static void DrawPortsSection()
        {
            EditorGUILayout.LabelField("Ports", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Ports are project-aware. Agent clients resolve .u3d-ai-linker/ports.json before falling back to legacy defaults.",
                MessageType.Info);

            var portsPath = BuildPortsFilePath(ProjectRoot);
            var exists = File.Exists(portsPath);
            EditorGUILayout.LabelField("Ports File", exists ? portsPath : "not generated yet");
            using (new EditorGUI.DisabledScope(!exists))
            {
                if (GUILayout.Button("Open Ports File"))
                    EditorUtility.RevealInFinder(portsPath);
            }

            if (!exists)
                return;

            if (!TryLoadPortsRows(ProjectRoot, out var rows, out var error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Warning);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("serviceId", EditorStyles.miniBoldLabel, GUILayout.Width(180));
                EditorGUILayout.LabelField("port", EditorStyles.miniBoldLabel, GUILayout.Width(60));
                EditorGUILayout.LabelField("pid", EditorStyles.miniBoldLabel, GUILayout.Width(70));
                EditorGUILayout.LabelField("source", EditorStyles.miniBoldLabel, GUILayout.Width(110));
                EditorGUILayout.LabelField("lastSeenUtc", EditorStyles.miniBoldLabel);
            }

            foreach (var row in rows)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(row.ServiceId, GUILayout.Width(180));
                    EditorGUILayout.LabelField(row.Port, GUILayout.Width(60));
                    EditorGUILayout.LabelField(row.ProcessId, GUILayout.Width(70));
                    EditorGUILayout.LabelField(row.Source, GUILayout.Width(110));
                    EditorGUILayout.LabelField(row.LastSeenUtc);
                }
            }
        }

        private static void DrawAgentSkillsSection()
        {
            EditorGUILayout.LabelField("Agent Skills", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Package Agent~/skills is the source. Sync copies skills to .u3d-ai-linker/skills and repairs Claude/Codex skill links.",
                MessageType.Info);

            EditorGUILayout.LabelField("Source Package", U3DAILinkerPackage.PackageName);
            EditorGUILayout.LabelField("PackageRoot", PackageRoot);
            EditorGUILayout.LabelField("Package Version", PackageVersion);

            if (_agentRootInput == null)
            {
                _agentRootInput = string.IsNullOrEmpty(_project.AgentRootRelativePath)
                    ? "."
                    : _project.AgentRootRelativePath;
            }

            var editedAgentRoot = EditorGUILayout.TextField("Agent Root (relative)", _agentRootInput);
            if (editedAgentRoot != _agentRootInput)
            {
                _agentRootInput = editedAgentRoot;
                var normalizedInput = string.IsNullOrWhiteSpace(editedAgentRoot) ? "." : editedAgentRoot.Trim();
                var previous = _project.AgentRootRelativePath;
                _project.AgentRootRelativePath = normalizedInput;

                string validationError = null;
                if (U3DAILinkerSettings.IsInvalidAgentRootRelativePath(normalizedInput, out var invalidReason))
                {
                    validationError = invalidReason;
                }
                else
                {
                    try
                    {
                        U3DAILinkerProjectPaths.ResolveAgentRoot(ProjectRoot, normalizedInput);
                    }
                    catch (System.Exception ex)
                    {
                        validationError = ex.Message;
                    }
                }

                if (!string.IsNullOrEmpty(validationError))
                {
                    _project.AgentRootRelativePath = previous;
                    _agentRootInputError = validationError;
                    Debug.LogError("[U3DAILinker] " + validationError);
                }
                else if (U3DAILinkerSettingsStore.TrySaveProjectSettings(_project, out var saveError))
                {
                    _agentRootInputError = null;
                    MarkAgentSkillsDirty();
                }
                else
                {
                    _project.AgentRootRelativePath = previous;
                    _agentRootInputError = saveError;
                    Debug.LogError("[U3DAILinker] " + saveError);
                }
            }

            if (!string.IsNullOrEmpty(_agentRootInputError))
                EditorGUILayout.HelpBox(_agentRootInputError, MessageType.Error);

            var resolvedAgentRoot = ResolveAgentRootOrFallback(ProjectRoot, _project, out _);
            EditorGUILayout.LabelField("AgentRoot", resolvedAgentRoot);

            if (_agentSkillDirty)
                RefreshAgentSkillsCache();

            if (!string.IsNullOrEmpty(_agentSkillError))
            {
                EditorGUILayout.HelpBox("Agent Skills unavailable: " + _agentSkillError, MessageType.Warning);
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("enabled", EditorStyles.miniBoldLabel, GUILayout.Width(55));
                    EditorGUILayout.LabelField("skill", EditorStyles.miniBoldLabel, GUILayout.Width(180));
                    EditorGUILayout.LabelField("state", EditorStyles.miniBoldLabel, GUILayout.Width(90));
                    EditorGUILayout.LabelField("Claude link", EditorStyles.miniBoldLabel, GUILayout.Width(90));
                    EditorGUILayout.LabelField("Codex link", EditorStyles.miniBoldLabel, GUILayout.Width(90));
                    EditorGUILayout.LabelField("ownership hash", EditorStyles.miniBoldLabel);
                }

                foreach (var row in _agentSkillRows ?? new AgentSkillStatusRow[0])
                {
                    var isEnabled = !IsSkillDisabled(row.SkillName);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var nextEnabled = EditorGUILayout.Toggle(isEnabled, GUILayout.Width(55));
                        if (nextEnabled != isEnabled)
                            ToggleSkill(row.SkillName, nextEnabled);
                        EditorGUILayout.LabelField(row.SkillName, GUILayout.Width(180));
                        EditorGUILayout.LabelField(row.State.ToString(), GUILayout.Width(90));
                        EditorGUILayout.LabelField(row.ClaudeLinkState.ToString(), GUILayout.Width(90));
                        EditorGUILayout.LabelField(row.AgentsLinkState.ToString(), GUILayout.Width(90));
                        EditorGUILayout.LabelField(string.IsNullOrEmpty(row.OwnershipHash) ? "-" : row.OwnershipHash);
                    }
                }
            }

            using (new EditorGUI.DisabledScope(!AreAgentButtonsEnabled(_operationState, _registry != null)))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Sync Agent Skills")) RequestSyncAgents();
                if (GUILayout.Button("Repair Skill Links")) RequestRepairLinks();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh Agent Skills")) RefreshAgentSkillsCache();
                if (GUILayout.Button("Open Generated Skills Folder")) RequestOpenFolder();
                if (GUILayout.Button("Copy Skill Update Instructions"))
                {
                    EditorGUIUtility.systemCopyBuffer = BuildSkillUpdateInstructions(
                        U3DAILinkerPackage.PackageName,
                        PackageRoot);
                    Debug.Log("[U3DAILinker] Skill update instructions copied to clipboard.");
                }
            }
        }

        private static void MarkAgentSkillsDirty()
        {
            _agentSkillDirty = true;
        }

        internal static AgentState AggregateAgentState(IReadOnlyList<AgentSkillStatusRow> rows)
        {
            if (rows == null || rows.Count == 0)
                return AgentState.NotApplicable;

            var hasActive = false;
            var hasMissing = false;
            var hasStale = false;
            foreach (var row in rows)
            {
                if (row == null || row.State == AgentSkillSyncState.Disabled)
                    continue;
                hasActive = true;
                switch (row.State)
                {
                    case AgentSkillSyncState.Conflict:
                        return AgentState.Conflict;
                    case AgentSkillSyncState.Missing:
                    case AgentSkillSyncState.SourceMissing:
                        hasMissing = true;
                        break;
                    case AgentSkillSyncState.Stale:
                        hasStale = true;
                        break;
                }
            }

            if (!hasActive)
                return AgentState.NotApplicable;
            if (hasMissing)
                return AgentState.Missing;
            if (hasStale)
                return AgentState.Stale;
            return AgentState.Synced;
        }

        private static void RefreshAgentSkillsCache()
        {
            try
            {
                EnsureSettingsLoaded();
                var agentRoot = ResolveAgentRootOrFallback(ProjectRoot, _project, out var agentRootError);
                _agentSkillRows = AgentSkillStateModel.Build(
                    ProjectRoot,
                    PackageRoot,
                    JunctionManagerFactory.CreateDefault(),
                    agentRoot,
                    _project != null ? _project.DisabledSkillIds : null);
                _agentSkillError = agentRootError;
                var aggregate = AggregateAgentState(_agentSkillRows);
                _agentStates.Clear();
                _agentStates["u3d-dev-tools-ai"] = aggregate;
                if (_registry != null)
                {
                    foreach (var entry in _registry.Entries)
                    {
                        if (!string.IsNullOrEmpty(entry.AgentAssets))
                            _agentStates[entry.Id] = aggregate;
                    }
                }
            }
            catch (System.Exception e)
            {
                _agentSkillRows = new AgentSkillStatusRow[0];
                _agentSkillError = e.Message;
                _agentStates.Clear();
            }
            finally
            {
                _agentSkillDirty = false;
            }
        }

        private static void DrawActionSection()
        {
            EditorGUILayout.LabelField("Actions", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Registry refresh, manifest install/update/rollback, and diagnostics.",
                MessageType.Info);

            using (new EditorGUI.DisabledScope(!AreActionButtonsEnabled(_operationState)))
            using (new EditorGUILayout.VerticalScope())
            {
                if (GUILayout.Button("Refresh Registry")) RequestRefreshRegistry();
                if (GUILayout.Button("Install/Update Selected")) RequestInstallSelected();
                if (GUILayout.Button("Install/Update All")) RequestInstallAll();
                if (GUILayout.Button("Rollback Manifest")) RequestRollback();
                if (GUILayout.Button("Copy Diagnostic Report")) RequestCopyDiagnostics();
            }
        }

        internal static bool AreActionButtonsEnabled(OperationState state)
        {
            return ActionsWired && state != OperationState.Running;
        }

        internal static bool AreAgentButtonsEnabled(OperationState state, bool registryLoaded)
        {
            return ActionsWired && registryLoaded && state != OperationState.Running;
        }

        internal static string BuildSkillUpdateInstructions(string packageName, string packageRoot)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Agent skill update flow");
            sb.AppendLine("Package: " + (string.IsNullOrEmpty(packageName) ? "-" : packageName));
            sb.AppendLine("PackageRoot: " + (string.IsNullOrEmpty(packageRoot) ? "-" : packageRoot));
            sb.AppendLine();
            sb.AppendLine("1. Update the UPM Git URL or package revision in Packages/manifest.json.");
            sb.AppendLine("2. Let Unity resolve the package.");
            sb.AppendLine("3. Open Project Settings > U3D Dev Tools AI.");
            sb.AppendLine("4. Press Sync Agent Skills.");
            sb.AppendLine("5. Skills are copied to .u3d-ai-linker/skills and linked into .claude/skills and .agents/skills.");
            return sb.ToString();
        }

        // --- 外部子系统注入点(由组装阶段接线;此切片提供默认空实现以保证编译与手动验证)。---

        private static LinkerRegistry _registry;
        private static RegistrySource _registrySource = RegistrySource.BundledSnapshot;
        private static OperationState _operationState = OperationState.Idle;
        private static string _currentRevision;
        private static string _devSha;
        private static bool _gitAvailable = true;
        private static bool _networkAvailable = true;
        private static bool _upmIdle = true;

        private static readonly Dictionary<string, InstalledPackageInfo> _installed =
            new Dictionary<string, InstalledPackageInfo>();
        private static readonly Dictionary<string, AgentState> _agentStates =
            new Dictionary<string, AgentState>();
        private static readonly Dictionary<string, string> _expectedHashesByPackageName =
            new Dictionary<string, string>();

        private static bool IsSkillDisabled(string skillName)
        {
            return _project != null &&
                   _project.DisabledSkillIds != null &&
                   _project.DisabledSkillIds.Contains(skillName);
        }

        private static void ToggleSkill(string skillName, bool enabled)
        {
            EnsureSettingsLoaded();
            if (_project.DisabledSkillIds == null)
                _project.DisabledSkillIds = new List<string>();

            if (enabled)
            {
                _project.DisabledSkillIds.RemoveAll(id => string.Equals(id, skillName, System.StringComparison.Ordinal));
            }
            else if (!_project.DisabledSkillIds.Contains(skillName))
            {
                _project.DisabledSkillIds.Add(skillName);
            }

            if (!U3DAILinkerSettingsStore.TrySaveProjectSettings(_project, out var error))
                Debug.LogError("[U3DAILinker] " + error);

            MarkAgentSkillsDirty();
        }

        private static string ResolveAgentRootOrFallback(
            string projectRoot,
            U3DAILinkerSettings project,
            out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(projectRoot))
                return projectRoot;

            try
            {
                return U3DAILinkerProjectPaths.ResolveAgentRoot(
                    projectRoot,
                    project != null ? project.AgentRootRelativePath : ".");
            }
            catch (System.Exception e)
            {
                error = e.Message;
                return projectRoot;
            }
        }

        private static void ToggleTool(string toolId, bool enabled)
        {
            if (enabled)
            {
                if (!_project.EnabledToolIds.Contains(toolId))
                    _project.EnabledToolIds.Add(toolId);
            }
            else
            {
                _project.EnabledToolIds.Remove(toolId);
            }

            if (!U3DAILinkerSettingsStore.TrySaveProjectSettings(_project, out var error))
                Debug.LogError("[U3DAILinker] " + error);
        }

        private static void RequestRestore(LinkerChannel target)
        {
            EnsureSettingsLoaded();
            if (!TryLoadRegistryForChannel(target, out var targetRegistry, out var error))
            {
                Debug.LogError("[U3DAILinker] " + error);
                return;
            }

            var result = NewActionService().RestoreToChannel(
                targetRegistry,
                target,
                _devSha,
                _installed,
                acceptConflicts: false);
            ReportAction("Restore " + target, result);
            if (result != null && result.Success)
                ApplyRestoredChannel(target, targetRegistry);
        }

        private static void RequestRefreshRegistry()
        {
            EnsureSettingsLoaded();
            if (TryLoadBundledRegistry(RegistryChannelForCurrentProject(), out var registry, out var error))
            {
                _registry = registry;
                _registrySource = RegistrySource.BundledSnapshot;
                if (_project != null && _project.Channel == LinkerChannel.Dev)
                {
                    if (!TryResolveDevSha(registry, out _devSha, out error))
                    {
                        Debug.LogError("[U3DAILinker] " + error);
                        return;
                    }
                    _currentRevision = _devSha;
                }
                else
                {
                    _devSha = null;
                    _currentRevision = registry.Branch ?? registry.Channel.ToString();
                }
                RefreshExpectedHashes(_registry, _project != null ? _project.Channel : LinkerChannel.Stable, _devSha);
                RefreshInstalledSnapshot(_registry, new UnityInstalledPackageProbe());
                MarkAgentSkillsDirty();
                Debug.Log("[U3DAILinker] Registry refreshed: " + _registry.Entries.Count + " entries.");
            }
            else
            {
                Debug.LogError("[U3DAILinker] " + error);
            }
        }

        private static void RequestInstallSelected()
        {
            EnsureSettingsLoaded();
            if (!EnsureRegistryLoaded())
                return;
            var result = NewActionService().InstallOrUpdateSelected(
                _registry,
                _project,
                _user,
                acceptConflicts: false);
            ReportAction("Install/Update Selected", result);
        }

        private static void RequestInstallAll()
        {
            EnsureSettingsLoaded();
            if (!EnsureRegistryLoaded())
                return;
            var result = NewActionService().InstallOrUpdateAll(
                _registry,
                _project,
                _user,
                acceptConflicts: false);
            ReportAction("Install/Update All", result);
        }

        private static void RequestSyncAgents()
        {
            SyncAgentsForProject(ProjectRoot);
        }

        internal static bool SyncAgentsForProject(string projectRoot)
        {
            EnsureSettingsLoaded();
            if (!EnsureRegistryLoaded())
                return false;

            try
            {
                _operationState = OperationState.Running;
                var agentRoot = ResolveAgentRootOrFallback(projectRoot, _project, out var agentRootError);
                if (!string.IsNullOrEmpty(agentRootError))
                {
                    _operationState = OperationState.Failed;
                    Debug.LogError("[U3DAILinker] Sync Agent Skills failed: invalid AgentRootRelativePath: " + agentRootError);
                    return false;
                }

                var targets = AgentPackageSourceResolver.Resolve(
                    _registry,
                    _project.EnabledToolIds,
                    new UnityResolvedPackagePathProvider(),
                    _project.DisabledSkillIds);
                var result = new AgentSyncOrchestrator(JunctionManagerFactory.CreateDefault()).Sync(
                    projectRoot,
                    targets,
                    NewOperationId(),
                    agentRoot,
                    _project.DisabledSkillIds);
                if (!result.Success)
                {
                    _operationState = OperationState.Failed;
                    Debug.LogError("[U3DAILinker] Sync Agent Skills failed: " + result.Error);
                    return false;
                }

                _operationState = OperationState.Idle;
                Debug.Log("[U3DAILinker] Sync Agent Skills succeeded: " + targets.Count + " tools.");
                return true;
            }
            catch (System.Exception e)
            {
                _operationState = OperationState.Failed;
                Debug.LogError("[U3DAILinker] Sync Agent Skills failed: " + e.Message);
                return false;
            }
            finally
            {
                MarkAgentSkillsDirty();
            }
        }

        private static void RequestRepairLinks()
        {
            RequestSyncAgents();
        }

        private static string NewOperationId()
        {
            return System.DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + System.Guid.NewGuid().ToString("N");
        }
        private static void RequestRollback()
        {
            var result = NewActionService().RollbackManifest();
            ReportAction("Rollback Manifest", result);
        }

        private static void RequestOpenFolder()
        {
            var path = Path.Combine(ProjectRoot, ".u3d-ai-linker", "skills");
            if (!Directory.Exists(path))
                path = Path.Combine(ProjectRoot, ".u3d-ai-linker");
            if (!Directory.Exists(path))
            {
                Debug.LogWarning("[U3DAILinker] Generated folder does not exist yet: " + path);
                return;
            }
            EditorUtility.RevealInFinder(path);
        }

        private static void RequestCopyDiagnostics()
        {
            EnsureSettingsLoaded();
            var report = BuildDiagnosticReport(
                _project,
                _user,
                _registry,
                _installed,
                _agentStates,
                _registrySource,
                _operationState,
                _currentRevision,
                _devSha,
                ProjectRoot,
                PackageRoot);
            EditorGUIUtility.systemCopyBuffer = report;
            Debug.Log("[U3DAILinker] Diagnostic report copied to clipboard.");
        }

        internal static void EnsureSettingsLoaded()
        {
            if (_project == null)
                _project = U3DAILinkerSettingsStore.LoadOrCreateProjectSettings();
            if (_user == null)
                _user = U3DAILinkerSettingsStore.LoadOrCreateUserSettings();
        }

        private static bool EnsureRegistryLoaded()
        {
            EnsureSettingsLoaded();
            if (_registry != null)
                return true;
            RequestRefreshRegistry();
            return _registry != null;
        }

        private static U3DAILinkerActionService NewActionService()
        {
            return new U3DAILinkerActionService(
                ProjectRoot,
                new UnityUpmClient(),
                new UnityInstalledPackageProbe(),
                _devSha);
        }

        private static void ApplyRestoredChannel(LinkerChannel target, LinkerRegistry targetRegistry)
        {
            EnsureSettingsLoaded();
            _project.Channel = target;
            _registry = targetRegistry;
            _registry.Channel = target;
            if (target != LinkerChannel.Dev)
                _devSha = null;
            _currentRevision = target == LinkerChannel.Dev
                ? _devSha
                : targetRegistry.Branch ?? targetRegistry.Channel.ToString();

            if (!U3DAILinkerSettingsStore.TrySaveProjectSettings(_project, out var error))
                Debug.LogError("[U3DAILinker] " + error);

            RefreshExpectedHashes(_registry, target, _devSha);
            RefreshInstalledSnapshot(_registry, new UnityInstalledPackageProbe());
        }

        internal static Dictionary<string, InstalledPackageInfo> BuildInstalledSnapshot(
            LinkerRegistry registry,
            IInstalledPackageProbe probe,
            IReadOnlyDictionary<string, string> expectedHashes = null)
        {
            var result = new Dictionary<string, InstalledPackageInfo>();
            if (registry == null || probe == null)
                return result;

            foreach (var entry in registry.Entries)
            {
                var expectedHash = expectedHashes != null && expectedHashes.TryGetValue(entry.PackageName, out var hash)
                    ? hash
                    : null;
                var info = BuildInstalledPackageInfo(probe, entry.PackageName, expectedHash);
                if (info != null && !string.IsNullOrEmpty(info.ResolvedUrl))
                    result[entry.PackageName] = info;
            }

            return result;
        }

        private static InstalledPackageInfo BuildInstalledPackageInfo(
            IInstalledPackageProbe probe,
            string packageName,
            string expectedHash)
        {
            if (probe is UnityInstalledPackageProbe unityProbe)
                return unityProbe.GetInstalledPackageInfo(packageName, expectedHash);

            var url = probe.GetInstalledUrl(packageName);
            return string.IsNullOrEmpty(url)
                ? null
                : new InstalledPackageInfo(packageName, url, ToolUrlBuilder.IsManagedUrl(url))
                {
                    ExpectedHash = expectedHash,
                };
        }

        private static void RefreshInstalledSnapshot(LinkerRegistry registry, IInstalledPackageProbe probe)
        {
            _installed.Clear();
            foreach (var kv in BuildInstalledSnapshot(registry, probe, _expectedHashesByPackageName))
                _installed[kv.Key] = kv.Value;
        }

        private static void RefreshExpectedHashes(
            LinkerRegistry registry,
            LinkerChannel channel,
            string devSha)
        {
            _expectedHashesByPackageName.Clear();
            if (registry == null)
                return;

            if (channel == LinkerChannel.Dev)
            {
                if (string.IsNullOrEmpty(devSha))
                    return;
                foreach (var entry in registry.Entries.Where(e => e.Status == ToolStatus.Ready))
                    _expectedHashesByPackageName[entry.PackageName] = devSha;
                return;
            }

            if (channel != LinkerChannel.Stable)
                return;

            var resolver = new GitLsRemoteResolver(ToolUrlBuilder.RepoUrl);
            foreach (var entry in registry.Entries.Where(e => e.Status == ToolStatus.Ready))
            {
                try
                {
                    _expectedHashesByPackageName[entry.PackageName] = resolver.ResolveTagSha(entry.Revision);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[U3DAILinker] resolve stable tag hash failed for " +
                                     entry.Id + " (" + entry.Revision + "): " + e.Message);
                }
            }
        }

        private static void ReportAction(string action, U3DAILinkerActionResult result)
        {
            if (result == null)
            {
                Debug.LogError("[U3DAILinker] " + action + " failed: no result");
                return;
            }

            if (!result.Success)
            {
                _operationState = OperationState.Failed;
                Debug.LogError("[U3DAILinker] " + action + " failed: " + result.Error);
                return;
            }

            _operationState = result.QueueResult == QueueStepResult.Requested
                ? OperationState.Running
                : OperationState.Idle;

            if (_registry != null)
                RefreshInstalledSnapshot(_registry, new UnityInstalledPackageProbe());

            var queue = result.QueueResult.HasValue ? " queue=" + result.QueueResult.Value : string.Empty;
            Debug.Log("[U3DAILinker] " + action + " succeeded." + queue);
        }

        internal static string BuildDiagnosticReport(
            U3DAILinkerSettings project,
            U3DAILinkerUserSettings user,
            LinkerRegistry registry,
            IReadOnlyDictionary<string, InstalledPackageInfo> installed,
            IReadOnlyDictionary<string, AgentState> agentStates,
            RegistrySource registrySource,
            OperationState operationState,
            string currentRevision,
            string devSha,
            string projectRoot,
            string packageRoot)
        {
            var sb = new StringBuilder();
            sb.AppendLine("U3D Dev Tools AI Diagnostic Report");
            sb.AppendLine("GeneratedUtc: " + System.DateTime.UtcNow.ToString("o"));
            sb.AppendLine("ProjectRoot: " + (projectRoot ?? "-"));
            sb.AppendLine("PackageRoot: " + (packageRoot ?? "-"));
            sb.AppendLine("ProviderPath: " + ProviderPath);
            sb.AppendLine("Channel: " + (project != null ? project.Channel.ToString() : "-"));
            sb.AppendLine("EnabledToolIds: " + (project != null ? string.Join(",", project.EnabledToolIds) : "-"));
            sb.AppendLine("AgentRootRelativePath: " + (project != null && !string.IsNullOrEmpty(project.AgentRootRelativePath) ? project.AgentRootRelativePath : "."));
            sb.AppendLine("DisabledSkillIds: " + (project != null && project.DisabledSkillIds != null && project.DisabledSkillIds.Count > 0 ? string.Join(",", project.DisabledSkillIds) : "-"));
            sb.AppendLine("LocalRepoRootSet: " + (user != null && !string.IsNullOrEmpty(user.LocalRepoRoot) ? "yes" : "no"));
            sb.AppendLine("RegistrySource: " + registrySource);
            sb.AppendLine("RegistryEntries: " + (registry != null ? registry.Entries.Count.ToString() : "-"));
            sb.AppendLine("CurrentRevision: " + (currentRevision ?? "-"));
            sb.AppendLine("DevSha: " + (devSha ?? "-"));
            sb.AppendLine("Operation: " + operationState);
            sb.AppendLine("SelfPackage: " + BuildSelfPackageSummary());
            sb.AppendLine();
            sb.AppendLine("Ports:");
            sb.AppendLine(LoadPortsSummary(projectRoot));
            sb.AppendLine();
            AppendAgentSkillsDiagnostics(sb, projectRoot, packageRoot, project);
            sb.AppendLine();

            if (registry == null)
            {
                sb.AppendLine("Rows: registry not loaded");
                return sb.ToString();
            }

            var rows = PanelStateModel.Build(
                registry,
                installed,
                project != null ? project.EnabledToolIds : null,
                agentStates,
                project != null ? project.Channel : LinkerChannel.Stable,
                user != null ? user.LocalRepoRoot : null);

            sb.AppendLine("Rows:");
            foreach (var row in rows)
            {
                sb.AppendLine("- " + row.Id +
                              " kind=" + row.Kind +
                              " status=" + row.Status +
                              " enabled=" + row.Enabled +
                              " install=" + row.Installed +
                              " agent=" + row.Agent);
                sb.AppendLine("  current=" + (row.Current ?? "-"));
                sb.AppendLine("  target=" + (row.Desired ?? "-"));
                sb.AppendLine("  currentHash=" + (row.CurrentHash ?? "-"));
                sb.AppendLine("  targetHash=" + (row.ExpectedHash ?? "-"));
            }
            return sb.ToString();
        }

        private static void AppendAgentSkillsDiagnostics(
            StringBuilder sb,
            string projectRoot,
            string packageRoot,
            U3DAILinkerSettings project)
        {
            if (string.IsNullOrEmpty(projectRoot) || string.IsNullOrEmpty(packageRoot))
            {
                sb.AppendLine("Agent Skills: unavailable: projectRoot or packageRoot missing");
                return;
            }

            try
            {
                var agentRoot = ResolveAgentRootOrFallback(projectRoot, project, out var agentRootError);
                if (!string.IsNullOrEmpty(agentRootError))
                    sb.AppendLine("AgentRoot: invalid (" + agentRootError + "), fallback=" + agentRoot);
                else
                    sb.AppendLine("AgentRoot: " + agentRoot);

                var rows = AgentSkillStateModel.Build(
                    projectRoot,
                    packageRoot,
                    JunctionManagerFactory.CreateDefault(),
                    agentRoot,
                    project != null ? project.DisabledSkillIds : null);
                sb.AppendLine("Agent Skills:");
                foreach (var row in rows)
                {
                    sb.AppendLine("- " + row.SkillName +
                                  " state=" + row.State +
                                  " claudeLink=" + row.ClaudeLinkState +
                                  " codexLink=" + row.AgentsLinkState +
                                  " ownershipHash=" + (row.OwnershipHash ?? "-"));
                    sb.AppendLine("  source=" + (row.SourcePath ?? "-"));
                    sb.AppendLine("  generated=" + (row.GeneratedPath ?? "-"));
                    sb.AppendLine("  claude=" + (row.ClaudeLinkPath ?? "-"));
                    sb.AppendLine("  codex=" + (row.AgentsLinkPath ?? "-"));
                    sb.AppendLine("  message=" + (row.Message ?? "-"));
                }
            }
            catch (System.Exception e)
            {
                sb.AppendLine("Agent Skills: unavailable: " + e.Message);
            }
        }

        private static string LoadPortsSummary(string projectRoot)
        {
            if (!File.Exists(BuildPortsFilePath(projectRoot)))
                return "missing";

            if (!TryLoadPortsRows(projectRoot, out var rows, out var error))
                return error;

            if (rows.Count == 0)
                return "no instances";

            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                sb.AppendLine("- " + row.ServiceId +
                              " port=" + row.Port +
                              " pid=" + row.ProcessId +
                              " source=" + row.Source +
                              " lastSeenUtc=" + row.LastSeenUtc);
            }
            return sb.ToString().TrimEnd();
        }

        private static bool TryLoadPortsRows(
            string projectRoot,
            out List<PortDiagnosticRow> rows,
            out string error)
        {
            rows = new List<PortDiagnosticRow>();
            error = null;

            var path = BuildPortsFilePath(projectRoot);
            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                var instances = root["instances"] as JArray;
                if (instances == null)
                    return true;

                foreach (var item in instances.OfType<JObject>())
                {
                    rows.Add(new PortDiagnosticRow
                    {
                        ServiceId = ReadString(item, "serviceId"),
                        Port = ReadString(item, "port"),
                        ProcessId = ReadString(item, "processId"),
                        Source = ReadString(item, "portSource"),
                        LastSeenUtc = ReadString(item, "lastSeenUtc"),
                    });
                }
                return true;
            }
            catch (System.Exception e)
            {
                error = "invalid json: " + e.Message;
                return false;
            }
        }

        private static string ReadString(JObject item, string name)
        {
            var value = item[name];
            return value != null ? value.ToString() : "-";
        }

        private static string BuildPortsFilePath(string projectRoot)
        {
            return string.IsNullOrEmpty(projectRoot)
                ? string.Empty
                : Path.Combine(projectRoot, ".u3d-ai-linker", "ports.json");
        }

        private sealed class PortDiagnosticRow
        {
            public string ServiceId;
            public string Port;
            public string ProcessId;
            public string Source;
            public string LastSeenUtc;
        }

        private static string BuildSelfPackageSummary()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(U3DAILinkerPackage).Assembly);
            if (info == null)
                return "-";

            var git = ReadMember(info, "git");
            var hash = ReadMember(git, "hash") ?? "-";
            var revision = ReadMember(git, "revision") ?? "-";
            return "name=" + info.name +
                   " source=" + info.source +
                   " packageId=" + info.packageId +
                   " resolvedPath=" + info.resolvedPath +
                   " gitHash=" + hash +
                   " gitRevision=" + revision;
        }

        private static string ReadMember(object instance, string name)
        {
            if (instance == null)
                return null;
            var type = instance.GetType();
            var prop = type.GetProperty(name);
            if (prop != null)
                return prop.GetValue(instance, null) as string;
            var field = type.GetField(name);
            return field != null ? field.GetValue(instance) as string : null;
        }

        private static bool TryLoadBundledRegistry(
            RegistryChannel channel,
            out LinkerRegistry registry,
            out string error)
        {
            registry = null;
            error = null;

            var fileName = channel == RegistryChannel.Dev ? "dev.json" : "stable.json";
            var path = Path.Combine(PackageRoot, "Registry", fileName);
            if (!File.Exists(path))
            {
                error = "bundled registry missing: " + path;
                return false;
            }

            try
            {
                var doc = RegistryParser.Parse(File.ReadAllText(path));
                RegistryValidator.Validate(doc, channel);
                registry = ToRegistryView(doc, _project != null ? _project.Channel : LinkerChannel.Stable);
                return true;
            }
            catch (System.Exception e)
            {
                error = "load bundled registry failed: " + e.Message;
                return false;
            }
        }

        private static bool TryLoadRegistryForChannel(
            LinkerChannel channel,
            out LinkerRegistry registry,
            out string error)
        {
            registry = null;
            error = null;
            var registryChannel = channel == LinkerChannel.Stable
                ? RegistryChannel.Stable
                : RegistryChannel.Dev;

            if (!TryLoadBundledRegistry(registryChannel, out registry, out error))
                return false;

            registry.Channel = channel;
            if (channel == LinkerChannel.Dev && !TryResolveDevSha(registry, out _devSha, out error))
                return false;

            return true;
        }

        internal static bool TryLoadBundledRegistryForCurrentProject(
            LinkerChannel channel,
            out LinkerRegistry registry,
            out string error)
        {
            var registryChannel = RegistryChannelForProject(channel);
            if (!TryLoadBundledRegistry(registryChannel, out registry, out error))
                return false;
            registry.Channel = channel;
            return true;
        }

        private static bool TryResolveDevSha(LinkerRegistry registry, out string sha, out string error)
        {
            sha = null;
            error = null;
            try
            {
                sha = new GitLsRemoteResolver(ToolUrlBuilder.RepoUrl).ResolveBranchSha(registry.Branch);
                return true;
            }
            catch (System.Exception e)
            {
                error = "resolve dev SHA failed: " + e.Message;
                return false;
            }
        }

        private static LinkerRegistry ToRegistryView(RegistryDocument doc, LinkerChannel channel)
        {
            var result = new LinkerRegistry
            {
                SchemaVersion = doc.SchemaVersion,
                Channel = channel,
                Branch = doc.Branch,
            };

            foreach (var entry in doc.Entries.OrderBy(e => e.Order))
            {
                ToolStatusExtensions.TryParse(entry.Status, out var status);
                ToolKindExtensions.TryParse(entry.Kind, out var kind);
                result.Entries.Add(new RegistryEntryView
                {
                    Id = entry.Id,
                    Status = status,
                    Kind = kind,
                    Order = entry.Order,
                    PackageName = entry.PackageName,
                    PackagePath = entry.PackagePath,
                    Revision = entry.Revision,
                    DefaultEnabled = entry.DefaultEnabled,
                    UserToggle = entry.UserToggle,
                    AgentAssets = entry.AgentAssets,
                    MinUnity = entry.MinUnity,
                    DisplayName = entry.Id,
                    DependsOn = entry.DependsOn != null
                        ? entry.DependsOn.ToList()
                        : new List<string>(),
                });
            }

            return result;
        }

        internal static RegistryChannel RegistryChannelForProject(LinkerChannel channel)
        {
            return channel == LinkerChannel.Dev || channel == LinkerChannel.Local
                ? RegistryChannel.Dev
                : RegistryChannel.Stable;
        }

        private static RegistryChannel RegistryChannelForCurrentProject()
        {
            return RegistryChannelForProject(_project != null ? _project.Channel : LinkerChannel.Stable);
        }

        private static string ProjectRoot
            => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        private static string PackageRoot
        {
            get
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(U3DAILinkerPackage).Assembly);
                if (info != null && !string.IsNullOrEmpty(info.resolvedPath))
                    return info.resolvedPath;
                return Path.Combine(ProjectRoot, "Packages", U3DAILinkerPackage.PackageName);
            }
        }

        private static string PackageVersion
            => UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                   typeof(U3DAILinkerPackage).Assembly)?.version ?? "-";
    }
}
