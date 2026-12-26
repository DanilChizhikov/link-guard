using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace DTech.LinkGuard.Editor.ProGuard.Tests
{
    public sealed class BatchOptionsTests
    {
        [TestCase("scan")]
        [TestCase("sync")]
        [TestCase("validate")]
        [TestCase("merge")]
        [TestCase("proguard")]
        public void BatchOptions_DefaultsToPreview(string command)
        {
            BatchOptions options = BatchOptions.Parse(new[] { "-batchmode", "-linkGuardCommand", command });
            Assert.That(options.Command, Is.EqualTo(command));
            Assert.That(options.Apply, Is.False);
            Assert.That(options.Overwrite, Is.False);
        }

        [Test]
        public void BatchOptions_GenerationRequiresExplicitAssemblySelection()
        {
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "generate" }));
            BatchOptions options = BatchOptions.Parse(new[] { "-linkGuardCommand", "generate",
                "-linkGuardAssembly", "Game", "-linkGuardAssembly", "Game.Core" });
            Assert.That(options.Assemblies, Is.EqualTo(new[] { "Game", "Game.Core" }));
        }

        [Test]
        public void BatchOptions_OverwriteRequiresApplyAndValidCommand()
        {
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "sync", "-linkGuardOverwrite" }));
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "scan", "-linkGuardApply" }));
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "unknown" }));
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "sync", "-linkGuardAppl" }));
            BatchOptions options = BatchOptions.Parse(new[] { "-linkGuardCommand", "sync", "-linkGuardApply",
                "-linkGuardOverwrite", "-linkGuardScope", "Game.*", "-linkGuardIncludeExternal" });
            Assert.That(options.Apply, Is.True);
            Assert.That(options.Overwrite, Is.True);
            Assert.That(options.IncludeExternal, Is.True);
            Assert.That(options.Scopes, Is.EqualTo(new[] { "Game.*" }));
        }

        [Test]
        public void BatchOptions_RejectsMissingIrrelevantOrDuplicateOptions()
        {
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand" }));
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "merge", "-linkGuardScope", "*" }));
            Assert.Throws<ArgumentException>(() => BatchOptions.Parse(new[] { "-linkGuardCommand", "scan", "-linkGuardCommand", "merge" }));
        }

        [Test]
        public void Proguard_SettingsOnlyApplyDoesNotWriteOrRequireOverwrite()
        {
            var report = new BatchReport { changed = true, settingsChanged = true };
            Assert.That(LinkGuardBatch.NeedsOverwrite(report.fileChanged, true, false), Is.False);
            bool enabled = false;
            LinkGuardBatch.ApplyProguard(report, () => enabled = true, () => Assert.Fail("File must not be written."));
            Assert.That(enabled, Is.True);
            Assert.That(report.settingsWritten, Is.True);
            Assert.That(report.written, Is.False);
        }

        [Test]
        public void Proguard_ReportsSettingWrittenWhenFileWriteFails()
        {
            var report = new BatchReport { changed = true, fileChanged = true, settingsChanged = true };
            Assert.Throws<IOException>(() => LinkGuardBatch.ApplyProguard(report, () => true,
                () => throw new IOException("Cannot write file")));
            Assert.That(report.settingsWritten, Is.True);
            Assert.That(report.written, Is.False);
        }

        [Test]
        public void ReportOutputFailurePreservesActualAssetWrites()
        {
            var report = new BatchReport { changed = true, written = true, settingsWritten = true };
            LinkGuardBatch.WriteReport(report, new FailingWriter());
            Assert.That(report.success, Is.False);
            Assert.That(report.reportingFailed, Is.True);
            Assert.That(report.written, Is.True);
            Assert.That(report.settingsWritten, Is.True);
            StringAssert.Contains("flush failed", report.message);
            StringAssert.Contains("dispose failed", report.message);
        }

        [TestCase("generate")]
        [TestCase("unknown")]
        public void InvalidCommand_ProducesRequestedJsonFile(string command)
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "result.json");
                BatchReport report = LinkGuardBatch.ExecuteWithReport(new[]
                {
                    "-linkGuardCommand", command, "-linkGuardReport", path,
                });
                Assert.That(report.success, Is.False);
                BatchReport saved = UnityEngine.JsonUtility.FromJson<BatchReport>(File.ReadAllText(path));
                Assert.That(saved.command, Is.EqualTo(command));
                Assert.That(saved.buildTarget, Is.Not.Empty);
                Assert.That(saved.success, Is.False);
                Assert.That(saved.written, Is.False);
                Assert.That(saved.message, Is.Not.Empty);
            });
        }

        [Test]
        public void InvalidArguments_ProduceJsonButAmbiguousReportPathsAreRejected()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "result.json");
                BatchReport invalid = LinkGuardBatch.ExecuteWithReport(new[]
                {
                    "-linkGuardCommand", "-linkGuardReport", path,
                });
                Assert.That(invalid.success, Is.False);
                Assert.That(File.Exists(path), Is.True);

                string first = Path.Combine(directory, "first.json");
                string second = Path.Combine(directory, "second.json");
                BatchReport duplicate = LinkGuardBatch.ExecuteWithReport(new[]
                {
                    "-linkGuardCommand", "scan", "-linkGuardReport", first, "-linkGuardReport", second,
                });
                Assert.That(duplicate.success, Is.False);
                Assert.That(File.Exists(first), Is.False);
                Assert.That(File.Exists(second), Is.False);

                string previous = File.ReadAllText(path);
                BatchReport exists = LinkGuardBatch.ExecuteWithReport(new[]
                {
                    "-linkGuardCommand", "help", "-linkGuardReport", path,
                });
                Assert.That(exists.success, Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo(previous));
            });
        }

        [Test]
        public void BatchWrite_CreatesAndReplacesFilesWithoutLeavingTemporaryFiles()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                var report = new BatchReport { outputPath = path, content = "first" };
                LinkGuardBatch.WriteFile(report, null, () => { });
                Assert.That(report.written, Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo("first"));

                report.content = "replacement";
                report.written = false;
                LinkGuardBatch.WriteFile(report, LinkGuardBatch.ReadSnapshot(path), () => { });
                Assert.That(report.written, Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo("replacement"));
                Assert.That(Directory.GetFileSystemEntries(directory), Is.EqualTo(new[] { path }));
            });
        }

        [Test]
        public void BatchWrite_ReadOnlyTargetIsNotChanged()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                File.WriteAllText(path, "original");
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                try
                {
                    var report = new BatchReport { outputPath = path, content = "generated" };
                    Assert.Throws<IOException>(() => LinkGuardBatch.WriteFile(report,
                        LinkGuardBatch.ReadSnapshot(path), () => { }));
                    Assert.That(report.written, Is.False);
                    Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
                    Assert.That(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly), Is.True);
                    Assert.That(Directory.GetFileSystemEntries(directory), Is.EqualTo(new[] { path }));
                }
                finally
                {
                    File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                }
            });
        }

