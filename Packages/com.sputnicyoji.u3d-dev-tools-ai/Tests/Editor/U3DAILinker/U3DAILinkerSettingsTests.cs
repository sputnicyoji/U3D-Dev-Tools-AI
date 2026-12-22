using System.IO;
using NUnit.Framework;
using UnityEngine;
using Yoji.U3DAILinker;
using Yoji.U3DAILinker.Settings;

namespace Yoji.U3DAILinker.Tests
{
    public sealed class U3DAILinkerSettingsTests
    {
        private static U3DAILinkerSettings NewProjectSettings()
        {
            var s = ScriptableObject.CreateInstance<U3DAILinkerSettings>();
            s.Channel = LinkerChannel.Stable;
            s.EnabledToolIds.Add("editor-debug");
            s.EnabledToolIds.Add("test-runner");
            s.DesiredVersions.Add(new DesiredVersion { ToolId = "editor-debug", Revision = "editor-debug-v1.2.0" });
            return s;
        }

        [Test]
        public void CleanProjectSettings_HasNoAbsolutePath()
        {
            var s = NewProjectSettings();
            Assert.IsFalse(s.ContainsAbsolutePath());
            Assert.IsTrue(s.Validate(out var error), error);
            Object.DestroyImmediate(s);
        }

        [Test]
        public void WindowsAbsolutePathInRevision_IsDetectedAndRejected()
        {
            var s = NewProjectSettings();
            s.DesiredVersions.Add(new DesiredVersion
            {
                ToolId = "local-hack",
                Revision = "file:C:/Example/U3D-Dev-Tools-AI/Packages/com.sputnicyoji.u3d-dev-tools-ai",
            });
            Assert.IsTrue(s.ContainsAbsolutePath());
            Assert.IsFalse(s.Validate(out var error));
            StringAssert.Contains("local-hack", error);
            Object.DestroyImmediate(s);
        }

        [Test]
        public void DriveLetterAbsolutePath_IsDetected()
        {
            var s = NewProjectSettings();
            s.DesiredVersions.Add(new DesiredVersion { ToolId = "x", Revision = @"E:\repo\pkg" });
            Assert.IsTrue(s.ContainsAbsolutePath());
            Object.DestroyImmediate(s);
        }

        [Test]
        public void UnixAbsolutePath_IsDetected()
        {
            var s = NewProjectSettings();
            s.DesiredVersions.Add(new DesiredVersion { ToolId = "x", Revision = "/home/me/repo" });
            Assert.IsTrue(s.ContainsAbsolutePath());
            Object.DestroyImmediate(s);
        }

        [Test]
        public void UserSettings_HoldsLocalRepoRoot()
        {
            var u = ScriptableObject.CreateInstance<U3DAILinkerUserSettings>();
            u.LocalRepoRoot = @"C:\Example\U3D-Dev-Tools-AI";
            Assert.AreEqual(@"C:\Example\U3D-Dev-Tools-AI", u.LocalRepoRoot);
            Object.DestroyImmediate(u);
        }

        [Test]
        public void AgentRootRelativePath_ParentRelative_IsValid()
        {
            var s = NewProjectSettings();
            s.AgentRootRelativePath = "..";
            Assert.IsFalse(s.ContainsAbsolutePath());
            Assert.IsTrue(s.Validate(out var error), error);
            Assert.IsFalse(U3DAILinkerSettings.IsInvalidAgentRootRelativePath("..", out _));
            Assert.IsFalse(U3DAILinkerSettings.IsInvalidAgentRootRelativePath("  ", out _));
            Object.DestroyImmediate(s);
        }

        [TestCase("C:/abs")]
        [TestCase(@"C:\abs")]
        [TestCase("/abs")]
        [TestCase(@"\abs")]
        [TestCase("file:../foo")]
        [TestCase("foo:bar")]
        public void AgentRootRelativePath_AbsoluteOrColon_IsRejected(string badPath)
        {
            var s = NewProjectSettings();
            s.AgentRootRelativePath = badPath;
            Assert.IsTrue(U3DAILinkerSettings.IsInvalidAgentRootRelativePath(badPath, out _));
            Assert.IsFalse(s.Validate(out var error));
            StringAssert.Contains("AgentRootRelativePath", error);
            if (!string.Equals(badPath, "foo:bar", System.StringComparison.Ordinal))
                Assert.IsTrue(s.ContainsAbsolutePath());
            Object.DestroyImmediate(s);
        }

        [Test]
        public void ResolveAgentRoot_ResolvesSubdirAndRejectsFilesystemRoot()
        {
            var tempBase = Path.Combine(Path.GetTempPath(), "u3dlinker_paths_" + System.Guid.NewGuid().ToString("N"));
            var repoDir = Path.Combine(tempBase, "repo");
            var clientDir = Path.Combine(repoDir, "client");
            var siblingDir = Path.Combine(tempBase, "agent");

            Assert.AreEqual(
                Path.GetFullPath(repoDir),
                U3DAILinkerProjectPaths.ResolveAgentRoot(clientDir, ".."));
            Assert.AreEqual(
                Path.GetFullPath(clientDir),
                U3DAILinkerProjectPaths.ResolveAgentRoot(clientDir, ""));
            Assert.AreEqual("client", U3DAILinkerProjectPaths.ComputeRelativeSubpathOrNull(repoDir, clientDir));
            Assert.AreEqual("", U3DAILinkerProjectPaths.ComputeRelativeSubpathOrNull(repoDir, repoDir));
            Assert.IsNull(U3DAILinkerProjectPaths.ComputeRelativeSubpathOrNull(siblingDir, clientDir));
            Assert.AreEqual("client", U3DAILinkerProjectPaths.ComputeRelativePath(repoDir, clientDir));
            Assert.AreEqual("../repo/client", U3DAILinkerProjectPaths.ComputeRelativePath(siblingDir, clientDir));

            var root = Path.GetPathRoot(Path.GetFullPath(clientDir));
            var rootChild = Path.Combine(root, "unity-client");
            Assert.Throws<System.InvalidOperationException>(() =>
                U3DAILinkerProjectPaths.ResolveAgentRoot(rootChild, ".."));
        }
    }
}
