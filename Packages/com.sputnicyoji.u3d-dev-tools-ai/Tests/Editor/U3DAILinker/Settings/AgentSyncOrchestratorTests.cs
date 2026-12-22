using System.IO;
using NUnit.Framework;
using Yoji.U3DAILinker.Operations;
using Yoji.U3DAILinker.Settings;

namespace Yoji.U3DAILinker.Tests.Settings
{
    public sealed class AgentSyncOrchestratorTests
    {
        private string m_ProjectRoot;
        private string m_SourceDir;
        private FakeJunctionManager m_Junctions;

        [SetUp]
        public void SetUp()
        {
            m_ProjectRoot = Path.Combine(Path.GetTempPath(), "u3dlinker_orchestrator_" + System.Guid.NewGuid().ToString("N"));
            m_SourceDir = Path.Combine(m_ProjectRoot, "source-skill");
            Directory.CreateDirectory(m_SourceDir);
            File.WriteAllText(Path.Combine(m_SourceDir, "SKILL.md"), "skill body");
            m_Junctions = new FakeJunctionManager();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(m_ProjectRoot)) Directory.Delete(m_ProjectRoot, true); } catch { }
        }

        [Test]
        public void Sync_CopiesSkillCreatesJunctionsAndWritesManagedFiles()
        {
            var target = Target("test-runner", "test-runner-mcp", "claude fragment", "agents fragment");
            var result = new AgentSyncOrchestrator(m_Junctions).Sync(
                m_ProjectRoot,
                new[] { target },
                operationId: "op1");

            Assert.IsTrue(result.Success, result.Error);
            Assert.IsTrue(File.Exists(Path.Combine(m_ProjectRoot, ".u3d-ai-linker", "skills", "test-runner", "SKILL.md")));
            Assert.IsTrue(m_Junctions.IsJunction(Path.Combine(m_ProjectRoot, ".claude", "skills", "test-runner-mcp")));
            Assert.IsTrue(m_Junctions.IsJunction(Path.Combine(m_ProjectRoot, ".agents", "skills", "test-runner-mcp")));
            StringAssert.Contains("claude fragment", File.ReadAllText(Path.Combine(m_ProjectRoot, "CLAUDE.md")));
            StringAssert.Contains("agents fragment", File.ReadAllText(Path.Combine(m_ProjectRoot, "AGENTS.md")));
            StringAssert.Contains("/.u3d-ai-linker/", File.ReadAllText(Path.Combine(m_ProjectRoot, ".gitignore")));
            StringAssert.Contains("/.claude/skills/test-runner-mcp", File.ReadAllText(Path.Combine(m_ProjectRoot, ".gitignore")));
        }

        [Test]
        public void Sync_WhenManagedFileConflict_FailsWithoutWritingGitignore()
        {
            File.WriteAllText(Path.Combine(m_ProjectRoot, "CLAUDE.md"), "<!-- u3d-ai-linker:start -->\n");

            var result = new AgentSyncOrchestrator(m_Junctions).Sync(
                m_ProjectRoot,
                new[] { Target("test-runner", "test-runner-mcp", "claude fragment", "agents fragment") },
                operationId: "op1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("CLAUDE.md", result.Error);
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, ".gitignore")));
        }

        [Test]
        public void Sync_WhenJunctionPathIsUserDirectory_FailsBeforeWritingManagedFiles()
        {
            Directory.CreateDirectory(Path.Combine(m_ProjectRoot, ".claude", "skills", "test-runner-mcp"));

            var result = new AgentSyncOrchestrator(m_Junctions).Sync(
                m_ProjectRoot,
                new[] { Target("test-runner", "test-runner-mcp", "claude fragment", "agents fragment") },
                operationId: "op1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("non-junction skill link", result.Error);
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, "CLAUDE.md")));
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, "AGENTS.md")));
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, ".gitignore")));
        }

        [Test]
        public void Sync_WhenSkillLinkFails_WritesNoManagedBlocksOrGitignore()
        {
            var result = new AgentSyncOrchestrator(new CreateThrowsJunctionManager()).Sync(
                m_ProjectRoot,
                new[] { Target("test-runner", "test-runner-mcp", "claude fragment", "agents fragment") },
                operationId: "op1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("junction", result.Error);
            Assert.IsFalse(Directory.Exists(Path.Combine(m_ProjectRoot, ".u3d-ai-linker", "skills", "test-runner")));
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, "CLAUDE.md")));
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, "AGENTS.md")));
            Assert.IsFalse(File.Exists(Path.Combine(m_ProjectRoot, ".gitignore")));
        }

        [Test]
        public void Sync_WhenFragmentOrderInvalid_FailsBeforeInstallingSkills()
        {
            var target = Target("test-runner", "test-runner-mcp", "claude fragment", "agents fragment");
            target.Order = -1;

            var result = new AgentSyncOrchestrator(m_Junctions).Sync(m_ProjectRoot, new[] { target }, operationId: "op1");

            Assert.IsFalse(result.Success);
            StringAssert.Contains("negative order", result.Error);
            Assert.IsFalse(Directory.Exists(Path.Combine(m_ProjectRoot, ".u3d-ai-linker")));
            Assert.AreEqual(0, m_Junctions.CreateCalls);
        }

        private sealed class CreateThrowsJunctionManager : IJunctionManager
        {
            public bool IsJunction(string linkPath) => false;
            public string GetTarget(string linkPath) => null;
            public void Create(string linkPath, string targetDir) => throw new IOException("link create failed");
            public void Delete(string linkPath) { }
        }

        [Test]
        public void Sync_SubdirectoryLayout_SplitsManagedRootsAndSpecializesFragments()
        {
            var repoRoot = Path.Combine(m_ProjectRoot, "repo");
            var clientRoot = Path.Combine(repoRoot, "client");
            Directory.CreateDirectory(clientRoot);

            var target = Target(
                "unity-ui-observe",
                "unity-ui-observe",
                "Resolve with `python client.py --project <unity-project-root> guide`.\nCapture via `python evidence.py act|shot --snapshot`.",
                "Resolve with `python client.py --project <unity-project-root> guide`.\nCapture via `python evidence.py act|shot --snapshot`.");

            var result = new AgentSyncOrchestrator(m_Junctions).Sync(
                clientRoot,
                new[] { target },
                operationId: "op-subdir",
                agentRoot: repoRoot);

            Assert.IsTrue(result.Success, result.Error);
            Assert.IsTrue(File.Exists(Path.Combine(clientRoot, ".u3d-ai-linker", "skills", "unity-ui-observe", "SKILL.md")));
            Assert.IsFalse(Directory.Exists(Path.Combine(repoRoot, ".u3d-ai-linker")));

            Assert.IsTrue(m_Junctions.IsJunction(Path.Combine(repoRoot, ".claude", "skills", "unity-ui-observe")));
            Assert.IsTrue(m_Junctions.IsJunction(Path.Combine(repoRoot, ".agents", "skills", "unity-ui-observe")));
            Assert.IsFalse(Directory.Exists(Path.Combine(clientRoot, ".claude")));
            Assert.IsFalse(Directory.Exists(Path.Combine(clientRoot, ".agents")));

            var claudeText = File.ReadAllText(Path.Combine(repoRoot, "CLAUDE.md"));
            var agentsText = File.ReadAllText(Path.Combine(repoRoot, "AGENTS.md"));
            StringAssert.Contains("python .claude/skills/unity-ui-observe/client.py --project client guide", claudeText);
            StringAssert.Contains("python .claude/skills/unity-ui-observe/evidence.py act|shot --snapshot", claudeText);
            StringAssert.Contains("python .agents/skills/unity-ui-observe/client.py --project client guide", agentsText);
            StringAssert.Contains("python .agents/skills/unity-ui-observe/evidence.py act|shot --snapshot", agentsText);
            StringAssert.DoesNotContain("<unity-project-root>", claudeText);
            StringAssert.DoesNotContain("<unity-project-root>", agentsText);

            var gitignoreText = File.ReadAllText(Path.Combine(repoRoot, ".gitignore")).Replace("\r\n", "\n");
            StringAssert.Contains("/client/.u3d-ai-linker/\n", gitignoreText);
            StringAssert.DoesNotContain("\n/.u3d-ai-linker/\n", gitignoreText);
            StringAssert.Contains("/.claude/skills/unity-ui-observe", gitignoreText);
            StringAssert.Contains("/.agents/skills/unity-ui-observe", gitignoreText);
            Assert.IsFalse(File.Exists(Path.Combine(clientRoot, ".gitignore")));
        }

        [Test]
        public void Sync_SiblingLayout_WritesSeparatedGitignoreBlocks()
        {
            var agentRoot = Path.Combine(m_ProjectRoot, "agent");
            var clientRoot = Path.Combine(m_ProjectRoot, "client");
            Directory.CreateDirectory(agentRoot);
            Directory.CreateDirectory(clientRoot);

            var target = Target(
                "test-runner-mcp",
                "test-runner-mcp",
                "Resolve with `python client.py --project <unity-project-root> ping`.",
                "Resolve with `python client.py --project <unity-project-root> ping`.");

            var result = new AgentSyncOrchestrator(m_Junctions).Sync(
                clientRoot,
                new[] { target },
                operationId: "op-sibling",
                agentRoot: agentRoot);

            Assert.IsTrue(result.Success, result.Error);
            var agentClaude = File.ReadAllText(Path.Combine(agentRoot, "CLAUDE.md"));
            StringAssert.Contains("python .claude/skills/test-runner-mcp/client.py --project ../client ping", agentClaude);

            var agentGitignore = File.ReadAllText(Path.Combine(agentRoot, ".gitignore")).Replace("\r\n", "\n");
            StringAssert.DoesNotContain(".u3d-ai-linker", agentGitignore);
            StringAssert.Contains("/.claude/skills/test-runner-mcp", agentGitignore);

            var clientGitignore = File.ReadAllText(Path.Combine(clientRoot, ".gitignore")).Replace("\r\n", "\n");
            StringAssert.Contains("/.u3d-ai-linker/", clientGitignore);
        }

        [Test]
        public void Sync_DisablingPreviouslySyncedSkill_CleansManagedArtifactsAndLeavesForeignUntouched()
        {
            var sourceB = Path.Combine(m_ProjectRoot, "source-skill-b");
            Directory.CreateDirectory(sourceB);
            File.WriteAllText(Path.Combine(sourceB, "SKILL.md"), "skill b body");

            var sourceForeign = Path.Combine(m_ProjectRoot, "source-foreign");
            Directory.CreateDirectory(sourceForeign);
            File.WriteAllText(Path.Combine(sourceForeign, "SKILL.md"), "foreign skill");

            var targetA = Target("skill-a", "skill-a", "claude a", "agents a");
            var targetB = new AgentSyncTarget
            {
                ToolId = "skill-b",
                SkillName = "skill-b",
                SourceDir = sourceB,
                SourceRevision = "rev",
                ClaudeFragment = "claude b",
                AgentsFragment = "agents b",
                Order = 21,
                ManagedSkillRelativePaths = new[] { ".claude/skills/skill-b", ".agents/skills/skill-b" },
            };

            var orchestrator = new AgentSyncOrchestrator(m_Junctions);
            var initial = orchestrator.Sync(m_ProjectRoot, new[] { targetA, targetB }, "op-init");
            Assert.IsTrue(initial.Success, initial.Error);

            // Prepare user-owned non-junction dir & foreign junction that must never be touched on disable.
            var userDirSkill = Path.Combine(m_ProjectRoot, ".claude", "skills", "user-skill");
            Directory.CreateDirectory(userDirSkill);
            File.WriteAllText(Path.Combine(userDirSkill, "note.txt"), "keep");
            var foreignJunction = Path.Combine(m_ProjectRoot, ".claude", "skills", "foreign-link-skill");
            m_Junctions.Create(foreignJunction, sourceForeign);
            var foreignGenerated = Path.Combine(m_ProjectRoot, ".u3d-ai-linker", "skills", "user-gen-skill");
            Directory.CreateDirectory(foreignGenerated);
            File.WriteAllText(Path.Combine(foreignGenerated, "custom.txt"), "keep");

            var afterDisable = orchestrator.Sync(
                m_ProjectRoot,
                new[] { targetA },
                "op-disable",
                agentRoot: m_ProjectRoot,
                disabledSkillNames: new[] { "skill-b", "user-skill", "foreign-link-skill", "user-gen-skill" });

            Assert.IsTrue(afterDisable.Success, afterDisable.Error);
            Assert.IsFalse(m_Junctions.IsJunction(Path.Combine(m_ProjectRoot, ".claude", "skills", "skill-b")));
            Assert.IsFalse(m_Junctions.IsJunction(Path.Combine(m_ProjectRoot, ".agents", "skills", "skill-b")));
            Assert.IsFalse(Directory.Exists(Path.Combine(m_ProjectRoot, ".u3d-ai-linker", "skills", "skill-b")));

            Assert.IsTrue(m_Junctions.IsJunction(Path.Combine(m_ProjectRoot, ".claude", "skills", "skill-a")));
            Assert.IsTrue(Directory.Exists(Path.Combine(m_ProjectRoot, ".u3d-ai-linker", "skills", "skill-a")));

            var claude = File.ReadAllText(Path.Combine(m_ProjectRoot, "CLAUDE.md"));
            var agents = File.ReadAllText(Path.Combine(m_ProjectRoot, "AGENTS.md"));
            var gitignore = File.ReadAllText(Path.Combine(m_ProjectRoot, ".gitignore"));
            StringAssert.Contains("claude a", claude);
            StringAssert.DoesNotContain("claude b", claude);
            StringAssert.Contains("agents a", agents);
            StringAssert.DoesNotContain("agents b", agents);
            StringAssert.Contains("/.claude/skills/skill-a", gitignore);
            StringAssert.DoesNotContain("/.claude/skills/skill-b", gitignore);

            // Foreign artifacts untouched.
            Assert.IsTrue(File.Exists(Path.Combine(userDirSkill, "note.txt")));
            Assert.IsTrue(m_Junctions.IsJunction(foreignJunction));
            Assert.IsTrue(File.Exists(Path.Combine(foreignGenerated, "custom.txt")));
        }

        private AgentSyncTarget Target(string toolId, string skillName, string claude, string agents)
        {
            return new AgentSyncTarget
            {
                ToolId = toolId,
                SkillName = skillName,
                SourceDir = m_SourceDir,
                SourceRevision = "rev",
                ClaudeFragment = claude,
                AgentsFragment = agents,
                Order = 20,
                ManagedSkillRelativePaths = new[]
                {
                    ".claude/skills/" + skillName,
                    ".agents/skills/" + skillName,
                },
            };
        }
    }
}
