using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Yoji.U3DAILinker.Agents
{
    /// <summary>
    /// 托管文本文件的原子写入：先写临时文件再替换，避免写半截。
    /// ManagedBlockWriter 与 GitignoreBlockWriter 共用，保证 .u3dtmp 后缀与无 BOM UTF-8 编码单一来源；
    /// ReplaceOrMove 同时供 Operations 下 manifest/operation.json 复用瞬时替换重试与清理。
    /// </summary>
    internal static class AtomicTextFile
    {
        private const int k_WriteReplaceAttempts = 6;
        private const int k_WriteRetryDelayMs = 50;
        private const int c_HResultSharingViolation = unchecked((int)0x80070020);
        private const int c_HResultLockViolation = unchecked((int)0x80070021);
        private const int c_HResultAccessDenied = unchecked((int)0x80070005);
        private const int c_HResultUnableToRemoveReplaced = unchecked((int)0x80070497);
        private const int c_HResultUnableToMoveReplacement = unchecked((int)0x80070498);

        public static void Write(string filePath, string content)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            string tmp = filePath + ".u3dtmp";
            try
            {
                File.WriteAllText(tmp, content ?? string.Empty, new UTF8Encoding(false));
                ReplaceOrMove(tmp, filePath);
            }
            finally
            {
                SafeDelete(tmp);
            }
        }

        internal static void ReplaceOrMove(string tempPath, string targetPath)
        {
            ReplaceOrMove(tempPath, targetPath, DefaultReplaceOrMove, TryWriteInPlace, Thread.Sleep);
        }

        internal static void ReplaceOrMove(
            string tempPath,
            string targetPath,
            Action<string, string> replaceOrMove,
            Func<string, string, bool> inPlaceFallback,
            Action<int> sleep)
        {
            Exception lastError = null;
            for (var attempt = 1; attempt <= k_WriteReplaceAttempts; attempt++)
            {
                try
                {
                    replaceOrMove(tempPath, targetPath);
                    return;
                }
                catch (Exception e) when (IsTransientWriteError(e))
                {
                    lastError = e;
                    if (attempt < k_WriteReplaceAttempts && sleep != null)
                        sleep(k_WriteRetryDelayMs * attempt);
                }
            }

            if (File.Exists(targetPath) && inPlaceFallback != null && inPlaceFallback(tempPath, targetPath))
            {
                SafeDelete(tempPath);
                return;
            }

            throw new IOException("failed to replace file after retries: " + targetPath, lastError);
        }

        private static void DefaultReplaceOrMove(string tempPath, string targetPath)
        {
            // File.Replace swaps in one step, so a crash never leaves the target missing.
            if (File.Exists(targetPath)) File.Replace(tempPath, targetPath, null);
            else File.Move(tempPath, targetPath);
        }

        private static bool TryWriteInPlace(string tempPath, string targetPath)
        {
            try
            {
                var bytes = File.ReadAllBytes(tempPath);
                using (var stream = new FileStream(targetPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.SetLength(bytes.Length);
                    stream.Flush();
                }
                return true;
            }
            catch (Exception e) when (IsTransientWriteError(e))
            {
                return false;
            }
        }

        internal static bool IsTransientWriteError(Exception e)
        {
            if (e is UnauthorizedAccessException)
                return true;

            if (!(e is IOException))
                return false;

            return e.HResult == c_HResultSharingViolation ||
                   e.HResult == c_HResultLockViolation ||
                   e.HResult == c_HResultAccessDenied ||
                   e.HResult == c_HResultUnableToRemoveReplaced ||
                   e.HResult == c_HResultUnableToMoveReplacement;
        }

        internal static void SafeDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Best-effort cleanup must not mask the primary outcome.
            }
        }
    }
}
