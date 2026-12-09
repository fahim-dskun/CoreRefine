using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace CoreRefine.App.Theming;

/// <summary>
/// Applies a Material 3 palette (Blue, Purple, Teal) in a mode (System, Light, Dark).
/// Writes "M3.*" brushes for CoreRefine's own styles and overrides WPF UI brush keys so
/// built-in controls follow the same colors. Brushes are swapped at the application level,
/// so everything bound with DynamicResource updates immediately.
/// </summary>
public static class MaterialThemeManager
{
    public const string ModeSystem = "System";
    public const string ModeLight = "Light";
    public const string ModeDark = "Dark";

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CoreRefine", "appearance.json");

    private static bool _applying;
    private static bool _hooked;

    public static string PaletteId { get; private set; } = MaterialPalettes.Blue.Id;
    public static string Mode { get; private set; } = ModeSystem;
    public static bool IsDark { get; private set; } = true;

    /// <summary>When false (visual verification runs), choices are not written to disk.</summary>
    public static bool PersistChoices { get; set; } = true;

    public static void LoadAndApply()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var saved = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(SettingsPath));
                if (saved is not null)
                {
                    PaletteId = MaterialPalettes.Find(saved.Palette).Id;
                    Mode = NormalizeMode(saved.Mode);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged or unreadable file falls back to the defaults.
        }

        Apply();
    }

    public static void SetPalette(string paletteId)
    {
        PaletteId = MaterialPalettes.Find(paletteId).Id;
        Apply();
        Save();
    }

    public static void SetMode(string mode)
    {
        Mode = NormalizeMode(mode);
        Apply();
        Save();
    }

    private static string NormalizeMode(string? mode) => mode switch
    {
        ModeLight => ModeLight,
        ModeDark => ModeDark,
        _ => ModeSystem
    };

    private static bool ResolveIsDark() => Mode switch
    {
        ModeLight => false,
        ModeDark => true,
        _ => ApplicationThemeManager.GetSystemTheme() is not (SystemTheme.Light or SystemTheme.Sunrise or SystemTheme.Flow)
    };

    public static void Apply()
    {
        if (Application.Current is null)
            return;

        HookSystemChanges();
        _applying = true;
        try
        {
            IsDark = ResolveIsDark();
            var palette = MaterialPalettes.Find(PaletteId);
            var s = IsDark ? palette.Dark : palette.Light;
            var appTheme = IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;

            ApplicationThemeManager.Apply(appTheme, WindowBackdropType.None, updateAccent: false);
            ApplicationAccentColorManager.Apply(s.Primary, appTheme, systemGlassColor: false);

            var r = Application.Current.Resources;

            // Material roles used by CoreRefine's own styles.
            Set(r, "M3.Primary", s.Primary);
            Set(r, "M3.OnPrimary", s.OnPrimary);
            Set(r, "M3.PrimaryContainer", s.PrimaryContainer);
            Set(r, "M3.OnPrimaryContainer", s.OnPrimaryContainer);
            Set(r, "M3.SecondaryContainer", s.SecondaryContainer);
            Set(r, "M3.OnSecondaryContainer", s.OnSecondaryContainer);
            Set(r, "M3.Surface", s.Surface);
            Set(r, "M3.SurfaceContainerLow", s.SurfaceContainerLow);
            Set(r, "M3.SurfaceContainer", s.SurfaceContainer);
            Set(r, "M3.SurfaceContainerHigh", s.SurfaceContainerHigh);
            Set(r, "M3.OnSurface", s.OnSurface);
            Set(r, "M3.OnSurfaceVariant", s.OnSurfaceVariant);
            Set(r, "M3.Outline", s.Outline);
            Set(r, "M3.OutlineVariant", s.OutlineVariant);
            Set(r, "M3.Success", s.Success);
            Set(r, "M3.Warning", s.Warning);
            Set(r, "M3.Error", s.Error);
            Set(r, "M3.HoverOverlay", WithAlpha(s.OnSurface, 0x14));
            Set(r, "M3.PressedOverlay", WithAlpha(s.OnSurface, 0x1F));
            Set(r, "M3.FocusRing", s.OnSurface);

            r["M3.Shape.Chip"] = new CornerRadius(palette.Shapes.Chip);
            r["M3.Shape.Medium"] = new CornerRadius(palette.Shapes.Medium);
            r["M3.Shape.Large"] = new CornerRadius(palette.Shapes.Large);

            // WPF UI keys, so built-in controls on every page pick up the palette.
            Set(r, "ApplicationBackgroundBrush", s.Surface);
            Set(r, "CardBackgroundFillColorDefaultBrush", s.SurfaceContainer);
            Set(r, "CardBackgroundFillColorSecondaryBrush", s.SurfaceContainerLow);
            Set(r, "CardBackground", s.SurfaceContainer);
            Set(r, "CardBackgroundPointerOver", s.SurfaceContainerHigh);
            Set(r, "CardBackgroundPressed", s.SurfaceContainerHigh);
            Set(r, "CardStrokeColorDefaultBrush", s.OutlineVariant);
            Set(r, "CardBorderBrush", s.OutlineVariant);
            Set(r, "CardForeground", s.OnSurface);
            Set(r, "TextFillColorPrimaryBrush", s.OnSurface);
            Set(r, "TextFillColorSecondaryBrush", s.OnSurfaceVariant);
            Set(r, "TextFillColorTertiaryBrush", s.OnSurfaceVariant);
            Set(r, "ControlFillColorDefaultBrush", s.SurfaceContainerHigh);
            Set(r, "ControlFillColorSecondaryBrush", Blend(s.SurfaceContainerHigh, s.OnSurface, 0.08));
            Set(r, "ControlStrokeColorDefaultBrush", s.OutlineVariant);
            Set(r, "ControlElevationBorderBrush", s.OutlineVariant);
            Set(r, "ButtonBackground", s.SurfaceContainerHigh);
            Set(r, "ButtonBackgroundPointerOver", Blend(s.SurfaceContainerHigh, s.OnSurface, 0.08));
            Set(r, "ButtonBackgroundPressed", Blend(s.SurfaceContainerHigh, s.OnSurface, 0.12));
            Set(r, "ButtonForeground", s.OnSurface);
            Set(r, "ButtonForegroundPointerOver", s.OnSurface);
            Set(r, "ButtonBorderBrush", s.Outline);
            Set(r, "ButtonBorderBrushPointerOver", s.Outline);
            Set(r, "AccentFillColorDefaultBrush", s.Primary);
            Set(r, "AccentButtonBackground", s.Primary);
            Set(r, "AccentButtonBackgroundPointerOver", Blend(s.Primary, s.OnPrimary, 0.08));
            Set(r, "AccentButtonBackgroundPressed", Blend(s.Primary, s.OnPrimary, 0.12));
            Set(r, "AccentButtonForeground", s.OnPrimary);
            Set(r, "AccentButtonForegroundPointerOver", s.OnPrimary);
            Set(r, "AccentButtonForegroundPressed", s.OnPrimary);
            Set(r, "TextOnAccentFillColorPrimaryBrush", s.OnPrimary);
            Set(r, "TextControlBackground", s.SurfaceContainerHigh);
            Set(r, "TextControlBackgroundPointerOver", s.SurfaceContainerHigh);
            Set(r, "TextControlBackgroundFocused", s.SurfaceContainerHigh);
            Set(r, "TextControlForeground", s.OnSurface);
            Set(r, "TextControlBorderBrush", s.Outline);
            Set(r, "TextControlPlaceholderForeground", s.OnSurfaceVariant);
            Set(r, "ComboBoxBackground", s.SurfaceContainerHigh);
            Set(r, "ComboBoxBackgroundPointerOver", Blend(s.SurfaceContainerHigh, s.OnSurface, 0.08));
            Set(r, "ComboBoxForeground", s.OnSurface);
            Set(r, "ComboBoxBorderBrush", s.Outline);
            Set(r, "ExpanderHeaderBackground", s.SurfaceContainer);
            Set(r, "ExpanderContentBackground", s.SurfaceContainerLow);
            Set(r, "InfoBarInformationalSeverityBackgroundBrush", s.SurfaceContainerHigh);
        }
        finally
        {
            _applying = false;
        }
    }

    private static void HookSystemChanges()
    {
        if (_hooked)
            return;
        _hooked = true;
        // SystemThemeWatcher re-applies WPF UI's own theme when Windows changes; put ours back on top.
        ApplicationThemeManager.Changed += (theme, _) =>
        {
            if (_applying)
                return;
            bool wantDark = ResolveIsDark();
            if (Mode == ModeSystem || (theme == ApplicationTheme.Dark) != wantDark)
                Application.Current?.Dispatcher.BeginInvoke(Apply);
        };
    }

    private static void Save()
    {
        if (!PersistChoices)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new AppearanceSettings(PaletteId, Mode)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Appearance still applies for this session if the file can't be written.
        }
    }

    private static void Set(ResourceDictionary r, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        r[key] = brush;
    }

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Color Blend(Color baseColor, Color overlay, double amount) => Color.FromRgb(
        (byte)Math.Round(baseColor.R + (overlay.R - baseColor.R) * amount),
        (byte)Math.Round(baseColor.G + (overlay.G - baseColor.G) * amount),
        (byte)Math.Round(baseColor.B + (overlay.B - baseColor.B) * amount));

    private sealed record AppearanceSettings(string Palette, string Mode);
}
