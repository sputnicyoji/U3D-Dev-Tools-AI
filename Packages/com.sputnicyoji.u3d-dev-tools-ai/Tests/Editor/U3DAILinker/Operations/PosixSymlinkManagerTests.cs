using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Yoji.U3DAILinker.Operations;

namespace Yoji.U3DAILinker.Tests
{
    public sealed class PosixSymlinkManagerTests
    {
        private string m_Root;
        private FakePosixSyscalls m_Syscalls;
        private PosixSymlinkManager m_Manager;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "u3dlink_posix_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Root);
            m_Syscalls = new FakePosixSyscalls();
            m_Manager = new PosixSymlinkManager(m_Syscalls);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(m_Root))
                    Directory.Delete(m_Root, true);
            }
            catch
            {
            }
        }

        [Test]
        public void JunctionManagerFactory_SelectsWindowsOrPosixByPlatformWithoutCallingKernel32()
        {
            Assert.IsInstanceOf<WindowsJunctionManager>(
                JunctionManagerFactory.CreateForPlatform(RuntimePlatform.WindowsEditor));
            Assert.IsInstanceOf<PosixSymlinkManager>(
                JunctionManagerFactory.CreateForPlatform(RuntimePlatform.OSXEditor));
            Assert.IsInstanceOf<PosixSymlinkManager>(
                JunctionManagerFactory.CreateForPlatform(RuntimePlatform.LinuxEditor));
        }

        [Test]
        public void CreateAndGetTarget_StoresSymlinkAndResolvesTarget()
        {
            var target = Path.Combine(m_Root, "target");
            var link = Path.Combine(m_Root, "links", "skill");
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(Path.GetDirectoryName(link));

            m_Manager.Create(link, target);

            Assert.IsTrue(m_Manager.IsJunction(link));
            Assert.AreEqual(Path.GetFullPath(target), m_Manager.GetTarget(link));
        }

        [Test]
        public void GetTarget_ResolvesRelativeSymlinkAgainstLinkParent()
        {
            var linksDir = Path.Combine(m_Root, "a", "b");
            var link = Path.Combine(linksDir, "skill");
            m_Syscalls.Links[link] = "../target";

            Assert.IsTrue(m_Manager.IsJunction(link));
            Assert.AreEqual(Path.GetFullPath(Path.Combine(m_Root, "a", "target")), m_Manager.GetTarget(link));
        }

        [Test]
        public void Create_RefusesToOverwriteExistingPlainDirectoryOrFile()
        {
            var target = Path.Combine(m_Root, "target");
            Directory.CreateDirectory(target);

            var plainDir = Path.Combine(m_Root, "plain-dir");
            Directory.CreateDirectory(plainDir);
            Assert.Throws<IOException>(() => m_Manager.Create(plainDir, target));

            var plainFile = Path.Combine(m_Root, "plain-file.txt");
            File.WriteAllText(plainFile, "user");
            Assert.Throws<IOException>(() => m_Manager.Create(plainFile, target));
        }

        [Test]
        public void Delete_RemovesSymlinkAndLeavesPlainDirectoryUntouched()
        {
            var target = Path.Combine(m_Root, "target");
            Directory.CreateDirectory(target);
            var link = Path.Combine(m_Root, "symlink");
            m_Manager.Create(link, target);

            m_Manager.Delete(link);
            Assert.IsFalse(m_Manager.IsJunction(link));

            var plainDir = Path.Combine(m_Root, "plain-dir");
            Directory.CreateDirectory(plainDir);
            File.WriteAllText(Path.Combine(plainDir, "keep.txt"), "keep");
            m_Manager.Delete(plainDir);
            Assert.IsTrue(File.Exists(Path.Combine(plainDir, "keep.txt")));
        }

        [Test]
        public void AgentSyncService_WorksEndToEndWithPosixSymlinkManager()
        {
            var src = Path.Combine(m_Root, "src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "SKILL.md"), "# skill");

            var skillsRoot = Path.Combine(m_Root, ".u3d-ai-linker");
            var claudeLink = Path.Combine(m_Root, ".claude", "skills", "unity-ui-observe");
            var agentsLink = Path.Combine(m_Root, ".agents", "skills", "unity-ui-observe");

            var service = new AgentSyncService(m_Manager);
            var result = service.Sync(new AgentSyncRequest
            {
                ToolId = "unity-ui-observe",
                SourceDir = src,
                SourceRevision = "v1",
                OperationId = "op1",
                SkillsRoot = skillsRoot,
                RequiredSkillMarkers = new[] { "SKILL.md" },
                JunctionLinks = new[] { claudeLink, agentsLink },
            });

            Assert.IsTrue(result.Success, result.Message);
            var expectedTarget = Path.Combine(skillsRoot, "skills", "unity-ui-observe");
            Assert.AreEqual(Path.GetFullPath(expectedTarget), m_Manager.GetTarget(claudeLink));
            Assert.AreEqual(Path.GetFullPath(expectedTarget), m_Manager.GetTarget(agentsLink));
        }

        private sealed class FakePosixSyscalls : IPosixSyscalls
        {
            public readonly Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal);
            public int LastErrorCode { get; set; }

            public bool CreateSymbolicLink(string linkPath, string targetPath)
            {
                Links[linkPath] = targetPath;
                return true;
            }

            public string ReadSymbolicLink(string linkPath)
                => Links.TryGetValue(linkPath, out var target) ? target : null;

            public bool Unlink(string linkPath)
                => Links.Remove(linkPath);
        }
    }
}
