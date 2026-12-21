using System.Text.Json;
using System.Text.Json.Serialization;
using Velopack.Sources;

namespace CoreRefine.App.Updates;

internal sealed class CoreRefineSource(string? token, bool beta, IFileDownloader? downloader = null)
    : GithubSource("https://github.com/fahim-dskun/CoreRefine", token, beta, downloader)
{
    private const string Api = "https://api.github.com/repos/fahim-dskun/CoreRefine/releases";

    private sealed class Release : GithubRelease
    {
        [JsonPropertyName("draft")] public bool Draft { get; set; }
    }

    protected override async Task<GithubRelease[]> GetReleases(bool includePrereleases)
    {
        var headers = GetRequestHeaders("application/vnd.github+json");
        if (!includePrereleases)
        {
            var json = await Downloader.DownloadString(Api + "/latest", headers);
            var stable = JsonSerializer.Deserialize<Release>(json);
            return stable is { Draft: false, Prerelease: false, PublishedAt: not null } ? [stable] : [];
        }

        // A collaborator with write access can also see unpublished drafts.
        for (int page = 1; ; page++)
        {
            var json = await Downloader.DownloadString($"{Api}?per_page=100&page={page}", headers);
            var releases = JsonSerializer.Deserialize<Release[]>(json) ?? [];
            var candidate = releases.Where(r => !r.Draft && r.Prerelease && r.PublishedAt.HasValue &&
                r.Assets.Any(a => a.Name == "releases.win.json")).MaxBy(r => r.PublishedAt);
            if (candidate != null) return [candidate];
            if (releases.Length < 100) return [];
        }
    }
}