#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
        [Test]
        public void BatchWrite_RestrictiveModeIsPreservedDuringStagingAndReplacement()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                File.WriteAllText(path, "original");
                const uint ownerReadWrite = 0x180; // 0600
                Assert.That(SetTestMode(path, ownerReadWrite), Is.Zero);
                var report = new BatchReport { outputPath = path, content = "generated" };

                int checks = 0;
                LinkGuardBatch.WriteFile(report, LinkGuardBatch.ReadSnapshot(path), () =>
                {
                    if (++checks != 3)
                        return;
                    string staged = Directory.GetFiles(directory, ".linkguard-*.tmp", SearchOption.AllDirectories)
                        .Single();
                    string stagingDirectory = Path.GetDirectoryName(staged);
                    Assert.That(stagingDirectory, Is.Not.EqualTo(directory));
                    Assert.That(BatchFilePermissions.ReadUnixMode(stagingDirectory) & 0xFFF, Is.EqualTo(0x1C0));
                    Assert.That(BatchFilePermissions.ReadUnixMode(staged) & 0xFFF, Is.EqualTo(ownerReadWrite));
                    Assert.That(File.ReadAllText(staged), Is.EqualTo("generated"));
                });
                Assert.That(report.written, Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo("generated"));
                Assert.That(BatchFilePermissions.ReadUnixMode(path) & 0xFFF, Is.EqualTo(ownerReadWrite));
            });
        }

        [Test]
        public void BatchWrite_ConcurrentPermissionChangeRefusesReplacement()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                File.WriteAllText(path, "original");
                const uint ownerReadWrite = 0x180; // 0600
                const uint groupRead = 0x1A0; // 0640
                Assert.That(SetTestMode(path, ownerReadWrite), Is.Zero);
                var report = new BatchReport { outputPath = path, content = "generated" };

                int checks = 0;
                Assert.Throws<IOException>(() => LinkGuardBatch.WriteFile(report,
                    LinkGuardBatch.ReadSnapshot(path), () =>
                    {
                        if (++checks == 3)
                            Assert.That(SetTestMode(path, groupRead), Is.Zero);
                    }));
                Assert.That(report.written, Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
                Assert.That(BatchFilePermissions.ReadUnixMode(path) & 0xFFF, Is.EqualTo(groupRead));
                Assert.That(Directory.GetFileSystemEntries(directory), Is.EqualTo(new[] { path }));
            });
        }

        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        private static extern int SetTestMode(string path, uint mode);
