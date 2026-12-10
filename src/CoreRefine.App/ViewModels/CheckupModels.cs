using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Wpf.Ui.Controls;

namespace CoreRefine.App.ViewModels;

/// <summary>One area of the PC check-up, such as "Leftover files", written for people who don't know Windows internals.</summary>
public sealed partial class CheckupArea : ObservableObject
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required SymbolRegular Icon { get; init; }
    public required bool NeedsLook { get; init; }
    public required string Summary { get; init; }
    public string StatusText => NeedsLook ? "Worth a look" : "Looks good";
    public SymbolRegular StatusIcon => NeedsLook ? SymbolRegular.Info16 : SymbolRegular.CheckmarkCircle16;
    public ObservableCollection<CheckupItem> Items { get; } = [];
    public bool HasItems => Items.Count > 0;

    /// <summary>A Windows Settings page that handles this area when CoreRefine has nothing to change itself.</summary>
    public string? SettingsSection { get; init; }
    public string? SettingsLabel { get; init; }
    public bool HasSettingsShortcut => SettingsSection is not null;

    /// <summary>Rules whose past changes belong to this area, for its history list.</summary>
    public IReadOnlySet<string> RuleIds { get; init; } = new HashSet<string>();

    /// <summary>Everything the check looked at in this area, so the page can show its working.</summary>
    public string LinesTitle { get; init; } = "What we checked";
    public ObservableCollection<StartupAppRow> StartupApps { get; } = [];
    public bool HasStartupApps => StartupApps.Count > 0;
    public string StartupNote { get; init; } = string.Empty;
    public bool HasStartupNote => StartupNote.Length > 0;
    public bool OfferAdministrator { get; init; }
    public ObservableCollection<CheckupLine> Lines { get; } = [];
    public bool HasLines => Lines.Count > 0;

    [ObservableProperty] private int _checkedCount;
    public string FixText => CheckedCount switch { 0 => "Nothing chosen", 1 => "Fix 1 item", var n => $"Fix {n} items" };
    public bool HasChecked => CheckedCount > 0;
    partial void OnCheckedCountChanged(int value)
    {
        OnPropertyChanged(nameof(FixText));
        OnPropertyChanged(nameof(HasChecked));
    }
}

/// <summary>An app that opens at sign-in, with what we measured about it and a labelled suggestion.</summary>
public sealed record StartupAppRow(
    StartupEntryInfo Entry,
    bool IsEnabled,
    bool CanToggle,
    string Note,
    string Name,
    string Publisher,
    string? ExecutablePath,
    StartupSuggestion Suggestion,
    string Reason,
    TimeSpan? BootDelay,
    long? MemoryBytes,
    string StartsFrom)
{
    public string SuggestionText => Suggestion switch
    {
        StartupSuggestion.Keep => "Keep",
        StartupSuggestion.FineToTurnOff => "Fine to turn off",
        _ => "Your choice"
    };
    public string SwitchText => IsEnabled ? "On" : "Off";
    public string SwitchName => $"Open {Name} when you sign in";
    public bool HasNote => Note.Length > 0;
    public bool IsKeep => Suggestion == StartupSuggestion.Keep;
    public bool IsFineToTurnOff => Suggestion == StartupSuggestion.FineToTurnOff;
    public bool HasPublisher => Publisher.Length > 0;
    public bool HasBootDelay => BootDelay is not null;
    public string BootDelayText => BootDelay is { } d
        ? d.TotalSeconds >= 1 ? $"Slowed start-up by {d.TotalSeconds:0.#} s" : $"Slowed start-up by {d.TotalMilliseconds:0} ms"
        : string.Empty;
    public string MemoryText => MemoryBytes is { } bytes ? $"Using {DefaultIssueDetector.FormatBytes(bytes)} of memory now" : "Not running right now";
    public string AccessibleName =>
        $"{Name}{(HasPublisher ? ", " + Publisher : "")}. Opens at sign-in: {SwitchText}. {(HasBootDelay ? BootDelayText + ". " : "")}{MemoryText}. Suggestion: {SuggestionText}. {Reason}";
}

/// <summary>One plain line of evidence, such as a folder that was scanned or an app that starts with Windows.</summary>
public sealed record CheckupLine(string Title, string Detail);

