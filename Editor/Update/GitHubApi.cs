using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace DTech.LinkGuard.Editor.Update
{
    internal static class GitHubApi
    {
        public const string ReleasesPage = "https://github.com/DanilChizhikov/link-guard/releases";

        private const string RepositoryUrl = "https://api.github.com/repos/DanilChizhikov/link-guard";
        private const int TimeoutSeconds = 15;

        public static async Task<GitHubRelease[]> GetReleasesAsync(CancellationToken cancellationToken)
        {
            const int pageSize = 100;
            var releases = new List<GitHubRelease>();
            const int maxPages = 20;
            for (int page = 1; page <= maxPages; page++)
            {
                string json = await GetAsync($"/releases?per_page={pageSize}&page={page}", cancellationToken);
                GitHubRelease[] batch = ParseArray<GitHubRelease>(json);
                releases.AddRange(batch);
                if (batch.Length < pageSize)
                {
                    return releases.ToArray();
                }
            }

            throw new InvalidOperationException("The release feed exceeds the supported page count.");
        }

        public static Task<string> GetManifestAsync(string path, string reference, CancellationToken cancellationToken)
        {
            return GetAsync($"/contents/{path}?ref={Uri.EscapeDataString(reference)}", cancellationToken,
                "application/vnd.github.raw+json");
        }

        private static async Task<string> GetAsync(string path, CancellationToken cancellationToken,
            string accept = "application/vnd.github+json")
        {
            cancellationToken.ThrowIfCancellationRequested();
            using UnityWebRequest request = UnityWebRequest.Get(RepositoryUrl + path);
            request.timeout = TimeoutSeconds;
            request.SetRequestHeader("Accept", accept);
            request.SetRequestHeader("User-Agent", "DTech.LinkGuard");
            await EditorRequests.SendAsync(request, cancellationToken);
            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new InvalidOperationException($"GET {path} failed: {request.error}");
            }

            return request.downloadHandler.text;
        }

        public static T[] ParseArray<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Array.Empty<T>();
            }

            JsonArray<T> array = JsonUtility.FromJson<JsonArray<T>>($"{{\"items\":{json}}}");
            return array?.items ?? Array.Empty<T>();
        }
    }
}
