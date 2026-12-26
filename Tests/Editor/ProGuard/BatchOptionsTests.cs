using System;
using System.IO;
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
