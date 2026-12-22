using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Yoji.U3DAILinker.Operations
{
    /// POSIX 符号链接系统调用抽象，便于在 Windows / EditMode 下用 fake 完整测通 macOS/Linux 语义。
    internal interface IPosixSyscalls
    {
        bool CreateSymbolicLink(string linkPath, string targetPath);
        string ReadSymbolicLink(string linkPath);
        bool Unlink(string linkPath);
        int LastErrorCode { get; }
    }

    /// IJunctionManager 的平台选择工厂：Windows 走 NTFS Junction，macOS / Linux 走 POSIX 符号链接，
    /// 避免在非 Windows Editor 下 P/Invoke kernel32.dll 抛 DllNotFoundException。
    internal static class JunctionManagerFactory
    {
        public static IJunctionManager CreateDefault()
            => CreateForPlatform(Application.platform);

        internal static IJunctionManager CreateForPlatform(RuntimePlatform platform)
        {
            if (platform == RuntimePlatform.WindowsEditor || platform == RuntimePlatform.WindowsPlayer)
                return new WindowsJunctionManager();
            return new PosixSymlinkManager(
                platform == RuntimePlatform.OSXEditor || platform == RuntimePlatform.OSXPlayer);
        }
    }

    /// macOS / Linux POSIX 符号链接实现。仅在非 Windows 宿主下调用 libc / libSystem.dylib，
    /// 兼容 Unity 2022.3 (.NET Standard 2.1) 与 Unity 6000.3。
    internal sealed class PosixSymlinkManager : IJunctionManager
    {
        private readonly IPosixSyscalls m_Syscalls;

        public PosixSymlinkManager(bool isMacOs)
            : this(isMacOs ? (IPosixSyscalls)new MacOsPosixSyscalls() : new LinuxPosixSyscalls())
        {
        }

        internal PosixSymlinkManager(IPosixSyscalls syscalls)
        {
            m_Syscalls = syscalls ?? throw new ArgumentNullException(nameof(syscalls));
        }

        public bool IsJunction(string linkPath)
        {
            if (string.IsNullOrEmpty(linkPath))
                return false;
            return m_Syscalls.ReadSymbolicLink(linkPath) != null;
        }

        public string GetTarget(string linkPath)
        {
            if (string.IsNullOrEmpty(linkPath))
                return null;
            var target = m_Syscalls.ReadSymbolicLink(linkPath);
            if (string.IsNullOrEmpty(target))
                return null;
            if (Path.IsPathRooted(target))
                return target;
            var linkParent = Path.GetDirectoryName(Path.GetFullPath(linkPath)) ?? "/";
            return Path.GetFullPath(Path.Combine(linkParent, target));
        }

        public void Create(string linkPath, string targetDir)
        {
            if (linkPath == null)
                throw new ArgumentNullException(nameof(linkPath));
            if (targetDir == null)
                throw new ArgumentNullException(nameof(targetDir));
            if (!Directory.Exists(targetDir))
                throw new DirectoryNotFoundException("symlink target missing: " + targetDir);
            if (IsJunction(linkPath) || Directory.Exists(linkPath) || File.Exists(linkPath))
                throw new IOException("refusing to overwrite existing path: " + linkPath);

            var fullTarget = Path.GetFullPath(targetDir);
            if (!m_Syscalls.CreateSymbolicLink(linkPath, fullTarget))
                throw new IOException("symlink failed (" + linkPath + " -> " + fullTarget + "): errno " + m_Syscalls.LastErrorCode);
        }

        public void Delete(string linkPath)
        {
            if (!IsJunction(linkPath))
                return;
            if (!m_Syscalls.Unlink(linkPath))
                throw new IOException("unlink failed (" + linkPath + "): errno " + m_Syscalls.LastErrorCode);
        }

        internal static byte[] ToNullTerminatedUtf8(string value)
        {
            var utf8 = Encoding.UTF8.GetBytes(value);
            var buffer = new byte[utf8.Length + 1];
            Buffer.BlockCopy(utf8, 0, buffer, 0, utf8.Length);
            return buffer;
        }

        private sealed class MacOsPosixSyscalls : IPosixSyscalls
        {
            [DllImport("libSystem.dylib", EntryPoint = "symlink", SetLastError = true)]
            private static extern int NativeSymlink(byte[] target, byte[] linkPath);

            [DllImport("libSystem.dylib", EntryPoint = "readlink", SetLastError = true)]
            private static extern IntPtr NativeReadLink(byte[] path, byte[] buffer, UIntPtr bufSize);

            [DllImport("libSystem.dylib", EntryPoint = "unlink", SetLastError = true)]
            private static extern int NativeUnlink(byte[] path);

            public int LastErrorCode => Marshal.GetLastWin32Error();

            public bool CreateSymbolicLink(string linkPath, string targetPath)
                => NativeSymlink(ToNullTerminatedUtf8(targetPath), ToNullTerminatedUtf8(linkPath)) == 0;

            public string ReadSymbolicLink(string linkPath)
            {
                var buffer = new byte[4096];
                var count = NativeReadLink(ToNullTerminatedUtf8(linkPath), buffer, (UIntPtr)buffer.Length).ToInt64();
                if (count <= 0)
                    return null;
                return Encoding.UTF8.GetString(buffer, 0, (int)Math.Min(count, buffer.Length));
            }

            public bool Unlink(string linkPath)
                => NativeUnlink(ToNullTerminatedUtf8(linkPath)) == 0;
        }

        private sealed class LinuxPosixSyscalls : IPosixSyscalls
        {
            [DllImport("libc", EntryPoint = "symlink", SetLastError = true)]
            private static extern int NativeSymlink(byte[] target, byte[] linkPath);

            [DllImport("libc", EntryPoint = "readlink", SetLastError = true)]
            private static extern IntPtr NativeReadLink(byte[] path, byte[] buffer, UIntPtr bufSize);

            [DllImport("libc", EntryPoint = "unlink", SetLastError = true)]
            private static extern int NativeUnlink(byte[] path);

            public int LastErrorCode => Marshal.GetLastWin32Error();

            public bool CreateSymbolicLink(string linkPath, string targetPath)
                => NativeSymlink(ToNullTerminatedUtf8(targetPath), ToNullTerminatedUtf8(linkPath)) == 0;

            public string ReadSymbolicLink(string linkPath)
            {
                var buffer = new byte[4096];
                var count = NativeReadLink(ToNullTerminatedUtf8(linkPath), buffer, (UIntPtr)buffer.Length).ToInt64();
                if (count <= 0)
                    return null;
                return Encoding.UTF8.GetString(buffer, 0, (int)Math.Min(count, buffer.Length));
            }

            public bool Unlink(string linkPath)
                => NativeUnlink(ToNullTerminatedUtf8(linkPath)) == 0;
        }
    }
}
