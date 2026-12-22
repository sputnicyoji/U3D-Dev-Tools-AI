using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Yoji.U3DAILinker.Agents;
using Yoji.U3DAILinker.Operations;

namespace Yoji.U3DAILinker.Settings
{
    internal sealed class AgentSyncOrchestratorResult
    {
        public bool Success;
        public string Error;

        public static AgentSyncOrchestratorResult Ok()
            => new AgentSyncOrchestratorResult { Success = true };

        public static AgentSyncOrchestratorResult Fail(string error)
            => new AgentSyncOrchestratorResult { Success = false, Error = error };
    }

    internal sealed class AgentSyncOrchestrator
    {
        private static readonly StringComparison PathComparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        private readonly IJunctionManager m_Junctions;

        public AgentSyncOrchestrator(IJunctionManager junctions)
        {
            m_Junctions = junctions ?? throw new ArgumentNullException(nameof(junctions));
        }

        public AgentSyncOrchestratorResult Sync(
            string projectRoot,
            IReadOnlyList<AgentSyncTarget> targets,
            string operationId)
        {
            return Sync(projectRoot, targets, operationId, agentRoot: null, disabledSkillNames: null);
        }

        public AgentSyncOrchestratorResult Sync(
            string projectRoot,
            IReadOnlyList<AgentSyncTarget> targets,
            string operationId,
            string agentRoot,
            IReadOnlyCollection<string> disabledSkillNames = null)
        {
            if (string.IsNullOrEmpty(projectRoot)) return AgentSyncOrchestratorResult.Fail("project root missing");
            if (targets == null) return AgentSyncOrchestratorResult.Fail("targets missing");

            var effectiveProjectRoot = Path.GetFullPath(projectRoot);
            var effectiveAgentRoot = string.IsNullOrEmpty(agentRoot)
                ? effectiveProjectRoot
                : Path.GetFullPath(agentRoot);
            var sameRoot = PathsEqual(effectiveAgentRoot, effectiveProjectRoot);
            var relSub = sameRoot
                ? string.Empty
                : U3DAILinkerProjectPaths.ComputeRelativeSubpathOrNull(effectiveAgentRoot, effectiveProjectRoot);
            var isSiblingLayout = !sameRoot && string.IsNullOrEmpty(relSub);

            var claudePath = Path.Combine(effectiveAgentRoot, "CLAUDE.md");
            var agentsPath = Path.Combine(effectiveAgentRoot, "AGENTS.md");
            var agentGitignorePath = Path.Combine(effectiveAgentRoot, ".gitignore");
            var projectGitignorePath = Path.Combine(effectiveProjectRoot, ".gitignore");

            var preflight = PreflightTargets(effectiveProjectRoot, effectiveAgentRoot, targets);
            if (!preflight.Success) return preflight;
            if (!PreflightManagedBlock(claudePath, out var claudeError)) return AgentSyncOrchestratorResult.Fail("CLAUDE.md: " + claudeError);
            if (!PreflightManagedBlock(agentsPath, out var agentsError)) return AgentSyncOrchestratorResult.Fail("AGENTS.md: " + agentsError);
            if (!PreflightGitignore(agentGitignorePath, out var gitignoreError)) return AgentSyncOrchestratorResult.Fail(".gitignore: " + gitignoreError);
            if (isSiblingLayout && !PreflightGitignore(projectGitignorePath, out var projectGitignoreError))
                return AgentSyncOrchestratorResult.Fail(".gitignore: " + projectGitignoreError);

            IReadOnlyList<IFragmentSource> fragmentSources = sameRoot
                ? (IReadOnlyList<IFragmentSource>)targets
                : SpecializeFragments(targets, U3DAILinkerProjectPaths.ComputeRelativePath(effectiveAgentRoot, effectiveProjectRoot));

            // Fragment order/name checks are kind-independent; run them now so they still fail before any skill is touched.
            var fragmentPreflight = FragmentMerger.Merge(fragmentSources, ManagedBlockKind.Claude);
            if (!fragmentPreflight.Succeeded) return AgentSyncOrchestratorResult.Fail(fragmentPreflight.Error);

            var sync = new AgentSyncService(m_Junctions);
            foreach (var target in targets)
            {
                var request = new AgentSyncRequest
                {
                    ToolId = target.ToolId,
                    SourceDir = target.SourceDir,
                    SourceRevision = target.SourceRevision,
                    OperationId = operationId,
                    SkillsRoot = Path.Combine(effectiveProjectRoot, ".u3d-ai-linker"),
                    RequiredSkillMarkers = new[] { "SKILL.md" },
                    JunctionLinks = target.ManagedSkillRelativePaths
                        .Select(p => Path.Combine(effectiveAgentRoot, p.Replace('/', Path.DirectorySeparatorChar)))
                        .ToArray(),
                };
                var result = sync.Sync(request);
                if (!result.Success)
                    return AgentSyncOrchestratorResult.Fail(target.ToolId + ": " + result.FailureStage + ": " + result.Message);
            }

            // Text blocks only after every skill and link is in place, and before disabled skills are removed,
            // so they never point at a skill that is not installed.
            if (!ManagedFileSync.Sync(claudePath, agentsPath, fragmentSources, out var managedError))
                return AgentSyncOrchestratorResult.Fail(managedError);

            CleanupDisabledSkills(effectiveProjectRoot, effectiveAgentRoot, targets, disabledSkillNames);

            var allLinkPaths = targets.SelectMany(t => t.ManagedSkillRelativePaths).ToArray();
            if (sameRoot)
            {
                var gitignoreResult = GitignoreBlockWriter.Sync(agentGitignorePath, allLinkPaths);
                if (gitignoreResult.IsConflict)
                    return AgentSyncOrchestratorResult.Fail(".gitignore: " + gitignoreResult.Message);
            }
            else if (!string.IsNullOrEmpty(relSub))
            {
                var gitignoreResult = GitignoreBlockWriter.Sync(
                    agentGitignorePath,
                    allLinkPaths,
                    "/" + relSub + "/.u3d-ai-linker/");
                if (gitignoreResult.IsConflict)
                    return AgentSyncOrchestratorResult.Fail(".gitignore: " + gitignoreResult.Message);
            }
            else
            {
                var agentGitignoreResult = GitignoreBlockWriter.Sync(
                    agentGitignorePath,
                    allLinkPaths,
                    infraLine: null);
                if (agentGitignoreResult.IsConflict)
                    return AgentSyncOrchestratorResult.Fail(".gitignore: " + agentGitignoreResult.Message);

                var projectGitignoreResult = GitignoreBlockWriter.Sync(
                    projectGitignorePath,
                    Array.Empty<string>(),
                    GitignoreBlockWriter.InfraLine,
                    includeInfraWithoutSkills: true);
                if (projectGitignoreResult.IsConflict)
                    return AgentSyncOrchestratorResult.Fail(".gitignore: " + projectGitignoreResult.Message);
            }

            return AgentSyncOrchestratorResult.Ok();
        }

