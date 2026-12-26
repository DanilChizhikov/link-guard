using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTech.LinkGuard.Editor.ProGuard;
using UnityEditor;
using UnityEngine;

namespace DTech.LinkGuard.Editor
{
    /// <summary>Non-interactive, provider-neutral entry point for agent and CI automation.</summary>
    public static class LinkGuardBatch
    {
        internal const string ReportPrefix = "LINKGUARD_REPORT ";

        public static void Run()
        {
            if (!Application.isBatchMode)
            {
                Debug.LogError("LinkGuardBatch.Run requires Unity -batchmode.");
                return;
            }

            BatchReport report;
            StreamWriter writer = null;
            try
            {
                string[] arguments = Environment.GetCommandLineArgs();
                BatchOptions options = BatchOptions.Parse(arguments);
                // Reserve a new report file before changing any asset, if requested.
                if (options.ReportPath != null)
                {
                    writer = OpenReport(options.ReportPath);
                }

                report = Execute(arguments);
            }
            catch (Exception exception)
            {
                report = new BatchReport { success = false, message = exception.Message };
            }

            if (writer != null)
            {
                WriteReport(report, writer);
            }

            Debug.Log(ReportPrefix + JsonUtility.ToJson(report));
            EditorApplication.Exit(report.success ? 0 : 1);
        }

