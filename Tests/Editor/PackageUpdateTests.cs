using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DTech.LinkGuard.Editor.Update;
using NUnit.Framework;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.UIElements;

namespace DTech.LinkGuard.Editor.Tests
{
    public sealed class PackageUpdateTests
    {
        [TestCase("v1.2.3")]
        [TestCase("1.2.3")]
        [TestCase("V1.2.3")]
        public void VersionTags_ParsesStableVersion(string reference)
        {
            Assert.That(VersionTags.Parse(reference), Is.EqualTo(new Version(1, 2, 3)));
        }

        [TestCase("1.2")]
        [TestCase("1.2.3.4")]
        [TestCase("v1.2.3-preview.1")]
        [TestCase("01.2.3")]
        [TestCase("not a version")]
        [TestCase("")]
        [TestCase(null)]
        public void VersionTags_RejectsUnsupportedVersions(string reference)
        {
            Assert.That(VersionTags.Parse(reference), Is.Null);
        }

        [Test]
        public async Task GitReleaseFeed_SelectsHighestPublishedStableVersionAndLiteralTag()
        {
            GitHubRelease[] releases =
            {
                new() { tag_name = "v1.9.0" },
                new() { tag_name = "1.10.0" },
                new() { tag_name = "v2.0.0", draft = true },
                new() { tag_name = "v3.0.0", prerelease = true },
                new() { tag_name = "v4.0.0-preview.1" },
                null,
            };

            UpdateTarget result = await SelectCompatible(releases);

            Assert.That(result.Version, Is.EqualTo(new Version(1, 10, 0)));
            Assert.That(result.Reference, Is.EqualTo("1.10.0"));
        }

        [Test]
        public async Task GitReleaseFeed_PrefersCanonicalVTagWhenBothVersionsExist()
        {
            GitHubRelease[] releases =
            {
                new() { tag_name = "v2.0.0" },
                new() { tag_name = "2.0.0" },
            };

            Assert.That((await SelectCompatible(releases)).Reference, Is.EqualTo("v2.0.0"));
        }

        [Test]
        public async Task GitReleaseFeed_RejectsNonStableOnlyFeed()
        {
            GitHubRelease[] releases = { new() { tag_name = "beta" }, new() { tag_name = "v2.0.0", draft = true } };
            Assert.That(await SelectCompatible(releases), Is.Null);
        }

        [TestCase("1.2.3-preview.1", true, true)]
        [TestCase("1.2.3-rc.1+build.7", true, true)]
        [TestCase("1.2.3+build.7", false, false)]
        [TestCase("1.2.3", false, false)]
        public void VersionTags_StableTargetComparesAgainstInstalledSemVer(string value, bool prerelease, bool newer)
        {
            Assert.That(VersionTags.TryParseInstalled(value, out Version version, out bool isPrerelease), Is.True);
            Assert.That(version, Is.EqualTo(new Version(1, 2, 3)));
            Assert.That(isPrerelease, Is.EqualTo(prerelease));
            Assert.That(VersionTags.IsNewer(new Version(1, 2, 3), version, isPrerelease), Is.EqualTo(newer));
            Assert.That(VersionTags.IsNewer(new Version(1, 2, 4), version, isPrerelease), Is.True);
            Assert.That(VersionTags.IsNewer(new Version(1, 2, 2), version, isPrerelease), Is.False);
        }

        [TestCase("1.2.3-01")]
        [TestCase("1.2.3-preview.01")]
        [TestCase("1.2.3+")]
        [TestCase("01.2.3")]
        [TestCase("v1.2.3-preview.1")]
        [TestCase("1.2.3-preview..1")]
        public void VersionTags_RejectsInvalidInstalledSemVer(string value)
        {
            Assert.That(VersionTags.TryParseInstalled(value, out _, out _), Is.False);
        }

        [TestCase("2022.3", null, "6000.0.71f1", true)]
        [TestCase("6000.0", null, "2022.3.62f2", false)]
        [TestCase("6000.0", "72f1", "6000.0.71f1", false)]
        [TestCase("6000.0", "71f2", "6000.0.71f1", false)]
        [TestCase("6000.0", "71b4", "6000.0.71f1", true)]
        [TestCase("6000.0", "71f1", "6000.0.71b9", false)]
        [TestCase("6000.0", "71p1", "6000.0.71f2", false)]
        [TestCase("6000.0", "71f1", "6000.0.71p1", true)]
        [TestCase(null, null, "2022.3.62f2", true)]
        public void PackageCompatibility_RespectsEditorAndRelease(string unity, string release, string editor, bool expected)
        {
            var target = new UpdateTarget(new Version(1, 2, 3), "v1.2.3");
            Assert.That(PackageCompatibility.IsCompatible(Manifest(target.Reference, unity, release), target, editor),
                Is.EqualTo(expected));
        }

