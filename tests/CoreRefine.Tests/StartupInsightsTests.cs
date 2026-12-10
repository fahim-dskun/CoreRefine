using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class StartupInsightsTests
{
    [Fact]
    public void LargestDelayPerProgramIsKept()
    {
        var now = DateTimeOffset.UtcNow;
        var delays = StartupInsights.LargestDelays(
        [
            (@"C:\Apps\Discord\Discord.exe", 800, now),
            ("discord.exe", 2400, now.AddDays(-2)),
            ("Spotify.exe", 0, now)
        ]);

        Assert.Single(delays);
        Assert.Equal(TimeSpan.FromMilliseconds(2400), delays["Discord.exe"].Delay);
    }

    [Theory]
    [InlineData("Riot Vanguard", @"C:\Program Files\Riot Vanguard\vgtray.exe", "", StartupSuggestion.Keep)]
    [InlineData("RtkAudUService", @"C:\Windows\System32\RtkAudUService64.exe", "Microsoft Corporation", StartupSuggestion.Keep)]
    [InlineData("Voicemeeter (VB-Audio)", null, null, StartupSuggestion.Keep)]
    [InlineData("GoogleUpdaterTaskUser159.0.8140.0", null, null, StartupSuggestion.FineToTurnOff)]
    [InlineData("Discord", @"C:\Users\me\AppData\Local\Discord\Update.exe", "Discord", StartupSuggestion.FineToTurnOff)]
    [InlineData("Spotify", @"C:\Users\me\AppData\Roaming\Spotify\Spotify.exe", "Spotify", StartupSuggestion.FineToTurnOff)]
    [InlineData("SetTimerResolution", @"C:\Tools\SetTimerResolution.exe", null, StartupSuggestion.YourChoice)]
    public void SuggestionsFollowWhatTheAppDoes(string name, string? path, string? publisher, StartupSuggestion expected) =>
        Assert.Equal(expected, StartupInsights.Suggest(name, path, publisher).Suggestion);

    [Fact]
    public void EverySuggestionExplainsItself() =>
        Assert.False(string.IsNullOrWhiteSpace(StartupInsights.Suggest("Unknown thing", null, null).Reason));
}
