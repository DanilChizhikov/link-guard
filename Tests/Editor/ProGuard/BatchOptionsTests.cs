using System;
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