        [TestCase(@"{}")]
        [TestCase(@"{""name"":""com.dtech.other"",""version"":""1.2.3""}")]
        [TestCase(@"{""name"":""com.dtech.link-guard"",""version"":""1.2.4""}")]
        [TestCase(@"{""name"":""com.dtech.link-guard"",""version"":""1.2.3"",""unity"":6000}")]
        [TestCase(@"{""name"":""com.dtech.link-guard"",""version"":""1.2.3"",""unity"":null}")]
        [TestCase(@"{""name"":""com.dtech.link-guard"",""version"":""1.2.3"",""unity"":""6000.0.1""}")]
        [TestCase(@"{""name"":""com.dtech.link-guard"",""version"":""1.2.3"",""unity"":""6000.0"",""unityRelease"":""71x1""}")]
        public void PackageCompatibility_FailsClosedOnInvalidMetadata(string json)
        {
            var target = new UpdateTarget(new Version(1, 2, 3), "v1.2.3");
            Assert.Throws<InvalidOperationException>(() => PackageCompatibility.IsCompatible(json, target, "6000.0.71f1"));
        }

        [Test]
        public async Task GitReleaseFeed_SkipsIncompatibleHighestAtExactManifestPath()
        {
            GitHubRelease[] releases = { new() { tag_name = "v1.2.0" }, new() { tag_name = "v2.0.0" } };
            var requested = new List<string>();
            UpdateTarget target = await GitReleaseFeed.SelectLatestCompatibleAsync(releases, "Packages/Examples/package.json",
                "2022.3.62f2", (path, tag, _) =>
                {
                    requested.Add($"{path}@{tag}");
                    return Task.FromResult(Manifest(tag, tag == "v2.0.0" ? "6000.0" : "2022.3"));
                }, CancellationToken.None);

            Assert.That(target.Reference, Is.EqualTo("v1.2.0"));
            Assert.That(requested, Is.EqualTo(new[] { "Packages/Examples/package.json@v2.0.0", "Packages/Examples/package.json@v1.2.0" }));
        }

        [Test]
        public async Task GitReleaseFeed_FailsClosedOnMetadataErrorThenRetries()
        {
            GitHubRelease[] releases = { new() { tag_name = "v2.0.0" }, new() { tag_name = "v1.2.0" } };
            var requested = new List<string>();
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await GitReleaseFeed.SelectLatestCompatibleAsync(releases, "package.json", "2022.3.62f2",
                    (_, tag, _) =>
                    {
                        requested.Add(tag);
                        throw new InvalidOperationException("Manifest unavailable");
                    }, CancellationToken.None));

            Assert.That(requested, Is.EqualTo(new[] { "v2.0.0" }));
            Assert.That((await SelectCompatible(releases)).Reference, Is.EqualTo("v2.0.0"));
        }

        [TestCase("https://github.com/DanilChizhikov/link-guard.git?path=/Packages/LinkGuard", "Packages/LinkGuard/package.json")]
        [TestCase("https://github.com/DanilChizhikov/link-guard.git?path=/Packages/My%20Package", "Packages/My%20Package/package.json")]
        [TestCase("git@github.com:DanilChizhikov/link-guard.git?path=/Packages/LinkGuard", "Packages/LinkGuard/package.json")]
        [TestCase("ssh://git@github.com/DanilChizhikov/link-guard.git?path=/Packages/LinkGuard", "Packages/LinkGuard/package.json")]
        public void InstalledPackage_UsesSameSubdirectoryForMetadataAndInstallation(string url, string expected)
        {
            Assert.That(InstalledPackage.TryGetPackageManifestPath(url, out string path), Is.True);
            Assert.That(path, Is.EqualTo(expected));
            var package = new InstalledPackage(InstalledPackage.PackageName, new Version(1, 0, 0), PackageSource.Git, url);
            Assert.That(package.InstallIdentifier(new UpdateTarget(new Version(2, 0, 0), "v2.0.0")),
                Is.EqualTo(url + "#v2.0.0"));
        }