/// <summary>A file CoreRefine moved to the safe folder, shown so people can see exactly what was removed.</summary>
public sealed record SafeFolderRow(QuarantineManifestEntry Entry)
{
    public string Name => System.IO.Path.GetFileName(Entry.OriginalPath);
    public string Folder => System.IO.Path.GetDirectoryName(Entry.OriginalPath) ?? Entry.OriginalPath;
    public string Detail => $"{DefaultIssueDetector.FormatBytes(Entry.SizeBytes)} · moved {Entry.QuarantinedAtUtc.ToLocalTime():d MMM yyyy, HH:mm}";
    public bool CanRestore => Entry.CanRestore;
}

/// <summary>A fix the user can tick on the results screen. Wraps the engine's <see cref="MaintenanceOption"/>.</summary>
public sealed partial class CheckupItem(MaintenanceOption option, long measuredBytes) : ObservableObject
{
    public MaintenanceOption Option { get; } = option;
    public IReadOnlyList<CheckupLine> Locations { get; init; } = [];
    public bool HasLocations => Locations.Count > 0;
    public long MeasuredBytes { get; } = measuredBytes;
    [ObservableProperty] private bool _isChecked = true;

    public string Title => PlainLanguage.Title(Option);
    public string Detail => PlainLanguage.Detail(Option);
    public string WhatHappens => PlainLanguage.WhatHappens(Option);
    public string SizeText => MeasuredBytes > 0 ? DefaultIssueDetector.FormatBytes(MeasuredBytes) : string.Empty;
    public bool HasSize => MeasuredBytes > 0;
    public bool CanUndo => Option.Rule.Reversibility == "Reversible";
    public string UndoText => CanUndo ? "Can undo" : "Can't undo";
    public bool ChangesWindows => PlainLanguage.IsSettingChange(Option.Rule.Category);
    public bool NeedsPermission => Option.Rule.NeedsAdministrator;
    public string TechnicalName => $"{Option.Rule.Title} · {Option.Rule.Id}";
    public string AccessibleName => $"{Title}. {Detail} {(HasSize ? SizeText + ". " : "")}{UndoText}.";
}

/// <summary>A line on the "All done" screen: what changed and whether it can be put back.</summary>
public sealed record CheckupOutcome(string Title, string Result, bool Succeeded, OperationHistoryRowViewModel? History)
{
    public bool WasUndone { get; init; }
    public bool CanUndo => History is { CanUndo: true };
    public bool CannotUndo => Succeeded && !CanUndo && !WasUndone;
    public string StatusText => WasUndone ? "Undone" : Succeeded ? "Done" : "Not changed";
    public SymbolRegular StatusIcon => Succeeded ? SymbolRegular.CheckmarkCircle16 : SymbolRegular.Info16;
}

