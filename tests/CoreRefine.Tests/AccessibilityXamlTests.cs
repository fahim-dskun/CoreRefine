using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace CoreRefine.Tests;

public sealed class AccessibilityXamlTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace UiNs = "http://schemas.lepo.co/wpfui/2022/xaml";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument LoadMainWindowXaml()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "CoreRefine.App", "MainWindow.xaml");
            if (File.Exists(candidate))
                return XDocument.Load(candidate);
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/CoreRefine.App/MainWindow.xaml from test output directory.");
    }

    [Fact]
    public void AllInputsListsAndProgressBarsHaveAutomationNames()
    {
        var doc = LoadMainWindowXaml();
        XName[] requiredNamedControls =
        [
            UiNs + "TextBox",
            WpfNs + "TextBox",
            WpfNs + "ComboBox",
            WpfNs + "ListView",
            WpfNs + "ItemsControl",
            WpfNs + "ProgressBar"
        ];

        var missing = new List<string>();
        foreach (var element in doc.Descendants())
        {
            if (!requiredNamedControls.Contains(element.Name))
                continue;

            var name = element.Attribute("AutomationProperties.Name")?.Value;
            if (string.IsNullOrWhiteSpace(name))
            {
                var hint = element.Attribute("ItemsSource")?.Value
                           ?? element.Attribute("PlaceholderText")?.Value
                           ?? element.Attribute("SelectedValue")?.Value
                           ?? element.Attribute("Value")?.Value
                           ?? "(no hint)";
                missing.Add($"{element.Name.LocalName}: {hint}");
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void AllListViewsDefineReadableItemAutomationNames()
    {
        var doc = LoadMainWindowXaml();
        var listViews = doc.Descendants(WpfNs + "ListView").ToList();
        Assert.NotEmpty(listViews);

        var missing = new List<string>();
        foreach (var listView in listViews)
        {
            var hasItemNameSetter = listView
                .Descendants(WpfNs + "Setter")
                .Any(s => string.Equals(s.Attribute("Property")?.Value, "AutomationProperties.Name", StringComparison.Ordinal));

            if (!hasItemNameSetter)
                missing.Add(listView.Attribute("AutomationProperties.Name")?.Value ?? listView.Attribute("ItemsSource")?.Value ?? "ListView");
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void AllItemsControlsDefineReadableItemAutomationNames()
    {
        // An ItemsControl row has no name of its own, so screen readers fall back to the bound
        // object's ToString(), such as "FileScanRowViewModel { RuleId = ... }". Each list must name
        // its ContentPresenter rows, inline or through a keyed style.
        var doc = LoadMainWindowXaml();
        var sharedStyleKeys = doc.Descendants(WpfNs + "Style")
            .Where(style => style.Attribute(XamlNs + "Key") is not null && NamesContentPresenterRows(style))
            .Select(style => style.Attribute(XamlNs + "Key")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var itemsControls = doc.Descendants(WpfNs + "ItemsControl").ToList();
        Assert.NotEmpty(itemsControls);

        var missing = new List<string>();
        foreach (var itemsControl in itemsControls)
        {
            bool inlineName = itemsControl
                .Elements(WpfNs + "ItemsControl.ItemContainerStyle")
                .Elements(WpfNs + "Style")
                .Any(NamesContentPresenterRows);
            var sharedStyle = Regex.Match(
                itemsControl.Attribute("ItemContainerStyle")?.Value ?? string.Empty,
                @"^\{StaticResource\s+(?<key>[^\s}]+)\}$");
            bool sharedName = sharedStyle.Success && sharedStyleKeys.Contains(sharedStyle.Groups["key"].Value);

            if (!inlineName && !sharedName)
                missing.Add(itemsControl.Attribute("AutomationProperties.Name")?.Value ?? itemsControl.Attribute("ItemsSource")?.Value ?? "ItemsControl");
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void ItemsControlsAreNotTabStopsByDefault()
    {
        var doc = LoadMainWindowXaml();
        var itemsControlStyle = doc.Descendants(WpfNs + "Style")
            .FirstOrDefault(s => string.Equals(s.Attribute("TargetType")?.Value, "ItemsControl", StringComparison.Ordinal));

        Assert.NotNull(itemsControlStyle);
        var isTabStopFalse = itemsControlStyle!
            .Elements(WpfNs + "Setter")
            .Any(s => string.Equals(s.Attribute("Property")?.Value, "IsTabStop", StringComparison.Ordinal)
                      && string.Equals(s.Attribute("Value")?.Value, "False", StringComparison.OrdinalIgnoreCase));
        var focusableFalse = itemsControlStyle!
            .Elements(WpfNs + "Setter")
            .Any(s => string.Equals(s.Attribute("Property")?.Value, "Focusable", StringComparison.Ordinal)
                      && string.Equals(s.Attribute("Value")?.Value, "False", StringComparison.OrdinalIgnoreCase));
        Assert.True(isTabStopFalse);
        Assert.True(focusableFalse);
    }

    [Fact]
    public void SidebarNavigationPrecedesAdvancedViewInLogicalOrder()
    {
        var doc = LoadMainWindowXaml();
        var elements = doc.Descendants().ToList();
        var homeButton = elements.First(e =>
            e.Name == UiNs + "Button" &&
            string.Equals(e.Attribute("Content")?.Value, "Home", StringComparison.Ordinal));
        var advancedViewCheckBox = elements.First(e =>
            e.Name == WpfNs + "CheckBox" &&
            string.Equals(e.Attribute("Content")?.Value, "Advanced view", StringComparison.Ordinal));

        Assert.True(elements.IndexOf(homeButton) < elements.IndexOf(advancedViewCheckBox),
            "Sidebar navigation buttons should precede the bottom 'Advanced view' check box in logical/tab order.");
    }

    private static bool NamesContentPresenterRows(XElement style) =>
        string.Equals(style.Attribute("TargetType")?.Value, "ContentPresenter", StringComparison.Ordinal) &&
        style.Elements(WpfNs + "Setter").Any(setter =>
            string.Equals(setter.Attribute("Property")?.Value, "AutomationProperties.Name", StringComparison.Ordinal));

    [Fact]
    public void MinimumWindowSizeFits200PercentScalingOn1080p()
    {
        var doc = LoadMainWindowXaml();
        var root = doc.Root!;
        double minWidth = double.Parse(root.Attribute("MinWidth")!.Value);
        double minHeight = double.Parse(root.Attribute("MinHeight")!.Value);

        Assert.True(minWidth <= 960, $"MinWidth {minWidth} exceeds 200% DPI 1080p logical width (960).");
        Assert.True(minHeight <= 500, $"MinHeight {minHeight} exceeds 200% DPI 1080p logical work-area height (~500).");
    }
}
