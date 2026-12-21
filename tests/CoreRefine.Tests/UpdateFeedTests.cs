using System.Text;
using CoreRefine.App.Updates;
using Velopack.Logging;
using Velopack.Sources;
using Xunit;

namespace CoreRefine.Tests;

public class UpdateFeedTests
{
    [Theory]
    [InlineData(true, "0.9.0-beta.1")]
    [InlineData(false, "0.8.0")]
    public async Task ChannelSelectsPublishedAssetThroughPrivateApi(bool beta, string version)
    {
        var files = new Fixture();
        var source = new CoreRefineSource("fixture", beta, files);
        var feed = await source.GetReleaseFeed(files, "CoreRefineDesktop", "win");
        var asset = Assert.Single(feed.Assets);
        Assert.Equal(version, asset.Version.ToString());
        await source.DownloadReleaseEntry(files, asset, "ignored", _ => { }, default);
        Assert.Equal(version, files.Downloaded);
    }

    [Fact]
    public async Task BetaSkipsDraftsAndStableReleases()
    {
        var files = new Fixture { OnlyStable = true };
        var feed = await new CoreRefineSource("fixture", true, files).GetReleaseFeed(files, "CoreRefineDesktop", "win");
        Assert.Empty(feed.Assets);
    }

    private sealed class Fixture : IFileDownloader, IVelopackLogger
    {
        public bool OnlyStable { get; init; }
        public string? Downloaded { get; private set; }
        public void Log(VelopackLogLevel level, string? message, Exception? exception) { }

        private static string Release(string version, bool prerelease, bool draft, int day) => $$"""
            {"prerelease":{{(prerelease ? "true" : "false")}},"draft":{{(draft ? "true" : "false")}},
             "published_at":"2026-12-{{day}}T00:00:00Z","assets":[
             {"name":"releases.win.json","url":"https://api.github.com/assets/{{version}}","browser_download_url":"https://example.invalid/feed"},
             {"name":"CoreRefineDesktop-{{version}}-full.nupkg","url":"https://api.github.com/pkg/{{version}}","browser_download_url":"https://example.invalid/pkg"}]}
            """;

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout)
        {
            Assert.Equal("Bearer fixture", headers!["Authorization"]);
            var stable = Release("0.8.0", false, false, 20);
            if (url.EndsWith("/latest")) return Task.FromResult(stable);
            var list = new List<string> { stable, Release("0.9.0-beta.2", true, true, 21) };
            if (!OnlyStable) list.AddRange([Release("0.9.0-beta", true, false, 17), Release("0.9.0-beta.1", true, false, 18)]);
            return Task.FromResult("[" + string.Join(",", list) + "]");
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout)
        {
            Assert.StartsWith("https://api.github.com/assets/", url);
            var version = url.Split('/').Last();
            return Task.FromResult(Encoding.UTF8.GetBytes($$"""
                {"Assets":[{"PackageId":"CoreRefineDesktop","Version":"{{version}}","Type":"Full","FileName":"CoreRefineDesktop-{{version}}-full.nupkg","SHA1":"0000000000000000000000000000000000000000","Size":1}]}
                """));
        }

        public Task DownloadFile(string url, string localFile, Action<int> progress, IDictionary<string, string>? headers,
            double timeout, CancellationToken cancelToken)
        {
            Assert.StartsWith("https://api.github.com/pkg/", url);
            Assert.Equal("Bearer fixture", headers!["Authorization"]);
            Downloaded = url.Split('/').Last();
            return Task.CompletedTask;
        }
    }
}
