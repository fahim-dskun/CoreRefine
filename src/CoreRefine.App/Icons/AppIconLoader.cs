using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoreRefine.Core;
using CoreRefine.Core.Models;

namespace CoreRefine.App.Icons;

/// <summary>
/// Loads installed applications' real icons off the UI thread and caches them for the session.
/// Win32 apps use the uninstall entry's DisplayIcon (exe, dll or ico), falling back to the main executable in the
/// install folder; Store apps use the logo image from their package. Nothing is written to disk.
/// </summary>
public static class AppIconLoader
{
    private const int IconPixels = 48;
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Gate = new(4);

    private static readonly string[] NonMainExecutableHints =
    [
        "unins", "uninstall", "setup", "install", "update", "crash", "report", "helper", "elevat", "service", "launcher-",
        "notification", "vc_redist", "redist", "dotnet", "squirrel"
    ];

    public static Task<ImageSource?> GetAsync(InstalledApplicationInfo app)
    {
        var key = $"{app.Id}|{app.IconPath}|{app.IconIndex}|{app.InstallLocation}";
        return Cache.GetOrAdd(key, _ => Task.Run(() => LoadAsync(app)));
    }

    public static Task<ImageSource?> GetExecutableAsync(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<ImageSource?>(null);

        return Cache.GetOrAdd("startup|" + path, _ => Task.Run(() => LoadFrom(path, 0)));
    }

    private static async Task<ImageSource?> LoadAsync(InstalledApplicationInfo app)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return LoadFrom(app.IconPath, app.IconIndex)
                   ?? (app.Kind == AppKind.MicrosoftStore ? null : LoadFrom(GuessMainExecutable(app), 0));
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static ImageSource? LoadFrom(string? path, int index)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" ? LoadImageFile(path) : LoadShellIcon(path, index);
    }

    private static ImageSource? LoadImageFile(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.DecodePixelWidth = IconPixels * 2;
            image.CacheOption = BitmapCacheOption.OnLoad; // read now so the file is not held open
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? LoadShellIcon(string path, int index)
    {
        IntPtr large = IntPtr.Zero, small = IntPtr.Zero;
        try
        {
            var size = (uint)((16 << 16) | IconPixels);
            if (SHDefExtractIcon(path, index, 0, out large, out small, size) != 0 || large == IntPtr.Zero)
                return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (large != IntPtr.Zero) DestroyIcon(large);
            if (small != IntPtr.Zero) DestroyIcon(small);
        }
    }

    /// <summary>Picks the app's main .exe from the top of its install folder when the uninstall entry names no icon.</summary>
    internal static string? GuessMainExecutable(InstalledApplicationInfo app)
    {
        var dir = app.InstallLocation?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return null;

        var candidates = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
            .Where(f => !NonMainExecutableHints.Any(h => Path.GetFileName(f).Contains(h, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (candidates.Count <= 1)
            return candidates.FirstOrDefault();

        var compactName = new string(app.Name.Where(char.IsLetterOrDigit).ToArray());
        var firstWord = app.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return candidates.FirstOrDefault(f => compactName.StartsWith(Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(f => firstWord.Length >= 3 &&
                                                 Path.GetFileNameWithoutExtension(f).Contains(firstWord, StringComparison.OrdinalIgnoreCase))
               ?? candidates.OrderByDescending(f => new FileInfo(f).Length).First();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIcon(string pszIconFile, int iIndex, uint uFlags,
        out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIconSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

/// <summary>
/// Attached property for an <see cref="Image"/>: <c>icons:AppIcon.App="{Binding}"</c> loads that app's icon.
/// Recycled list rows are handled: a late result is ignored when the row now shows another app.
/// </summary>
public static class AppIcon
{
    public static readonly DependencyProperty ExecutableProperty = DependencyProperty.RegisterAttached(
        "Executable", typeof(string), typeof(AppIcon), new PropertyMetadata(null, OnExecutableChanged));

    public static string? GetExecutable(DependencyObject d) => (string?)d.GetValue(ExecutableProperty);
    public static void SetExecutable(DependencyObject d, string? value) => d.SetValue(ExecutableProperty, value);

    private static async void OnExecutableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;

        image.Source = null;
        if (e.NewValue is not string path)
            return;

        var source = await AppIconLoader.GetExecutableAsync(path);
        if (string.Equals(GetExecutable(image), path, StringComparison.Ordinal))
            image.Source = source;
    }

    public static readonly DependencyProperty AppProperty = DependencyProperty.RegisterAttached(
        "App", typeof(InstalledApplicationInfo), typeof(AppIcon), new PropertyMetadata(null, OnAppChanged));

    public static InstalledApplicationInfo? GetApp(DependencyObject d) => (InstalledApplicationInfo?)d.GetValue(AppProperty);
    public static void SetApp(DependencyObject d, InstalledApplicationInfo? value) => d.SetValue(AppProperty, value);

    private static async void OnAppChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;

        image.Source = null;
        if (e.NewValue is not InstalledApplicationInfo app)
            return;

        var task = AppIconLoader.GetAsync(app);
        var source = task.IsCompleted ? task.Result : await task;
        if (ReferenceEquals(GetApp(image), app))
            image.Source = source;
    }
}
