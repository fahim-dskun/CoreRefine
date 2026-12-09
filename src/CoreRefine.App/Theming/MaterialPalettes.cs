using System.Windows.Media;

namespace CoreRefine.App.Theming;

/// <summary>Material 3 color roles for one palette in one mode. Every "On*" color is chosen to reach at least 4.5:1 against its pair.</summary>
public sealed record MaterialColorScheme(
    Color Primary, Color OnPrimary,
    Color PrimaryContainer, Color OnPrimaryContainer,
    Color SecondaryContainer, Color OnSecondaryContainer,
    Color Surface, Color SurfaceContainerLow, Color SurfaceContainer, Color SurfaceContainerHigh,
    Color OnSurface, Color OnSurfaceVariant,
    Color Outline, Color OutlineVariant,
    Color Success, Color Warning, Color Error);

/// <summary>Corner radii. The expressive palette uses rounder shapes.</summary>
public sealed record MaterialShapes(double Chip, double Medium, double Large);

public sealed record MaterialPalette(string Id, string DisplayName, string Description,
    MaterialColorScheme Dark, MaterialColorScheme Light, MaterialShapes Shapes);

public static class MaterialPalettes
{
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static readonly MaterialShapes Standard = new(8, 20, 28);
    private static readonly MaterialShapes Expressive = new(20, 28, 40);

    public static readonly MaterialPalette Blue = new("Blue", "Ocean blue", "Calm and balanced. The default.",
        Dark: new(C("#A8C8FF"), C("#05305F"), C("#254777"), C("#D6E3FF"), C("#3E4759"), C("#DAE2F9"),
            C("#111318"), C("#191C20"), C("#1D2024"), C("#282A2F"), C("#E2E2E9"), C("#C4C6D0"),
            C("#8E9099"), C("#44474E"), C("#9CD67D"), C("#F2C26B"), C("#FFB4AB")),
        Light: new(C("#415F91"), C("#FFFFFF"), C("#D6E3FF"), C("#001B3E"), C("#DAE2F9"), C("#131C2B"),
            C("#F9F9FF"), C("#F3F3FA"), C("#EDEDF4"), C("#E7E8EE"), C("#191C20"), C("#44474E"),
            C("#74777F"), C("#C4C6D0"), C("#3B6939"), C("#7A5900"), C("#BA1A1A")),
        Standard);

    public static readonly MaterialPalette Purple = new("Purple", "Expressive purple", "Bolder color and rounder shapes.",
        Dark: new(C("#D4BBFF"), C("#3A2069"), C("#523E7F"), C("#EBDDFF"), C("#4A4458"), C("#E8DEF8"),
            C("#141218"), C("#1D1B20"), C("#211F26"), C("#2B2930"), C("#E6E0E9"), C("#CAC4D0"),
            C("#938F99"), C("#49454F"), C("#9CD67D"), C("#F2C26B"), C("#FFB4AB")),
        Light: new(C("#65558F"), C("#FFFFFF"), C("#E9DDFF"), C("#22005D"), C("#E8DEF8"), C("#1D192B"),
            C("#FEF7FF"), C("#F7F2FA"), C("#F3EDF7"), C("#ECE6F0"), C("#1D1B20"), C("#49454F"),
            C("#79747E"), C("#CAC4D0"), C("#3B6939"), C("#7A5900"), C("#BA1A1A")),
        Expressive);

    public static readonly MaterialPalette Teal = new("Teal", "Teal", "Fresh and soft on the eyes.",
        Dark: new(C("#82D5C8"), C("#003731"), C("#005048"), C("#9EF2E4"), C("#334B47"), C("#CCE8E2"),
            C("#0E1513"), C("#161D1B"), C("#1A211F"), C("#252B29"), C("#DDE4E1"), C("#BFC9C5"),
            C("#899390"), C("#3F4946"), C("#9CD67D"), C("#F2C26B"), C("#FFB4AB")),
        Light: new(C("#006A60"), C("#FFFFFF"), C("#9EF2E4"), C("#00201C"), C("#CCE8E2"), C("#051F1C"),
            C("#F4FBF8"), C("#EEF5F2"), C("#E9EFEC"), C("#E3EAE7"), C("#171D1B"), C("#3F4946"),
            C("#6F7976"), C("#BEC9C5"), C("#3B6939"), C("#7A5900"), C("#BA1A1A")),
        Standard);

    public static IReadOnlyList<MaterialPalette> All { get; } = [Blue, Purple, Teal];

    public static MaterialPalette Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Blue;
}
