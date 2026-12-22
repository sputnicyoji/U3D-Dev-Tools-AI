using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Yoji.U3DAILinker.Agents;

namespace Yoji.U3DAILinker.Tests.Agents
{
    public sealed class AtomicTextFileTests
    {
        private string m_Dir;

        [SetUp]
        public void SetUp()
        {
            m_Dir = Path.Combine(Path.GetTempPath(), "u3datomic_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_Dir))
                Directory.Delete(m_Dir, true);
        }

        private static IOException MakeHResultIOException(int hresult, string message)
        {
            return new IOException(message, hresult);
        }

        [Test]
        public void Write_CreatesNewFileWithoutBom_AndLeavesNoTempFile()
        {
            var target = Path.Combine(m_Dir, "nested", "sample.md");

            AtomicTextFile.Write(target, "hello utf8");

            Assert.IsTrue(File.Exists(target));
            var bytes = File.ReadAllBytes(target);
            Assert.IsFalse(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.AreEqual("hello utf8", Encoding.UTF8.GetString(bytes));
            Assert.IsFalse(File.Exists(target + ".u3dtmp"));
        }

        [Test]
        public void ReplaceOrMove_RetriesTransientUnableToRemoveReplaced_AndSucceeds()
        {
            var target = Path.Combine(m_Dir, "AGENTS.md");
            var temp = target + ".u3dtmp";
            File.WriteAllText(target, "old-content", new UTF8Encoding(false));
            File.WriteAllText(temp, "new-content", new UTF8Encoding(false));

            var attempts = 0;
            var sleeps = new List<int>();
            AtomicTextFile.ReplaceOrMove(
                temp,
                target,
                (src, dst) =>
                {
                    attempts++;
                    if (attempts < 3)
                        throw MakeHResultIOException(unchecked((int)0x80070497), "unable to remove replaced");
                    File.Replace(src, dst, null);
                },
                (_, __) => throw new AssertionException("fallback should not run when retry succeeds"),
                ms => sleeps.Add(ms));

            Assert.AreEqual(3, attempts);
            CollectionAssert.AreEqual(new[] { 50, 100 }, sleeps);
            Assert.AreEqual("new-content", File.ReadAllText(target));
            Assert.IsFalse(File.Exists(temp));
        }

        [Test]
        public void ReplaceOrMove_WhenRetriesExhausted_FallsBackInPlaceTruncatesAndDeletesTemp()
        {
            var target = Path.Combine(m_Dir, "AGENTS.md");
            var temp = target + ".u3dtmp";
            File.WriteAllText(target, new string('A', 2048), new UTF8Encoding(false));
            File.WriteAllText(temp, "short-new", new UTF8Encoding(false));

            var attempts = 0;
            var fallbackRan = false;
            AtomicTextFile.ReplaceOrMove(
                temp,
                target,
                (_, __) =>
                {
                    attempts++;
                    throw MakeHResultIOException(unchecked((int)0x80070497), "unable to remove replaced");
                },
                (src, dst) =>
                {
                    fallbackRan = true;
                    var bytes = File.ReadAllBytes(src);
                    using (var stream = new FileStream(dst, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.SetLength(bytes.Length);
                        stream.Flush();
                    }
                    return true;
                },
                _ => { });

            Assert.AreEqual(6, attempts);
            Assert.IsTrue(fallbackRan);
            Assert.AreEqual("short-new", File.ReadAllText(target));
            Assert.IsFalse(File.Exists(temp));
        }

        [Test]
        public void ReplaceOrMove_WhenRetriesAndFallbackFail_PreservesTargetAndThrowsWithInner()
        {
            var target = Path.Combine(m_Dir, "AGENTS.md");
            var temp = target + ".u3dtmp";
            File.WriteAllText(target, "original", new UTF8Encoding(false));
            File.WriteAllText(temp, "updated", new UTF8Encoding(false));

            var ex = Assert.Throws<IOException>(() =>
                AtomicTextFile.ReplaceOrMove(
                    temp,
                    target,
                    (_, __) => throw MakeHResultIOException(unchecked((int)0x80070020), "sharing violation"),
                    (_, __) => false,
                    _ => { }));

            Assert.IsNotNull(ex.InnerException);
            Assert.AreEqual(unchecked((int)0x80070020), ex.InnerException.HResult);
            Assert.AreEqual("original", File.ReadAllText(target));
        }

        [Test]
        public void Write_NonTransientError_DoesNotRetryAndCleansUpTempFile()
        {
            var target = Path.Combine(m_Dir, "AGENTS.md");
            var temp = target + ".u3dtmp";
            File.WriteAllText(temp, "pending", new UTF8Encoding(false));

            var attempts = 0;
            var sleeps = new List<int>();
            try
            {
                Assert.Throws<DirectoryNotFoundException>(() =>
                    AtomicTextFile.ReplaceOrMove(
                        temp,
                        target,
                        (_, __) =>
                        {
                            attempts++;
                            throw new DirectoryNotFoundException("missing directory");
                        },
                        (_, __) => throw new AssertionException("fallback must not run on non-transient error"),
                        ms => sleeps.Add(ms)));
            }
            finally
            {
                AtomicTextFile.SafeDelete(temp);
            }

            Assert.AreEqual(1, attempts);
            CollectionAssert.IsEmpty(sleeps);
            Assert.IsFalse(File.Exists(temp));
        }

        [Test]
        public void Write_WhileReaderHoldsReadWriteShareWithoutDelete_UpdatesAndTruncatesWithoutLeftoverTmp()
        {
            var target = Path.Combine(m_Dir, "AGENTS.md");
            File.WriteAllText(target, new string('X', 2048), new UTF8Encoding(false));

            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                AtomicTextFile.Write(target, "short-new");
            }

            Assert.AreEqual("short-new", File.ReadAllText(target));
            Assert.AreEqual(9, new FileInfo(target).Length);
            Assert.IsFalse(File.Exists(target + ".u3dtmp"));
        }
    }
}