        private static StreamWriter OpenReport(string path)
        {
            FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write);
            try
            {
                return new StreamWriter(stream);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        internal static void WriteReport(BatchReport report, TextWriter writer)
        {
            try
            {
                writer.WriteLine(JsonUtility.ToJson(report));
                writer.Flush();
            }
            catch (Exception exception)
            {
                MarkReportingFailure(report, exception);
            }
            finally
            {
                try
                {
                    writer.Dispose();
                }
                catch (Exception exception)
                {
                    MarkReportingFailure(report, exception);
                }
            }
        }

        private static void MarkReportingFailure(BatchReport report, Exception exception)
        {
            report.success = false;
            report.reportingFailed = true;
            report.message = (string.IsNullOrEmpty(report.message) ? string.Empty : report.message + " ") +
                "JSON report output failed: " + exception.Message;
        }

        internal static BatchReport Execute(string[] arguments)
        {
            BatchReport report = new() { buildTarget = EditorUserBuildSettings.activeBuildTarget.ToString() };
            try
            {
                BatchOptions options = BatchOptions.Parse(arguments);
                report.command = options.Command;
                report.preview = !options.Apply;

                switch (options.Command)
                {
                    case "help":
                        report.message = "Commands: scan, generate, merge, validate, sync, proguard. " +
                            "Preview is default. Use -linkGuardReport <new.json> for file output. Apply requires -linkGuardApply and overwrite additionally requires -linkGuardOverwrite.";
                        break;
                    case "scan":
                        report.assemblies = AssemblyScanner.Scan().Select(ToReport).ToArray();
                        break;
                    case "generate":
                        Generate(options, report);
                        break;
                    case "merge":
                        Merge(report);
                        break;
                    case "validate":
                        Validate(report);
                        break;
                    case "sync":
                        Sync(options, report);
                        break;
                    case "proguard":
                        Proguard(report);
                        break;
                }

                if (options.Apply && report.success && report.changed)
                {
                    Write(options, report);
                }
            }
            catch (Exception exception)
            {
                report.success = false;
                report.message = exception.Message;
            }

            return report;
        }

        private static BatchAssembly ToReport(AssemblyEntry assembly) => new()
        {
            name = assembly.Name,
            source = assembly.Source.ToString(),
            origin = assembly.OriginPath,
            disabledByDefine = assembly.IsDisabledByDefine,
            types = assembly.Types.Select(type => type.LinkerFullname).ToArray(),
        };

        private static void Generate(BatchOptions options, BatchReport report)
        {
            List<AssemblyEntry> entries = AssemblyScanner.Scan();
            var requested = new HashSet<string>(options.Assemblies, StringComparer.Ordinal);
            var selected = entries.Where(entry => requested.Contains(entry.Name)).ToList();
            if (selected.Count != requested.Count || !requested.SetEquals(selected.Select(entry => entry.Name)))
            {
                throw new InvalidOperationException("Unknown or ambiguous assembly name. Use scan first.");
            }

            foreach (AssemblyEntry entry in selected)
            {
                entry.SelectAll(true);
            }

            report.assemblies = selected.Select(ToReport).ToArray();
            Preview(report, LinkXmlWriter.DefaultPath, LinkXmlBuilder.Build(selected));
        }

        private static void Merge(BatchReport report)
        {
            IReadOnlyList<string> files = LinkXmlMergeScanner.FindLinkXmlFiles();
            LinkXmlMergeResult merged = LinkXmlMerger.Merge(files);
            report.details = merged.SkippedFiles.Select(file => file.Path + ": " + file.Reason).ToArray();
            if (merged.SkippedFiles.Count > 0)
            {
                throw new InvalidOperationException("At least one link.xml could not be merged. Nothing written.");
            }

            if (merged.FilesMerged == 0)
            {
                report.message = "No link.xml files found.";
                return;
            }

            Preview(report, LinkXmlWriter.DefaultPath, merged.Xml);
        }

        private static void Validate(BatchReport report)
        {
            LinkXmlValidationReport result = LinkXmlValidator.Validate(apply: false);
            report.success = result.Success;
            report.message = result.FailureReason;
            report.outputPath = result.OutputPath;
            report.content = result.Xml;
            report.changed = report.fileChanged = result.Changed;
            report.details = result.RemovedAssemblies.Select(name => "removed assembly: " + name)
                .Concat(result.RemovedTypes.SelectMany(group =>
                    group.TypeNames.Select(type => "removed type: " + group.AssemblyName + " -> " + type)))
                .Concat(result.KeptIgnoreIfMissing.Select(name => "kept ignoreIfMissing: " + name))
                .Concat(result.KeptUnknown.Select(entry => "kept unknown: " + entry.AssemblyName + " -> " + entry.TypeName + ": " + entry.Reason))
                .ToArray();
            if (result.Success && !result.FileExisted)
                report.message = "No link.xml exists; generate or merge first.";
        }

        private static void Sync(BatchOptions options, BatchReport report)
        {
            LinkXmlSyncReport result = LinkXmlSync.Sync(options.Scopes, apply: false,
                includeExternalAssemblies: options.IncludeExternal);
            report.success = result.Success;
            report.message = result.FailureReason;
            report.outputPath = result.OutputPath;
            report.content = result.Xml;
            report.changed = report.fileChanged = result.Changed;
            report.details = result.AddedAssemblies.Select(name => "added assembly: " + name)
                .Concat(result.AddedNamespaces.SelectMany(group =>
                    group.Names.Select(name => "added namespace: " + group.AssemblyName + " -> " + name)))
                .Concat(result.AddedTypes.SelectMany(group =>
                    group.Names.Select(name => "added type: " + group.AssemblyName + " -> " + name)))
                .Concat(result.SkippedAssemblies.Select(name => "skipped narrow assembly: " + name)).ToArray();
            if (result.Success && !result.FileExisted)
                report.message = "No link.xml exists; generate or merge first.";
        }

        private static void Proguard(BatchReport report)
        {
            if (!ProGuardBuildSettings.IsAndroidTarget())
            {
                throw new InvalidOperationException("ProGuard requires active Android build target (-buildTarget Android).");
            }

            List<AndroidArtifactEntry> entries = AndroidArtifactScanner.Scan();
            foreach (AndroidArtifactEntry entry in entries)
            {
                entry.SelectAll(true);
            }

            const string basePath = "ProjectSettings/LinkGuardProGuardBaseRules.txt";
            string baseRules = File.Exists(basePath) ? File.ReadAllText(basePath) : string.Empty;
            Preview(report, ProGuardWriter.DefaultPath, ProGuardRulesBuilder.Build(entries, baseRules));
            if (!ProGuardBuildSettings.TryGetCustomProguardFileEnabled(out bool enabled))
            {
                throw new InvalidOperationException("Could not verify Custom ProGuard File setting.");
            }

            report.settingsChanged = !enabled;
            report.changed = report.fileChanged || report.settingsChanged;
        }

        private static void Preview(BatchReport report, string path, string content)
        {
            report.outputPath = path;
            report.content = content;
            report.changed = report.fileChanged = !File.Exists(path) || File.ReadAllText(path) != content;
        }

        private static void Write(BatchOptions options, BatchReport report)
        {
            if (report.outputPath != LinkXmlWriter.DefaultPath && report.outputPath != ProGuardWriter.DefaultPath)
                throw new InvalidOperationException("Unsupported output path.");

            if (NeedsOverwrite(report.fileChanged, File.Exists(report.outputPath), options.Overwrite))
                throw new InvalidOperationException("Target exists. Review preview, then use -linkGuardOverwrite with -linkGuardApply.");

            EnsureNoSymlink(report.outputPath);
            EnsureNoSymlink(report.outputPath + ".meta");
            if (report.outputPath == ProGuardWriter.DefaultPath)
            {
                EnsureNoSymlink(ProGuardBuildSettings.ProjectSettingsAssetPath);
                ApplyProguard(report, ProGuardBuildSettings.EnableCustomProguardFile, () =>
                {
                    // Absolute path prevents the existing writer toggling Player Settings a second time.
                    if (!ProGuardWriter.Write(report.content, Path.GetFullPath(report.outputPath)))
                        throw new InvalidOperationException("Could not write ProGuard rules.");
                });
            }
            else
            {
                LinkXmlWriter.Write(report.content, report.outputPath);
                report.written = true;
            }
        }

        internal static bool NeedsOverwrite(bool fileChanged, bool fileExists, bool overwrite)
        {
            return fileChanged && fileExists && !overwrite;
        }

        internal static void ApplyProguard(BatchReport report, Func<bool> enableSetting, Action writeFile)
        {
            if (report.settingsChanged)
            {
                if (!enableSetting())
                    throw new InvalidOperationException("Could not enable Custom ProGuard File.");

                report.settingsWritten = true;
            }

            if (report.fileChanged)
            {
                writeFile();
                report.written = true;
            }
        }

        private static void EnsureNoSymlink(string relativePath)
        {
            // Call only for fixed package destinations and the associated settings asset.
            string path = Directory.GetCurrentDirectory();
            foreach (string segment in relativePath.Split('/'))
            {
                path = Path.Combine(path, segment);
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Refusing to write through a linked path.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
    }
}
