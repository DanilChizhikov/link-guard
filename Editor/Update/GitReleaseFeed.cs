using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace DTech.LinkGuard.Editor.Update
{
    internal sealed class GitReleaseFeed : IVersionFeed
    {
        private readonly string _manifestPath;

        public GitReleaseFeed(InstalledPackage package)
        {
            if (!InstalledPackage.TryGetPackageManifestPath(package.GitUrl, out _manifestPath))
            {
                throw new InvalidOperationException("The package Git source is unsupported.");
            }
        }

        public async Task<UpdateTarget> FetchLatestAsync(CancellationToken cancellationToken)
        {
            GitHubRelease[] releases = await GitHubApi.GetReleasesAsync(cancellationToken);
            return await SelectLatestCompatibleAsync(releases, _manifestPath, Application.unityVersion,
                GitHubApi.GetManifestAsync, cancellationToken);
        }

        internal static async Task<UpdateTarget> SelectLatestCompatibleAsync(IReadOnlyList<GitHubRelease> releases,
            string manifestPath, string editorVersion, Func<string, string, CancellationToken, Task<string>> loadManifest,
            CancellationToken cancellationToken)
        {
            var candidates = new List<UpdateTarget>();
            foreach (GitHubRelease release in releases)
            {
                if (release != null && !release.draft && !release.prerelease)
                {
                    UpdateTarget candidate = VersionTags.Select(null, release.tag_name);
                    if (candidate != null)
                    {
                        candidates.Add(candidate);
                    }
                }
            }

            candidates.Sort(CompareCandidates);
            foreach (UpdateTarget candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string manifest = await loadManifest(manifestPath, candidate.Reference, cancellationToken);
                if (PackageCompatibility.IsCompatible(manifest, candidate, editorVersion))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static int CompareCandidates(UpdateTarget left, UpdateTarget right)
        {
            int comparison = right.Version.CompareTo(left.Version);
            if (comparison != 0)
            {
                return comparison;
            }

            bool leftCanonical = left.Reference == $"v{left.Version}";
            bool rightCanonical = right.Reference == $"v{right.Version}";
            comparison = rightCanonical.CompareTo(leftCanonical);
            return comparison != 0 ? comparison : string.CompareOrdinal(left.Reference, right.Reference);
        }
    }
}
