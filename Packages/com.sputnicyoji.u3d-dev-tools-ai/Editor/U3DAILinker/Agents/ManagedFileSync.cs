using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Yoji.U3DAILinker.Agents
{
    /// <summary>
    /// Orchestrates fragment merge + managed-block write for CLAUDE.md and AGENTS.md.
    /// Preflight (negative order, duplicate Skill names) runs for both files before any
    /// write, so a failure leaves both files untouched. A corrupt marker in either file
    /// aborts with a conflict and leaves that file byte-for-byte unchanged.
    /// </summary>
    public static class ManagedFileSync
    {
        public static bool Sync(
            string claudePath,
            string agentsPath,
            IReadOnlyList<IFragmentSource> sources,
            out string error)
        {
            var claudeMerge = FragmentMerger.Merge(sources, ManagedBlockKind.Claude);
            if (!claudeMerge.Succeeded)
            {
                error = claudeMerge.Error;
                return false;
            }

            var agentsMerge = FragmentMerger.Merge(sources, ManagedBlockKind.Agents);
            if (!agentsMerge.Succeeded)
            {
                error = agentsMerge.Error;
                return false;
            }

            var agentsWrite = ManagedBlockWriter.Write(agentsPath, agentsMerge.Body);
            if (agentsWrite.IsConflict)
            {
                error = FileName(agentsPath) + ": " + agentsWrite.Message;
                return false;
            }

            // A CLAUDE.md that imports AGENTS.md gets the block from there; its own copy would load the same rules twice.
            // AGENTS.md is written first, so the copy here is only removed once the other one exists.
            var claudeWrite = ImportsAgents(claudePath)
                ? ManagedBlockWriter.Remove(claudePath)
                : ManagedBlockWriter.Write(claudePath, claudeMerge.Body);
            if (claudeWrite.IsConflict)
            {
                error = FileName(claudePath) + ": " + claudeWrite.Message;
                return false;
            }

            error = null;
            return true;
        }

        // Claude Code imports "@path" from text but not from code. A missed import only repeats the rules, a wrong match
        // leaves Claude without any, so this does not try to parse Markdown: only whole lines above the first character
        // that can open code, HTML or a comment count, and of those none that may be indented code.
        private static readonly Regex s_CodeOrHtml = new Regex("[`<]|~~~");
        private static readonly Regex s_AgentsImport = new Regex(@"^(?!.*( {4}|\t)).*(?<!\S)@(\./)?AGENTS\.md(?!\S)", RegexOptions.Multiline);

        private static bool ImportsAgents(string path)
        {
            if (!File.Exists(path))
                return false;
            var text = File.ReadAllText(path);
            var end = s_CodeOrHtml.Match(text);
            if (end.Success)
                text = text.Substring(0, text.LastIndexOf('\n', end.Index) + 1);
            return s_AgentsImport.IsMatch(text);
        }

        private static string FileName(string path) => Path.GetFileName(path);
    }
}
