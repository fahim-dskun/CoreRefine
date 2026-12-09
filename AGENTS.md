# Instructions for AI coding agents

Read [CONTRIBUTING.md](CONTRIBUTING.md) for build, test and pull request steps, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the code map. Changes to rules, Windows state, quarantine or undo also need [docs/SAFETY_MODEL.md](docs/SAFETY_MODEL.md).

## UI work

Before changing any XAML or UI code in `src/CoreRefine.App`, read [docs/UI_GUIDELINES.md](docs/UI_GUIDELINES.md) and follow it. The essentials:

- The app has a Material 3 design system in `src/CoreRefine.App/Theming/` with three user-selectable color themes, each in light and dark. Every change must work in all of them.
- Never hard-code colors. Use the `M3.*` role brushes with `DynamicResource` (for example `{DynamicResource M3.OnSurfaceVariant}`), paired as the guidelines' color-role table shows.
- Use the existing styles in `Theming/Material.xaml` (`M3.Text.*`, `M3.Card*`, `M3.Button.*`, `M3.Chip.*`, `M3.NavItem`, `M3.Switch`, `M3.LinearProgress`, `M3.AppIcon`). Add a new shared style there rather than styling one page inline.
- No `Opacity` for secondary text, no text below 13 px, no meaning carried by color alone.
- Keep accessibility: `AutomationProperties.Name` on inputs, lists and progress bars, working keyboard focus. `AccessibilityXamlTests` must pass.
- Verify with `dotnet test` and the `--verify-render` command described in the guidelines, in at least one light and one dark theme.