#endif

        [Test]
        public void ExclusiveMove_ExistingTargetIsNotOverwritten()
        {
            WithTemporaryDirectory(directory =>
            {
                string source = Path.Combine(directory, "pending");
                string target = Path.Combine(directory, "target");
                File.WriteAllText(source, "generated");
                File.WriteAllText(target, "competitor");

                Assert.Throws<IOException>(() => BatchFileCommit.MoveNew(source, target));
                Assert.That(File.ReadAllText(source), Is.EqualTo("generated"));
                Assert.That(File.ReadAllText(target), Is.EqualTo("competitor"));
            });
        }

        [Test]
        public void AtomicReplace_RetainsTheActualReplacedContents()
        {
            WithTemporaryDirectory(directory =>
            {
                string source = Path.Combine(directory, "pending");
                string target = Path.Combine(directory, "target");
                File.WriteAllText(source, "generated");
                File.WriteAllText(target, "competitor");

                string recovery = BatchFileCommit.Replace(source, target);
                Assert.That(File.ReadAllText(target), Is.EqualTo("generated"));
                Assert.That(File.ReadAllText(recovery), Is.EqualTo("competitor"));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BatchWrite_ConcurrentTargetChangeDoesNotOverwriteFile(bool exists)
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                if (exists)
                    File.WriteAllText(path, "original");
                byte[] original = LinkGuardBatch.ReadSnapshot(path);
                var report = new BatchReport { outputPath = path, content = "generated" };

                int checks = 0;
                Assert.Throws<IOException>(() => LinkGuardBatch.WriteFile(report, original, () =>
                {
                    if (++checks == 3)
                        File.WriteAllText(path, "concurrent change");
                }));
                Assert.That(report.written, Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo("concurrent change"));
                Assert.That(Directory.GetFileSystemEntries(directory), Is.EqualTo(new[] { path }));
            });
        }

        [Test]
        public void BatchWrite_FailureBeforeCommitPreservesOriginal()
        {
            WithTemporaryDirectory(directory =>
            {
                string path = Path.Combine(directory, "link.xml");
                File.WriteAllText(path, "original");
                var report = new BatchReport { outputPath = path, content = "generated" };

                int checks = 0;
                Assert.Throws<IOException>(() => LinkGuardBatch.WriteFile(report,
                    LinkGuardBatch.ReadSnapshot(path), () =>
                    {
                        if (++checks == 3)
                            throw new IOException("Commit failed.");
                    }));
                Assert.That(report.written, Is.False);
                Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
                Assert.That(Directory.GetFileSystemEntries(directory), Is.EqualTo(new[] { path }));
            });
        }

        [Test]
        public void Proguard_ImportFailurePreservesFileWriteStatus()
        {
            WithTemporaryDirectory(directory =>
            {
                var report = new BatchReport
                {
                    outputPath = Path.Combine(directory, "proguard-user.txt"),
                    content = "rules",
                    fileChanged = true,
                    settingsChanged = true,
                };
                Assert.Throws<IOException>(() => LinkGuardBatch.ApplyProguard(report, () => true, () =>
                {
                    LinkGuardBatch.WriteFile(report, null, () => { });
                    throw new IOException("Asset import failed.");
                }));
                Assert.That(report.settingsWritten, Is.True);
                Assert.That(report.written, Is.True);
                Assert.That(File.ReadAllText(report.outputPath), Is.EqualTo("rules"));
            });
        }

        private static void WithTemporaryDirectory(Action<string> action)
        {
            string directory = Path.Combine(Path.GetTempPath(), $"linkguard-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                action(directory);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private sealed class FailingWriter : StringWriter
        {
            public override void Flush() => throw new IOException("flush failed");
            protected override void Dispose(bool disposing) => throw new IOException("dispose failed");
        }

        [Test]
        public void BatchReport_EmitsVersionedJsonForInvalidCommand()
        {
            BatchReport report = LinkGuardBatch.Execute(new[] { "-linkGuardCommand", "unknown" });
            Assert.That(report.success, Is.False);
            Assert.That(report.written, Is.False);
            string json = UnityEngine.JsonUtility.ToJson(report);
            StringAssert.Contains("\"schemaVersion\":1", json);
            StringAssert.Contains("\"success\":false", json);
        }
    }
}
