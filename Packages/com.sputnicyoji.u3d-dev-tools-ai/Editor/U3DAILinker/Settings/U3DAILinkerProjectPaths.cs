using System;
using System.IO;
using UnityEngine;

namespace Yoji.U3DAILinker.Settings
{
    internal static class U3DAILinkerProjectPaths
    {
        private static readonly StringComparison PathComparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        public static string ProjectRoot
            => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        public static string LibraryRoot
            => Path.Combine(ProjectRoot, "Library");

        public static string ResolveAgentRoot(string projectRoot, string agentRootRelativePath)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
                throw new ArgumentException("project root missing", nameof(projectRoot));
            if (U3DAILinkerSettings.IsInvalidAgentRootRelativePath(agentRootRelativePath, out var reason))
                throw new ArgumentException(reason, nameof(agentRootRelativePath));

            var normalized = string.IsNullOrWhiteSpace(agentRootRelativePath)
                ? "."
                : agentRootRelativePath.Trim();
            var full = Path.GetFullPath(Path.Combine(projectRoot, normalized))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // "/" trims to an empty string, and GetPathRoot("") throws, so it must not be evaluated first.
            if (string.IsNullOrEmpty(full) ||
                string.Equals(full, Path.GetPathRoot(full).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), PathComparison))
                throw new InvalidOperationException("AgentRootRelativePath cannot resolve to filesystem root");

            return full;
        }

        public static string ComputeRelativeSubpathOrNull(string baseDir, string childDir)
        {
            if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(childDir))
                return null;

            var normBase = NormalizeSlashes(baseDir);
            var normChild = NormalizeSlashes(childDir);
            if (string.Equals(normBase, normChild, PathComparison))
                return string.Empty;

            var prefix = normBase + "/";
            if (normChild.StartsWith(prefix, PathComparison))
                return normChild.Substring(prefix.Length);

            return null;
        }

        public static string ComputeRelativePath(string fromDir, string toDir)
        {
            if (string.IsNullOrWhiteSpace(fromDir))
                throw new ArgumentException("fromDir missing", nameof(fromDir));
            if (string.IsNullOrWhiteSpace(toDir))
                throw new ArgumentException("toDir missing", nameof(toDir));

            var normFrom = NormalizeSlashes(fromDir);
            var normTo = NormalizeSlashes(toDir);
            if (string.Equals(normFrom, normTo, PathComparison))
                return ".";

            var subpath = ComputeRelativeSubpathOrNull(normFrom, normTo);
            if (!string.IsNullOrEmpty(subpath))
                return subpath;

            var fromUri = new Uri(EnsureTrailingSlash(Path.GetFullPath(fromDir)));
            var toUri = new Uri(EnsureTrailingSlash(Path.GetFullPath(toDir)));
            var rel = Uri.UnescapeDataString(fromUri.MakeRelativeUri(toUri).ToString())
                .Replace('\\', '/')
                .TrimEnd('/');
            return string.IsNullOrEmpty(rel) ? "." : rel;
        }

        private static string NormalizeSlashes(string path)
            => Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');

        private static string EnsureTrailingSlash(string path)
            => path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
               path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? path
                : path + Path.DirectorySeparatorChar;
    }
}
