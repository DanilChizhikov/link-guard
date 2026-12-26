using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace DTech.LinkGuard.Editor.Update
{
    internal sealed class RegistryFeed : IVersionFeed
    {
        private readonly InstalledPackage _package;

        public RegistryFeed(InstalledPackage package)
        {
            _package = package;
        }

        public async Task<UpdateTarget> FetchLatestAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SearchRequest request = Client.Search(_package.Name);
            await EditorRequests.WaitAsync(request, cancellationToken);
            if (request.Status != StatusCode.Success)
            {
                throw new InvalidOperationException("Package search failed.");
            }

            UpdateTarget latest = null;
            foreach (PackageInfo info in request.Result ?? Array.Empty<PackageInfo>())
            {
                if (info == null || !_package.MatchesRegistry(info.name, info.source, info.registry?.url))
                {
                    continue;
                }

                foreach (string version in info.versions?.compatible ?? Array.Empty<string>())
                {
                    latest = VersionTags.Select(latest, version);
                }
            }

            return latest;
        }
    }
}