        private static Task<UpdateTarget> SelectCompatible(GitHubRelease[] releases)
        {
            return GitReleaseFeed.SelectLatestCompatibleAsync(releases, "package.json", "6000.0.71f1",
                (_, tag, _) => Task.FromResult(Manifest(tag)), CancellationToken.None);
        }

        private static string Manifest(string tag, string unity = null, string release = null)
        {
            string json = $@"{{""name"":""{InstalledPackage.PackageName}"",""version"":""{VersionTags.Parse(tag)}""";
            if (unity != null)
            {
                json += $@",""unity"":""{unity}""";
            }

            if (release != null)
            {
                json += $@",""unityRelease"":""{release}""";
            }

            return json + "}";
        }

        [TestCase("https://github.com/DanilChizhikov/link-guard.git")]
        [TestCase("git+https://github.com/DanilChizhikov/link-guard.git")]
        [TestCase("git@github.com:DanilChizhikov/link-guard.git")]
        [TestCase("ssh://git@github.com/DanilChizhikov/link-guard.git")]
        public void InstalledPackage_PreservesOfficialGitUrlAndTag(string url)
        {
            string id = $"com.dtech.link-guard@{url}#v1.0.0";
            string gitUrl = InstalledPackage.GitUrlFromPackageId(id);
            var package = new InstalledPackage("com.dtech.link-guard", new Version(1, 0, 0), PackageSource.Git, gitUrl);

            Assert.That(package.CanUpdate, Is.True);
            Assert.That(package.InstallIdentifier(new UpdateTarget(new Version(2, 0, 0), "2.0.0")),
                Is.EqualTo($"{url}#2.0.0"));
        }

        [TestCase("https://github.com/OtherUser/link-guard.git")]
        [TestCase("https://github.com/DanilChizhikov/OtherPackage.git")]
        [TestCase("https://github.com.example.org/DanilChizhikov/link-guard.git")]
        [TestCase("https://token@github.com/DanilChizhikov/link-guard.git")]
        [TestCase("https://github.com/DanilChizhikov/link-guard.git?path=/OtherPackage/../")]
        [TestCase("https://github.com/DanilChizhikov/link-guard.git?path=/OtherPackage&extra=1")]
        [TestCase("file:///tmp/Link Guard")]
        [TestCase("")]
        public void InstalledPackage_DoesNotUpdateUnrelatedSource(string url)
        {
            var package = new InstalledPackage("com.dtech.link-guard", new Version(1, 0, 0), PackageSource.Git, url);
            Assert.That(package.CanUpdate, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                package.InstallIdentifier(new UpdateTarget(new Version(2, 0, 0), "v2.0.0")));
        }

        [Test]
        public void InstalledPackage_RegistryUsesNameAndStableVersion()
        {
            var package = new InstalledPackage("com.dtech.link-guard", new Version(1, 0, 0),
                PackageSource.Registry, string.Empty, "https://package.openupm.com");
            Assert.That(package.InstallIdentifier(new UpdateTarget(new Version(2, 0, 0), "2.0.0")),
                Is.EqualTo("com.dtech.link-guard@2.0.0"));
        }

