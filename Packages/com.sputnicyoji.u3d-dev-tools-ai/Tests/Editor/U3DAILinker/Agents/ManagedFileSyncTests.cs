using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Yoji.U3DAILinker.Agents;

namespace Yoji.U3DAILinker.Tests.Agents
{
    public class ManagedFileSyncTests
    {
        private string m_Dir;
        private string m_Claude;
        private string m_Agents;

        [SetUp]
        public void SetUp()
        {
            m_Dir = Path.Combine(Path.GetTempPath(), "u3dsync_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Dir);
            m_Claude = Path.Combine(m_Dir, "CLAUDE.md");
            m_Agents = Path.Combine(m_Dir, "AGENTS.md");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_Dir)) Directory.Delete(m_Dir, true);
        }

        private static FakeFragmentSource Src(string toolId, string skill, int order)
            => new FakeFragmentSource
            {
                ToolId = toolId,
                SkillName = skill,
                Order = order,
                ClaudeFragment = "C_" + toolId,
                AgentsFragment = "A_" + toolId
            };

        private static List<IFragmentSource> OneTool() => new List<IFragmentSource> { Src("a", "skill-a", 1) };

        [Test]
        public void Sync_TwoTools_WritesBothManagedFiles()
        {
            var sources = new List<IFragmentSource>
            {
                Src("b", "skill-b", 2),
                Src("a", "skill-a", 1)
            };

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, sources, out var error);