/// <summary>
/// Everyday wording for engine rules and results. Keep it honest: describe only what the rule does,
/// and leave the technical name one click away on the details screen.
/// </summary>
public static class PlainLanguage
{
    /// <summary>Rules that change "ads and suggestions" in Windows.</summary>
    public static readonly IReadOnlySet<string> AdsAndSuggestionRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "DEB-CONTENT-SILENT-002", "DEB-START-RECS-005", "DEB-SEARCH-BING-001",
        "PRI-ADVERTISING-ID-001", "PRI-TAILORED-EXP-002", "PRI-APP-TRACKING-003"
    };

    public static bool IsSettingChange(RuleCategory category) =>
        category is RuleCategory.Debloat or RuleCategory.Gaming or RuleCategory.Optimize or RuleCategory.Registry;

    public static string Title(MaintenanceOption option) => option.Rule.Id switch
    {
        "CLN-TEMP-USER-001" => "Leftover files from apps and installers",
        "CLN-TEMP-WIN-002" => "Leftover files Windows no longer needs",
        "CLN-DUMP-CRASH-003" => "Old error reports",
        "CLN-BRW-CHROME-004" => "Saved website data in Chrome",
        "CLN-BRW-EDGE-005" => "Saved website data in Edge",
        "CLN-BRW-BRAVE-006" => "Saved website data in Brave",
        "CLN-BRW-OPERA-007" => "Saved website data in Opera",
        "CLN-BRW-FIREFOX-008" => "Saved website data in Firefox",
        "CLN-GAM-LAUNCHERS-009" => "Saved data from game launchers",
        "CLN-COM-APPS-010" => "Saved data from chat apps",
        "CLN-DEV-TOOLS-011" => "Saved data from coding tools",
        "CLN-DX-SHADER-004" => "Saved graphics data",
        "DEB-CONTENT-SILENT-002" => "Stop Windows installing suggested apps",
        "DEB-START-RECS-005" => "Hide ads and tips in Start",
        "DEB-SEARCH-BING-001" => "Keep Start search on this PC",
        "PRI-ADVERTISING-ID-001" => "Stop apps showing personalised ads",
        "PRI-TAILORED-EXP-002" => "Stop tips based on your usage data",
        "PRI-APP-TRACKING-003" => "Stop Start tracking which apps you open",
        _ => option.Title
    };

    public static string Detail(MaintenanceOption option) => option.Rule.Id switch
    {
        "CLN-TEMP-USER-001" => "Files apps left behind more than 2 days ago. Apps make new ones when they need them.",
        "CLN-TEMP-WIN-002" => "Files Windows left behind. Windows makes new ones when it needs them.",
        "CLN-DUMP-CRASH-003" => "Reports saved after apps crashed. Only useful to developers.",
        "CLN-DX-SHADER-004" => "Graphics data games rebuild by themselves. Games may load slower once.",
        "DEB-CONTENT-SILENT-002" => "Windows stops adding suggested apps and promotions by itself. Apps you have are kept.",
        "DEB-START-RECS-005" => "Start shows your own apps and files instead of promotions.",
        "DEB-SEARCH-BING-001" => "Searching from Start looks at your apps, settings and files, not the web.",
        "PRI-ADVERTISING-ID-001" => "Apps can't use an ID to show you ads based on what you do.",
        "PRI-TAILORED-EXP-002" => "Microsoft stops using your usage data to pick tips and ads for you.",
        "PRI-APP-TRACKING-003" => "Start no longer keeps a list of apps you open to make suggestions.",
        _ when option.Rule.Id.StartsWith("CLN-BRW-", StringComparison.OrdinalIgnoreCase) =>
            "Pictures and pages the browser saved to load sites faster. Passwords, bookmarks and sign-ins stay.",
        _ when option.Rule.Category == RuleCategory.Cleaner =>
            "Data the app saved to open faster. The app rebuilds it when needed.",
        _ => option.Explanation
    };

    public static string WhatHappens(MaintenanceOption option)
    {
        var rule = option.Rule;
        if (rule.Category == RuleCategory.Cleaner)
            return rule.Reversibility == "Reversible"
                ? "The files are moved to CoreRefine's safe folder, not deleted. Files in use are left alone. You can put them back from Undo & history."
                : "The files are removed. This can't be undone.";
        if (IsSettingChange(rule.Category))
            return rule.Reversibility == "Reversible"
                ? "One Windows setting is changed. CoreRefine saves the old setting first, so Undo puts it back."
                : "One Windows setting is changed. This can't be undone from CoreRefine.";
        return rule.Reversibility == "Reversible"
            ? "CoreRefine saves what it changes first, so Undo puts it back."
            : "Windows runs a repair. This can't be undone.";
    }

    /// <summary>The publisher to show next to a start-up app, or a plain note when Windows doesn't record a real one.</summary>
    public static string Publisher(string name, string? publisher)
    {
        if (string.IsNullOrWhiteSpace(publisher) ||
            publisher.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            publisher is "Application" or "Startup Shortcut" or "Drivers" ||
            char.IsDigit(publisher[0]) ||
            publisher.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
            return "";
        return publisher;
    }

    public static string Result(ExecutionStepResult result)
    {
        if (result.WasSkipped)
            return "Skipped. Nothing was changed.";
        if (!result.Succeeded || !result.VerificationPassed)
            return "This didn't finish, so it was left as it was. Show details has the reason.";
        long moved = Math.Max(result.ReclaimedBytes, result.QuarantinedBytesSameDrive);
        return moved > 0
            ? $"Moved {DefaultIssueDetector.FormatBytes(moved)} to the safe folder."
            : "Done and checked.";
    }
}
