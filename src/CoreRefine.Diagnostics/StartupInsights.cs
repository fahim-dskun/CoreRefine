using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace CoreRefine.Diagnostics;

/// <summary>How much one app slowed start-up, as Windows itself measured it.</summary>
public sealed record StartupBootDelay(string FileName, TimeSpan Delay, DateTimeOffset SeenUtc);

/// <summary>Windows' own start-up measurements, read from the Diagnostics-Performance log.</summary>
public sealed record BootPerformance(
    TimeSpan? LastBootTime,
    IReadOnlyDictionary<string, StartupBootDelay> DelaysByFileName,
    bool NeedsAdministrator)
{
    public static BootPerformance Empty { get; } = new(null, new Dictionary<string, StartupBootDelay>(), false);
}

public enum StartupSuggestion
{
    YourChoice,
    Keep,
    FineToTurnOff
}

/// <summary>
/// Facts and plain suggestions about start-up apps. Only Windows' measurements are shown as numbers;
/// the suggestion is a labelled opinion with its reason, never a score.
/// </summary>
public static class StartupInsights
{
    private const string LogName = "Microsoft-Windows-Diagnostics-Performance/Operational";

    /// <summary>
    /// Reads boot events from the last <paramref name="days"/> days. Event 100 is a whole boot;
    /// event 101 names an app that made start-up slower than usual. Windows only lets administrators read this log.
    /// </summary>
    public static BootPerformance ReadBootPerformance(int days = 30)
    {
        try
        {
            long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
            var query = new EventLogQuery(LogName, PathType.LogName,
                $"*[System[(EventID=100 or EventID=101) and TimeCreated[timediff(@SystemTime) <= {ms}]]]")
            {
                ReverseDirection = true
            };
            using var reader = new EventLogReader(query);
            TimeSpan? lastBoot = null;
            var delays = new List<(string, long, DateTimeOffset)>();
            for (var record = reader.ReadEvent(); record is not null; record = reader.ReadEvent())
            {
                using (record)
                {
                    var data = EventData(record.ToXml());
                    var when = record.TimeCreated is { } t ? new DateTimeOffset(t) : DateTimeOffset.UtcNow;
                    if (record.Id == 100 && lastBoot is null && long.TryParse(data.GetValueOrDefault("MainPathBootTime"), out var bootMs))
                        lastBoot = TimeSpan.FromMilliseconds(bootMs);
                    else if (record.Id == 101 && data.GetValueOrDefault("Name") is { Length: > 0 } name &&
                             long.TryParse(data.GetValueOrDefault("DegradationTime"), out var degradation))
                        delays.Add((name, degradation, when));
                }
            }
            return new BootPerformance(lastBoot, LargestDelays(delays), false);
        }
        catch (UnauthorizedAccessException)
        {
            return BootPerformance.Empty with { NeedsAdministrator = true };
        }
        catch (EventLogException)
        {
            return BootPerformance.Empty;
        }
    }

    /// <summary>Keeps the largest measured delay for each program file name.</summary>
    public static IReadOnlyDictionary<string, StartupBootDelay> LargestDelays(
        IEnumerable<(string FileName, long DegradationMs, DateTimeOffset SeenUtc)> events)
    {
        var result = new Dictionary<string, StartupBootDelay>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fileName, degradationMs, seen) in events)
        {
            if (degradationMs <= 0)
                continue;
            string key = Path.GetFileName(fileName);
            if (!result.TryGetValue(key, out var existing) || existing.Delay.TotalMilliseconds < degradationMs)
                result[key] = new StartupBootDelay(key, TimeSpan.FromMilliseconds(degradationMs), seen);
        }
        return result;
    }

    /// <summary>A plain suggestion and the reason for it. Hardware and security helpers are kept; chat, media, launchers and updaters can usually wait.</summary>
    public static (StartupSuggestion Suggestion, string Reason) Suggest(string name, string? executablePath, string? publisher)
    {
        string text = $"{name} {Path.GetFileName(executablePath ?? string.Empty)} {publisher}";
        bool Has(params string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

        if (Has("Vanguard", "Defender", "SecurityHealth", "antivirus", "Malwarebytes", "Bitdefender", "Norton", "Kaspersky", "ESET ", "Avast", "AVG", "EasyAntiCheat", "BattlEye"))
            return (StartupSuggestion.Keep, "Security or anti-cheat software. Games or protection may stop working without it.");
        if (Has("Realtek", "RtkAud", "Audio", "Focusrite", "Voicemeeter", "VB-Audio", "NVIDIA", "AMD", "Radeon", "Intel", "Synaptics", "Logitech", "Razer", "Corsair", "SteelSeries", "Driver", "Bluetooth", "Touchpad", "Wacom", "MCHOSE"))
            return (StartupSuggestion.Keep, "Helps your hardware work, such as sound, graphics, a mouse or keyboard.");
        if (Has("OneDrive", "Dropbox", "Google Drive", "GoogleDriveFS", "iCloud", "Backup"))
            return (StartupSuggestion.Keep, "Keeps your files backed up or in sync.");
        if (Has("Update", "Updater", "AutoUpdate"))
            return (StartupSuggestion.FineToTurnOff, "Only checks for updates. The app still updates when you open it.");
        if (Has("Discord", "Spotify", "Steam", "Epic", "EpicGames", "Battle.net", "EA Desktop", "Ubisoft", "Teams", "Slack", "Zoom", "Skype", "WhatsApp", "Telegram",
                "qBittorrent", "uTorrent", "Winamp", "iTunes", "AutoLaunch", "Opera", "Brave", "Edge", "Chrome", "Firefox", "Downloader", "ShareX", "Fathom", "Adobe"))
            return (StartupSuggestion.FineToTurnOff, "You can open it yourself when you need it. Turning it off only stops it opening at sign-in.");
        return (StartupSuggestion.YourChoice, "We don't know this one well. Keep it if you use it every day.");
    }

    private static Dictionary<string, string> EventData(string xml)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var data in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Data"))
                if (data.Attribute("Name")?.Value is { } key)
                    values[key] = data.Value;
        }
        catch (System.Xml.XmlException)
        {
            // An unreadable event is skipped rather than guessed at.
        }
        return values;
    }
}