            Assert.IsTrue(ok, error);
            Assert.IsTrue(File.Exists(m_Claude));
            Assert.IsTrue(File.Exists(m_Agents));
            var claude = File.ReadAllText(m_Claude).Replace("\r\n", "\n");
            StringAssert.Contains("C_a", claude);
            StringAssert.Contains("C_b", claude);
            Assert.Less(claude.IndexOf("C_a"), claude.IndexOf("C_b"));
        }

        [Test]
        public void Sync_DuplicateSkillName_WritesNothing()
        {
            var sources = new List<IFragmentSource>
            {
                Src("a", "dup", 1),
                Src("b", "dup", 2)
            };

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, sources, out var error);

            Assert.IsFalse(ok);
            StringAssert.Contains("dup", error);
            Assert.IsFalse(File.Exists(m_Claude), "CLAUDE.md must not be created on preflight failure");
            Assert.IsFalse(File.Exists(m_Agents), "AGENTS.md must not be created on preflight failure");
        }

        [Test]
        public void Sync_CorruptExistingFile_ReportsConflictAndLeavesItUntouched()
        {
            var corrupt = "<!-- u3d-ai-linker:start -->\nstray\n";
            File.WriteAllText(m_Claude, corrupt);
            var sources = new List<IFragmentSource> { Src("a", "skill-a", 1) };

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, sources, out var error);

            Assert.IsFalse(ok);
            StringAssert.Contains("CLAUDE.md", error);
            Assert.AreEqual(corrupt, File.ReadAllText(m_Claude));
        }

        [Test]
        public void Sync_WhenClaudeIsAtAgentsImportStub_PreservesStubAndWritesAgentsOnly()
        {
            const string stub = "@AGENTS.md\n";
            File.WriteAllText(m_Claude, stub);
            var sources = new List<IFragmentSource> { Src("a", "skill-a", 1) };

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, sources, out var error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(stub, File.ReadAllText(m_Claude));
            var agents = File.ReadAllText(m_Agents).Replace("\r\n", "\n");
            StringAssert.Contains("A_a", agents);
            StringAssert.DoesNotContain("C_a", agents);
        }

        [Test]
        public void Sync_WhenClaudeImportsAgentsBesideOwnText_LeavesClaudeUntouched()
        {
            const string text = "@AGENTS.md\n\nProject notes for Claude only.\n";
            File.WriteAllText(m_Claude, text);

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, new List<IFragmentSource> { Src("a", "skill-a", 1) }, out var error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(text, File.ReadAllText(m_Claude));
            StringAssert.Contains("A_a", File.ReadAllText(m_Agents));
        }

        [TestCase("")]
        [TestCase("Text after the block.\n")]
        public void Sync_WhenClaudeImportsAgents_RemovesTheBlockAnEarlierSyncAdded(string after)
        {
            const string before = "@AGENTS.md\n\nProject notes for Claude only.\n";
            File.WriteAllText(m_Claude, before);
            Assert.AreEqual(BlockWriteResult.Status.Written, ManagedBlockWriter.Write(m_Claude, "C_a").Outcome);
            File.AppendAllText(m_Claude, after);

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, new List<IFragmentSource> { Src("a", "skill-a", 1) }, out var error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(before + after, File.ReadAllText(m_Claude));
        }

        [TestCase("See @AGENTS.md for shared rules.\n")]
        [TestCase("- @./AGENTS.md\n")]
        [TestCase("# Project\r\n\r\n@AGENTS.md\r\n\r\nUse `rg`, see <docs>.\r\n")]
        public void Sync_WhenClaudeImportsAgentsInItsText_WritesNoBlock(string text)
        {
            File.WriteAllText(m_Claude, text);

            Assert.IsTrue(ManagedFileSync.Sync(m_Claude, m_Agents, OneTool(), out var error), error);

            Assert.AreEqual(text, File.ReadAllText(m_Claude));
        }

        // Claude Code does not import from code or comments, so without its own block it would get no rules at all.
        [TestCase("Shared rules live in `@AGENTS.md`.\n")]
        [TestCase("Write ``@AGENTS.md`` here.\n")]
        [TestCase("Import with `a line such as\n@AGENTS.md in\nCLAUDE.md`.\n")]
        [TestCase("```\n@AGENTS.md\n```\n")]
        [TestCase("````markdown\n```\n@AGENTS.md\n```\n````\n")]
        [TestCase("```markdown\n```bash\n@AGENTS.md\n```\n")]
        [TestCase("```x``` is a span.\n\n```\n@AGENTS.md\n```\n")]
        [TestCase("~~~md\n@AGENTS.md\n")]
        [TestCase("> ```\n> @AGENTS.md\n> ```\n")]
        [TestCase("1. ```\n   @AGENTS.md\n   ```\n")]
        [TestCase("    @AGENTS.md\n")]
        [TestCase("-     @AGENTS.md\n")]
        [TestCase("  \t@AGENTS.md\n")]
        [TestCase("<!--\n@AGENTS.md\n-->\n")]
        [TestCase("@AGENTS.md<!-- not closed\n\nnotes\n")]
        [TestCase("mail@AGENTS.md or @AGENTS.md.bak\n")]
        [TestCase("Notes\n<!-- u3d-ai-linker:start -->\n@AGENTS.md\n<!-- u3d-ai-linker:end -->\n")]
        public void Sync_WhenAgentsIsNotReallyImported_WritesTheBlockOnce(string text)
        {
            File.WriteAllText(m_Claude, text);

            Assert.IsTrue(ManagedFileSync.Sync(m_Claude, m_Agents, OneTool(), out var error), error);
            var first = File.ReadAllText(m_Claude);
            Assert.IsTrue(ManagedFileSync.Sync(m_Claude, m_Agents, OneTool(), out error), error);

            StringAssert.Contains("C_a", first);
            Assert.AreEqual(first, File.ReadAllText(m_Claude), "a second sync must not flip the result");
        }

        [TestCase("last note", "\nafter\n", "last note\nafter\n")]
        [TestCase("last note", "after\n", "last note\nafter\n")]
        [TestCase("last note\n", "after\n", "last note\nafter\n")]
        [TestCase("last note\n", "", "last note\n")]
        public void Sync_RemovingABlock_NeverJoinsTheTextAroundIt(string before, string after, string expected)
        {
            File.WriteAllText(m_Claude, "@AGENTS.md\n" + before + "<!-- u3d-ai-linker:start -->\nold\n<!-- u3d-ai-linker:end -->" + after);

            Assert.IsTrue(ManagedFileSync.Sync(m_Claude, m_Agents, OneTool(), out var error), error);

            Assert.AreEqual("@AGENTS.md\n" + expected, File.ReadAllText(m_Claude));
        }

        [Test]
        public void Sync_WhenAgentsCannotBeWritten_KeepsTheClaudeBlock()
        {
            File.WriteAllText(m_Claude, "@AGENTS.md\n");
            ManagedBlockWriter.Write(m_Claude, "C_a");
            var before = File.ReadAllText(m_Claude);
            File.WriteAllText(m_Agents, "<!-- u3d-ai-linker:start -->\nstray\n");

            var ok = ManagedFileSync.Sync(m_Claude, m_Agents, OneTool(), out var error);

            Assert.IsFalse(ok);
            StringAssert.Contains("AGENTS.md", error);
            Assert.AreEqual(before, File.ReadAllText(m_Claude));
        }
    }
}
