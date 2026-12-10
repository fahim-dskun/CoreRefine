# UI guidelines

CoreRefine uses a Material 3 design system on top of WPF and WPF-UI. Users pick one of three color themes (Ocean blue, Expressive purple, Teal) and a mode (follow Windows, Light, Dark) in **Settings**. Every screen must look right and stay readable in **all six combinations**. These rules apply to every contributor, human or AI agent.

The design system lives in [`src/CoreRefine.App/Theming/`](../src/CoreRefine.App/Theming):

| File | What it holds |
|---|---|
| `MaterialPalettes.cs` | The color schemes (light and dark per theme) and corner-radius sets. The only place colors are defined. |
| `MaterialThemeManager.cs` | Applies the theme at runtime, saves the choice, follows Windows light/dark, and maps WPF-UI brush keys onto the palette. |
| `Material.xaml` | Reusable styles and templates: type scale, cards, buttons, chips, nav items, switch, progress, app icon tile, focus ring. |
| `Converters.cs` | Small converters used by those styles. |

App icon loading lives in [`src/CoreRefine.App/Icons/AppIconLoader.cs`](../src/CoreRefine.App/Icons/AppIconLoader.cs).

## The rules

1. **Never hard-code a color.** No hex values, `Colors.*`, `Brushes.*` or named colors in XAML or C# UI code. Use a role brush with `DynamicResource`, for example `Foreground="{DynamicResource M3.OnSurfaceVariant}"`. Hard-coded colors break at least one theme or mode.
2. **Always `DynamicResource` for theme resources** (brushes and `M3.Shape.*`). `StaticResource` is fine for styles, templates and converters, but a brush bound with `StaticResource` will not update when the user switches theme.
3. **Use the existing styles before writing new ones.** If a control needs a look that no style covers, add a style to `Material.xaml` and use it by key. Do not restyle a control inline on one page.
4. **Do not use `Opacity` to make text secondary.** Use `M3.OnSurfaceVariant` (or `M3.Text.BodySecondary`). Faded text fails contrast in some themes.
5. **Minimum text size is 13 px.** Body text is 15 px.
6. **Keep WCAG 2.0 AA.** Pair every background role with its matching "On" role, never another one (see the table below). Text needs 4.5:1 contrast; this is only guaranteed for those pairs.
7. **Never use color alone to carry meaning.** Status needs a word too ("Off", "Starts at sign-in", "Preview only"), not just a green or red dot.
8. **Every interactive element is reachable and named.** Keep keyboard focus working (the styles already show `M3.FocusVisual`). Give `TextBox`, `ComboBox`, `ListView`, `ItemsControl` and `ProgressBar` an `AutomationProperties.Name`; [`AccessibilityXamlTests`](../tests/CoreRefine.Tests/AccessibilityXamlTests.cs) enforces this. List rows need a readable name too, or screen readers read the bound object's type: set `AutomationProperties.Name` in the list's `ItemContainerStyle`, targeting `ListViewItem` for a `ListView` and `ContentPresenter` for an `ItemsControl`. Icon-only buttons need a name too.
9. **Write plain language.** Short sentences, sentence case for headings and buttons ("Open install folder", not "Open Install Folder"). Say what will happen and that changes are reviewed before they are applied.
10. **Check all themes before you open a PR** (see [Verifying a UI change](#verifying-a-ui-change)).

## Color roles

Brush keys are `M3.<Role>`. The palette sets them at runtime; `Material.xaml` only holds defaults so the designer renders.

| Background role | Text and icons on it | Use for |
|---|---|---|
| `M3.Surface` | `M3.OnSurface`, `M3.OnSurfaceVariant` | Window and page background |
| `M3.SurfaceContainerLow` | `M3.OnSurface`, `M3.OnSurfaceVariant` | Sidebar, empty states |
| `M3.SurfaceContainer` | `M3.OnSurface`, `M3.OnSurfaceVariant` | Cards, lists |
| `M3.SurfaceContainerHigh` | `M3.OnSurface`, `M3.OnSurfaceVariant` | Raised elements inside cards, hover fills |
| `M3.Primary` | `M3.OnPrimary` | The one main action on a screen (filled button), selected controls |
| `M3.PrimaryContainer` | `M3.OnPrimaryContainer` | Hero card (one per page at most) |
| `M3.SecondaryContainer` | `M3.OnSecondaryContainer` | Selected nav item, tonal buttons, selected chips, positive status chips |
| — | `M3.Outline` | Borders of outlined buttons and chips, unchecked controls |
| — | `M3.OutlineVariant` | Dividers |
| — | `M3.Success`, `M3.Warning`, `M3.Error` | Status accents, always with a text label |

Overlays: `M3.HoverOverlay` and `M3.PressedOverlay` for state layers, `M3.FocusRing` for keyboard focus.

Existing WPF-UI controls (text boxes, combo boxes, expanders, check boxes) follow the palette automatically because `MaterialThemeManager` overrides their brush keys. If you use a WPF-UI control whose colors look off, add its brush keys to `MaterialThemeManager.Apply` instead of restyling it locally.

## Shapes

Use `{DynamicResource M3.Shape.Chip}` (chips, small elements), `M3.Shape.Medium` (cards) and `M3.Shape.Large` (sidebar, hero card). The Expressive purple theme uses rounder values, so never hard-code these radii. Pill buttons and nav items use a fixed radius equal to half their height (22 for the 44 px height); WPF draws a larger radius as an ellipse.

## Components

| Need | Use |
|---|---|
| Page title | `TextBlock` with `M3.Text.Display`, followed by a one-line `M3.Text.BodySecondary` description |
| Section heading | `M3.Text.Title` (or `M3.Text.TitleSmall` inside a card) |
| Body / secondary / small text | `M3.Text.Body`, `M3.Text.BodySecondary`, `M3.Text.Caption` (13 px) |
| Field label | `M3.Text.Label` |
| Big number in a stat card | `M3.Text.Stat` |
| Content group | `Border` with `M3.Card`; `M3.Card.Outlined` for low emphasis; `M3.Card.Hero` for the page's main call to action |
| Main action (one per area) | `ui:Button` with `M3.Button.Filled` |
| Other actions | `M3.Button.Tonal`; `M3.Button.Outlined` or `M3.Button.Text` for lower emphasis; `M3.Button.OutlinedOnContainer` on a hero card |
| Shortcut links / suggestions | `M3.Chip.Assist` |
| One-of-many choice | `RadioButton` with `M3.Chip.Filter`, or `M3.ChoiceCard` for large visual choices |
| On/off setting | `CheckBox` with `M3.Switch` |
| Progress | `ProgressBar` with `M3.LinearProgress` |
| Icon in a tinted square | `Border` with `M3.IconTile` around a `ui:SymbolIcon` |
| Installed app icon | `<ContentPresenter Content="{Binding}" ContentTemplate="{StaticResource M3.AppIcon}" />`, where the content is an `InstalledApplicationInfo` |
| Label pill (for example "Can undo") | `<Border Style="{StaticResource M3.Tag}"><TextBlock Text="Can undo" /></Border>`, or `M3.Tag.Accent` for emphasis. Always put words inside |
| Sidebar entry | `ui:Button` with `M3.NavItem`, an `Icon`, and `CommandParameter` set to the section name |

Lists use the window's implicit `ListView` and `ItemsControl` styles: full-width rows on `M3.SurfaceContainer`, and an automatic "Nothing to show yet" message when empty. Do not override their background or template per page.

Icons come from WPF-UI's Fluent `SymbolRegular` set (`ui:SymbolIcon Symbol="..."`). Do not add icon fonts or image files for UI chrome.

## Writing for people who don't know Windows internals

The app is for everyone, not only technical users. Home runs one check-up and the flow goes: Home → What we found → Exactly what changes → All done, with undo. The code is in `ViewModels/MainViewModel.Checkup.cs` and `ViewModels/CheckupModels.cs`, and the wording is in `PlainLanguage`.

- Use everyday words. Write "Leftover files", not "temporary files" or "cache"; "Saved website data", not "browser cache"; "Old error reports", not "crash dumps"; "Windows setting", not "registry value"; "Safe folder", not "quarantine"; "Windows will ask for permission", not "requires elevation"; "Show me exactly what changes", not "dry-run".
- Only show numbers the engine measured. Never invent speed-ups, percentages or health scores.
- Say "Can undo" only when the rule really has a recovery path (`Reversible` in the catalog), and "Can't undo" otherwise.
- Keep the technical name one step away. The details screen shows it in small monospace text, so nothing is hidden.
- Before anything changes, say what will happen and what is never touched. Afterwards, list each change with its own Undo.

## Adding a color theme

1. Add a `MaterialPalette` to `MaterialPalettes.cs` with both a light and a dark `MaterialColorScheme`. Generate the values with the Material 3 theme builder from one source color, and check that each background/"On" pair from the table above reaches 4.5:1.
2. Add it to `MaterialPalettes.All`.
3. Add a `M3.ChoiceCard` for it in the Settings page's Color theme group (copy an existing card and change the swatches and `ConverterParameter`).

## Writing code that touches theming

- Read the current theme through `MaterialThemeManager` (`PaletteId`, `Mode`, `IsDark`); change it only with `SetPalette` and `SetMode`.
- Do not call `ApplicationThemeManager.Apply` or `ApplicationAccentColorManager.Apply` from anywhere else; it would overwrite the palette.
- Load images off the UI thread and `Freeze()` them before handing them to the UI, as `AppIconLoader` does.

## Verifying a UI change

1. Build and run the tests:

   ```powershell
   dotnet build CoreRefine.sln -c Debug
   dotnet test CoreRefine.sln -c Debug --no-build
   ```

2. Render every page to PNG files and look at the pages you changed:

   ```powershell
   src\CoreRefine.App\bin\Debug\net10.0-windows\CoreRefine.App.exe --verify-render "$env:TEMP\corerefine-render"
   ```

   The render uses the saved theme from `%LOCALAPPDATA%\CoreRefine\appearance.json` (for example `{"Palette":"Teal","Mode":"Light"}`) and never changes it. Check at least one light and one dark mode, and the Expressive purple theme for anything with rounded shapes.

3. In the running app, switch theme and mode in Settings and confirm your page updates without a restart. Tab through it with the keyboard.

4. Attach sanitized screenshots to the pull request.