        private AgentSyncOrchestratorResult PreflightTargets(
            string projectRoot,
            string agentRoot,
            IReadOnlyList<AgentSyncTarget> targets)
        {
            var skillsRoot = Path.Combine(projectRoot, ".u3d-ai-linker");
            foreach (var target in targets)
            {
                if (!Directory.Exists(target.SourceDir))
                    return AgentSyncOrchestratorResult.Fail(target.ToolId + ": source dir missing: " + target.SourceDir);
                if (!File.Exists(Path.Combine(target.SourceDir, "SKILL.md")))
                    return AgentSyncOrchestratorResult.Fail(target.ToolId + ": required marker missing: SKILL.md");

                var toolDir = Path.Combine(skillsRoot, "skills", target.ToolId);
                if (Directory.Exists(toolDir) && !OwnershipGuard.MayOverwrite(toolDir, target.ToolId))
                    return AgentSyncOrchestratorResult.Fail(target.ToolId + ": refusing to overwrite non-managed target: " + toolDir);

                foreach (var relativePath in target.ManagedSkillRelativePaths)
                {
                    var link = Path.Combine(agentRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                    if (!m_Junctions.IsJunction(link) && (Directory.Exists(link) || File.Exists(link)))
                        return AgentSyncOrchestratorResult.Fail(target.ToolId + ": refusing to overwrite non-junction skill link: " + link);
                }
            }
            return AgentSyncOrchestratorResult.Ok();
        }

        private void CleanupDisabledSkills(
            string projectRoot,
            string agentRoot,
            IReadOnlyList<AgentSyncTarget> activeTargets,
            IReadOnlyCollection<string> disabledSkillNames)
        {
            if (disabledSkillNames == null || disabledSkillNames.Count == 0)
                return;

            var activeSkills = new HashSet<string>(
                activeTargets.Select(t => t.SkillName),
                StringComparer.Ordinal);
            var managedSkillsPrefix = NormalizePath(Path.Combine(projectRoot, ".u3d-ai-linker", "skills")) + "/";

            foreach (var skillName in disabledSkillNames)
            {
                if (string.IsNullOrWhiteSpace(skillName) || activeSkills.Contains(skillName))
                    continue;

                var links = new[]
                {
                    Path.Combine(agentRoot, ".claude", "skills", skillName),
                    Path.Combine(agentRoot, ".agents", "skills", skillName),
                };
                foreach (var link in links)
                {
                    if (!m_Junctions.IsJunction(link))
                        continue;

                    var targetPath = m_Junctions.GetTarget(link);
                    if (!string.IsNullOrEmpty(targetPath) &&
                        NormalizePath(targetPath).StartsWith(managedSkillsPrefix, PathComparison))
                    {
                        m_Junctions.Delete(link);
                    }
                }

                var genDir = Path.Combine(projectRoot, ".u3d-ai-linker", "skills", skillName);
                if (Directory.Exists(genDir) &&
                    OwnershipGuard.Inspect(genDir, skillName) == OwnershipStatus.ManagedMatch)
                {
                    Directory.Delete(genDir, true);
                }
            }
        }

        private static IReadOnlyList<IFragmentSource> SpecializeFragments(
            IReadOnlyList<AgentSyncTarget> targets,
            string unityRelativePath)
        {
            var result = new List<IFragmentSource>(targets.Count);
            foreach (var target in targets)
            {
                result.Add(new SpecializedFragmentSource(
                    target,
                    SpecializeFragment(target.ClaudeFragment, ".claude/skills/" + target.SkillName, unityRelativePath),
                    SpecializeFragment(target.AgentsFragment, ".agents/skills/" + target.SkillName, unityRelativePath)));
            }
            return result;
        }

        private static string SpecializeFragment(string fragment, string skillLinkRelDir, string unityRelativePath)
        {
            if (string.IsNullOrEmpty(fragment))
                return fragment;

            return fragment
                .Replace("python client.py", "python " + skillLinkRelDir + "/client.py")
                .Replace("python evidence.py", "python " + skillLinkRelDir + "/evidence.py")
                .Replace("<unity-project-root>", unityRelativePath);
        }

        private static bool PathsEqual(string left, string right)
            => string.Equals(NormalizePath(left), NormalizePath(right), PathComparison);

        private static string NormalizePath(string path)
            => Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');

        private sealed class SpecializedFragmentSource : IFragmentSource
        {
            private readonly AgentSyncTarget m_Inner;

            public SpecializedFragmentSource(AgentSyncTarget inner, string claudeFragment, string agentsFragment)
            {
                m_Inner = inner;
                ClaudeFragment = claudeFragment;
                AgentsFragment = agentsFragment;
            }

            public string ToolId => m_Inner.ToolId;
            public string SkillName => m_Inner.SkillName;
            public int Order => m_Inner.Order;
            public string ClaudeFragment { get; }
            public string AgentsFragment { get; }
            public IReadOnlyList<string> ManagedSkillRelativePaths => m_Inner.ManagedSkillRelativePaths;
        }

        private static bool PreflightManagedBlock(string path, out string error)
        {
            error = null;
            var existing = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : string.Empty;
            var startCount = CountOccurrences(existing, ManagedBlockWriter.StartMarker);
            var endCount = CountOccurrences(existing, ManagedBlockWriter.EndMarker);
            if (startCount > 1 || endCount > 1) { error = "Duplicate u3d-ai-linker markers found."; return false; }
            if (startCount != endCount) { error = "Unbalanced u3d-ai-linker markers found."; return false; }
            if (startCount == 1 && existing.IndexOf(ManagedBlockWriter.EndMarker, StringComparison.Ordinal) < existing.IndexOf(ManagedBlockWriter.StartMarker, StringComparison.Ordinal))
            { error = "u3d-ai-linker end marker precedes start marker."; return false; }
            return true;
        }

        private static bool PreflightGitignore(string path, out string error)
        {
            error = null;
            var existing = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : string.Empty;
            var startCount = CountOccurrences(existing, GitignoreBlockWriter.StartMarker);
            var endCount = CountOccurrences(existing, GitignoreBlockWriter.EndMarker);
            if (startCount > 1 || endCount > 1) { error = "Duplicate u3d-ai-linker gitignore markers."; return false; }
            if (startCount != endCount) { error = "Unbalanced u3d-ai-linker gitignore markers."; return false; }
            if (startCount == 1 && existing.IndexOf(GitignoreBlockWriter.EndMarker, StringComparison.Ordinal) < existing.IndexOf(GitignoreBlockWriter.StartMarker, StringComparison.Ordinal))
            { error = "u3d-ai-linker gitignore end marker precedes start."; return false; }
            return true;
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }
    }
}