        [Test]
        public void InstalledPackage_SeparatesRegistryCacheAndInstallSources()
        {
            var first = new InstalledPackage(InstalledPackage.PackageName, new Version(1, 0, 0),
                PackageSource.Registry, string.Empty, "https://package.openupm.com");
            var otherRegistry = new InstalledPackage(InstalledPackage.PackageName, first.Current,
                PackageSource.Registry, string.Empty, "https://packages.example.com");
            var updated = new InstalledPackage(InstalledPackage.PackageName, new Version(2, 0, 0),
                PackageSource.Registry, string.Empty, first.RegistryUrl);

            Assert.That(first.CacheIdentity, Is.Not.EqualTo(otherRegistry.CacheIdentity));
            Assert.That(first.MatchesSource(otherRegistry), Is.False);
            Assert.That(first.MatchesSource(updated), Is.True);
            Assert.That(first.MatchesRegistry(first.Name, first.Source, otherRegistry.RegistryUrl), Is.False);
            Assert.That(first.MatchesRegistry(first.Name, first.Source, first.RegistryUrl), Is.True);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void InstalledPackage_RejectsUnidentifiedRegistry(string registryUrl)
        {
            var package = new InstalledPackage(InstalledPackage.PackageName, new Version(1, 0, 0),
                PackageSource.Registry, string.Empty, registryUrl);
            var known = new InstalledPackage(InstalledPackage.PackageName, package.Current,
                PackageSource.Registry, string.Empty, "https://package.openupm.com");

            Assert.That(package.CanUpdate, Is.False);
            Assert.That(known.MatchesSource(package), Is.False);
            Assert.That(package.MatchesRegistry(package.Name, package.Source, registryUrl), Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                package.InstallIdentifier(new UpdateTarget(new Version(2, 0, 0), "2.0.0")));
        }

        [TestCase(PackageSource.Embedded)]
        [TestCase(PackageSource.Local)]
        [TestCase(PackageSource.Unknown)]
        public void InstalledPackage_DoesNotUpdateLocalInstallations(PackageSource source)
        {
            var package = new InstalledPackage("com.dtech.link-guard", new Version(1, 0, 0), source, string.Empty);
            Assert.That(package.CanUpdate, Is.False);
        }

        [Test]
        public void ReleaseNotesLoader_SelectsPublishedNotesBetweenVersions()
        {
            GitHubRelease[] releases = GitHubApi.ParseArray<GitHubRelease>(
                @"[{""tag_name"":""1.0.0"",""body"":""old""}," +
                @"{""tag_name"":""v1.2.0"",""name"":""newest"",""body"":""two""}," +
                @"{""tag_name"":""v1.1.0"",""body"":""one""}," +
                @"{""tag_name"":""v2.0.0"",""body"":""future""}," +
                @"{""tag_name"":""v1.1.1"",""draft"":true}]");

            List<ReleaseNote> notes = ReleaseNotesLoader.Select(releases, new Version(1, 0, 0), new Version(1, 2, 0));

            Assert.That(notes.Count, Is.EqualTo(2));
            Assert.That(notes[0].Version, Is.EqualTo(new Version(1, 2, 0)));
            Assert.That(notes[1].Version, Is.EqualTo(new Version(1, 1, 0)));
            Assert.That(notes[0].Title, Is.EqualTo("newest"));
        }

        [Test]
        public void UpdateSkips_SkipsOnlySelectedAndOlderVersions()
        {
            var skipped = new UpdateSkipState { SkippedVersion = "1.1.0" };
            Assert.That(UpdateSkips.IsSuppressed(skipped, new Version(1, 1, 0)), Is.True);
            Assert.That(UpdateSkips.IsSuppressed(skipped, new Version(1, 2, 0)), Is.False);
            Assert.That(UpdateSkips.IsSuppressed(new UpdateSkipState { SkipAlways = true }, new Version(2, 0, 0)), Is.True);
        }

        [TestCase("file:///tmp/test")]
        [TestCase("javascript:alert(1)")]
        [TestCase("https://example.org/<link>")]
        [TestCase(@"https://example.org/""quoted""")]
        public void NoteRichText_RejectsUnsafeLink(string url)
        {
            Assert.That(NoteRichText.IsSafeLink(url), Is.False);
        }

        [Test]
        public void NoteRichText_AllowsOrdinaryWebLinks()
        {
            Assert.That(NoteRichText.IsSafeLink("https://github.com/DanilChizhikov/link-guard/releases"), Is.True);
        }

        [Test]
        public void ReleaseNotesView_LongCodeBlockAllowsScrollingInBothDirections()
        {
            var view = new ReleaseNotesView();
            string[] lines = new string[80];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = $"{i}: {new string('x', 160)}";
            }

            view.SetText("```csharp\n" + string.Join("\n", lines) + "\n```");

            ScrollView scroll = view.Q<ScrollView>();
            Assert.That(scroll, Is.Not.Null);
            Assert.That(scroll.mode, Is.EqualTo(ScrollViewMode.VerticalAndHorizontal));
            Assert.That(scroll.Q<Label>().text, Does.Contain(lines[lines.Length - 1]));
        }

        [Test]
        public void UpdateWindow_BuildsWindowWithUpdateAndCheckControls()
        {
            var window = ScriptableObject.CreateInstance<UpdateWindow>();
            try
            {
                window.CreateGUI();
                Assert.That(window.rootVisualElement.Q<ScrollView>(), Is.Not.Null);
                Assert.That(window.rootVisualElement.Query<Button>().ToList()
                    .Exists(button => button.text == "Check again"), Is.True);
                Assert.That(window.rootVisualElement.Query<Button>().ToList()
                    .Exists(button => button.text == "Open releases"), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }
    }
}
