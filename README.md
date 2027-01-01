# MonoGame.PortableUI

[![NuGet](https://img.shields.io/nuget/v/MonoGame.PortableUI?label=NuGet)](https://www.nuget.org/packages/MonoGame.PortableUI)
[![CI](https://github.com/Matt-17/MonoGame.PortableUI/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/Matt-17/MonoGame.PortableUI/actions/workflows/ci.yml)
[![Publish NuGet](https://github.com/Matt-17/MonoGame.PortableUI/actions/workflows/release-nuget.yml/badge.svg)](https://github.com/Matt-17/MonoGame.PortableUI/actions/workflows/release-nuget.yml)
[![Release source](https://img.shields.io/badge/release%20source-master-blue)](https://github.com/Matt-17/MonoGame.PortableUI/tree/master)
[![License](https://img.shields.io/github/license/Matt-17/MonoGame.PortableUI?v=2)](https://github.com/Matt-17/MonoGame.PortableUI/blob/master/LICENSE.md)
[![Conderis](https://conderis.com/Matt-17/MonoGame-PortableUI/badge.svg?token=ULP5A9lsv-N6Qv6ut2__mA)](https://conderis.com/Matt-17/MonoGame-PortableUI)

MonoGame.PortableUI is a lightweight code-first UI layer for MonoGame. The modernized package line targets .NET 10 and multi-targets `net10.0` (MonoGame DesktopGL), `net10.0-windows` (MonoGame WindowsDX, DirectX 11) and `net10.0-android` (MonoGame.Framework.Android) so the same library serves desktop and Android clients. A game picks the backend through its own target framework: `net10.0` gets DesktopGL, `net10.0-windows` WindowsDX.

This branch removed the legacy PCL, Xamarin/PCL and WindowsDX project set; Android has now been reintroduced on the current MonoGame + .NET Android SDK toolchain (see `samples/MonoGame.PortableUI.Demo.Android`). DesktopGL remains the primary verified demo platform; iOS/other platforms can follow the same multi-targeting pattern.

## Quick Start

```powershell
dotnet tool restore
dotnet restore
dotnet build
dotnet test
dotnet run --project samples/MonoGame.PortableUI.Demo
```

Run the layout benchmarks manually when working on performance:

```powershell
dotnet run --project benchmarks/MonoGame.PortableUI.Benchmarks --configuration Release -- --filter *Layout*
```

To edit demo content:

```powershell
dotnet mgcb-editor samples/MonoGame.PortableUI.Demo/Content/Content.mgcb
```

## Theme Gallery

All themes below ship in the **CodeIX.PortableUI.Themes** add-on package (namespace `MonoGame.PortableUI.Themes`) (`PortableThemes.All`); the core library works completely without it. Each theme lives in its own file under `src/MonoGame.PortableUI.Themes/Themes/` and depends only on the core package - plus **CodeIX.PortableUI.Effects** for the ten themes with post effects or glass - so you can either reference the NuGet package (quick start) or copy a single theme file into your project and customize it — see [Themes/README.md](src/MonoGame.PortableUI.Themes/Themes/README.md).

**Optional effects:** shader visuals live in the **CodeIX.PortableUI.Effects** package (namespaces unchanged): post effects (`ScanlinePostEffect`, `CrtBarrelPostEffect`, `VignettePostEffect`, `FilmGrainPostEffect`, `BloomPostEffect`, `DotMatrixPostEffect`), backdrop blur and glass brushes (`FrostedGlassBrush`, `AcrylicBrush`, `LiquidGlassBrush`, `ShimmerGlassBrush`). Referencing it is enough - it installs itself when first used (`PortableEffects.Install()` does it explicitly). Without it the UI draws flat and needs no shaders.

Fonts cannot ship pre-built from NuGet, so the package carries them as content files. Three steps in your game:

1. Copy the files from the package's `ThemeContent/Fonts/` into your `Content/Fonts/` folder (`.ttf` + `.spritefont` + licenses).
2. Paste the blocks from `ThemeContent/themes-fonts.mgcb-snippet.txt` into your `Content.mgcb`.
3. Call `FontManager.LoadFonts(this, PortableThemes.FontNames.ToArray())` at startup.

Themes whose fonts are not built still render correctly with your default font (`FontManager` logs one warning per missing family). Details in the package's `ThemeContent/README.md`.

Regenerate the gallery images from the demo:

```powershell
dotnet run --project samples/MonoGame.PortableUI.Demo -- --screenshot docs/themes --screenshot-screen controls
```

The `default` theme shows the library's built-in styling when no theme is applied; the `demo` theme is the demo's own [`DemoTheme.cs`](samples/MonoGame.PortableUI.Demo/DemoTheme.cs), a commented template for writing your own theme with just the core package:

| Default (no theme) | Demo Theme (template) |
|---|---|
| ![Default](docs/themes/default.png) | ![Demo Theme](docs/themes/demo.png) |

| C64 | Game Boy | NES | Mac 1-bit |
|---|---|---|---|
| ![C64](docs/themes/c64.png) | ![Game Boy](docs/themes/gameboy.png) | ![NES](docs/themes/nes.png) | ![Mac 1-bit](docs/themes/mac1bit.png) |

| DOS | Norton | Phosphor | Amber |
|---|---|---|---|
| ![DOS](docs/themes/dos.png) | ![Norton](docs/themes/norton.png) | ![Phosphor](docs/themes/phosphor.png) | ![Amber](docs/themes/amber.png) |

| Amiga | Windows 95 | Mac OS 9 | NeXTSTEP |
|---|---|---|---|
| ![Amiga](docs/themes/amiga.png) | ![Windows 95](docs/themes/win95.png) | ![Mac OS 9](docs/themes/macos9.png) | ![NeXTSTEP](docs/themes/nextstep.png) |

| BeOS | Luna | Aqua | Aero |
|---|---|---|---|
| ![BeOS](docs/themes/beos.png) | ![Luna](docs/themes/luna.png) | ![Aqua](docs/themes/aqua.png) | ![Aero](docs/themes/aero.png) |

| Metro | Fluent | Material | Frosted Glass |
|---|---|---|---|
| ![Metro](docs/themes/metro.png) | ![Fluent](docs/themes/fluent.png) | ![Material](docs/themes/material.png) | ![Frosted Glass](docs/themes/glass.png) |

| Liquid Glass | Aurora | Terminal | Studio |
|---|---|---|---|
| ![Liquid Glass](docs/themes/liquid.png) | ![Aurora](docs/themes/aurora.png) | ![Terminal](docs/themes/terminal.png) | ![Studio](docs/themes/studio.png) |

| Cyberpunk | Vaporwave | Nord | Dracula |
|---|---|---|---|
| ![Cyberpunk](docs/themes/cyberpunk.png) | ![Vaporwave](docs/themes/vaporwave.png) | ![Nord](docs/themes/nord.png) | ![Dracula](docs/themes/dracula.png) |

| Solarized Light | Solarized Dark | Gruvbox | Parchment |
|---|---|---|---|
| ![Solarized Light](docs/themes/solarized-light.png) | ![Solarized Dark](docs/themes/solarized-dark.png) | ![Gruvbox](docs/themes/gruvbox.png) | ![Parchment](docs/themes/parchment.png) |

| LCARS | E-Ink | Neumorphism | Brutalist |
|---|---|---|---|
| ![LCARS](docs/themes/lcars.png) | ![E-Ink](docs/themes/eink.png) | ![Neumorphism](docs/themes/neumorphic.png) | ![Brutalist](docs/themes/brutalist.png) |

Game UI themes:

| Sci-Fi HUD | Dark Fantasy RPG | Cozy Casual |
|---|---|---|
| ![Sci-Fi HUD](docs/themes/scifi.png) | ![Dark Fantasy RPG](docs/themes/fantasy.png) | ![Cozy Casual](docs/themes/cozy.png) |

| Tactical Ops | Phantom Strike |
|---|---|
| ![Tactical Ops](docs/themes/tactical.png) | ![Phantom Strike](docs/themes/phantom.png) |

## Small API Examples

Initialize the screen engine from your `Game`. By default, PortableUI tracks the MonoGame viewport and keeps the layout in sync with the window:

```csharp
private ScreenEngine? _screenEngine;

protected override void Initialize()
{
    _screenEngine = ScreenEngine.Initialize(this);
    base.Initialize();
}

protected override void LoadContent()
{
    FontManager.LoadFonts(this, "Segoe", "default");
    _screenEngine?.NavigateToScreen(new MainScreen());
}
```

If your UI uses a virtual coordinate space instead of the actual backbuffer size, switch to manual sizing:

```csharp
protected override void Initialize()
{
    _screenEngine = ScreenEngine.Initialize(this, new ScreenEngineOptions
    {
        ScreenSizeMode = ScreenSizeMode.Manual
    });
    _screenEngine.SetScreenSize(1280, 720);
    base.Initialize();
}
```

Desktop hosts can opt into system clipboard support through the engine options:

```csharp
_screenEngine = ScreenEngine.Initialize(this, new ScreenEngineOptions
{
    ClipboardService = OperatingSystem.IsWindows() ? new WindowsClipboardService() : NullClipboardService.Instance
});
```

Build screens with code-first controls:

```csharp
public sealed class MainScreen : Screen
{
    public MainScreen()
    {
        BackgroundBrush = Color.Black;

        var layout = new Grid
        {
            Margin = 16,
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition()
            }
        };

        layout.AddChild(new TextBlock
        {
            Text = "Inventory",
            TextColor = Color.White,
            TextSize = 18
        });

        var stack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 12) };
        var save = new TextButton("Save") { Height = 40, BackgroundBrush = Color.White };
        save.Click += (_, _) => ScreenEngine?.NavigateToScreen(new DetailsScreen());
        stack.AddChild(save);

        layout.AddChild(stack, row: 1);
        Content = layout;
    }
}
```

Handle text input and selection events:

```csharp
var textBox = new TextBox { HintText = "Player name", MaxLength = 24, Height = 36 };
textBox.TextChanged += (_, args) => Console.WriteLine(args.NewText);
textBox.SelectAll();

var password = new TextBox { HintText = "Password", PasswordChar = '*', Height = 36 };

var notes = new TextBox { HintText = "Notes", IsMultiline = true, Height = 96 };
notes.EnterPressed += (_, _) => Console.WriteLine("Submitted with Ctrl+Enter");

var combo = new ComboBox { Height = 36 };
combo.Items.Add("Compact");
combo.Items.Add("Touch");
combo.SelectionChanged += (_, _) => Console.WriteLine(combo.SelectedItem);
combo.SelectedIndex = 0;

// Sortable, scrollable table with typed columns (Auto/Absolute/star widths),
// click-to-sort headers, draggable column edges, selection and cell templates.
var grid = new DataGrid { Height = 240 };
grid.Columns.Add(new DataGridColumn { Header = "Name", CellText = i => ((Ship)i).Name, SortKey = i => ((Ship)i).Name });
grid.Columns.Add(new DataGridColumn
{
    Header = "Price",
    Width = new GridLength(90, GridLengthUnit.Absolute),
    CellAlignment = TextAlignment.Right,
    CellText = i => ((Ship)i).Price.ToString("N2"),
    SortKey = i => ((Ship)i).Price
});
grid.Items.AddRange(ships);
grid.Refresh();
grid.SortBy(grid.Columns[0], ascending: true);
grid.SelectionChanged += (_, _) => Console.WriteLine(grid.SelectedItem);
```

## Screen Readers

Controls describe themselves to screen readers: role, name (caption, tooltip or hint text), value and state, in the order of the keyboard focus. On Windows (DesktopGL and WindowsDX, trimmed apps included) one line connects Narrator, NVDA, JAWS and other UI Automation clients; on Linux and macOS it does nothing:

```csharp
_screenEngine = ScreenEngine.Initialize(this);
WindowsAccessibilityBridge.TryAttach(this, _screenEngine);
```

`AndroidAccessibilityBridge` does the same for TalkBack. Add what a control cannot know by itself:

```csharp
iconButton.Accessibility.Label = "Delete save";
iconButton.Accessibility.Hint = "Asks before it deletes";
title.Accessibility.HeadingLevel = 1;
score.Accessibility.IsLiveRegion = true;   // read out when its text changes
ornament.Accessibility.IsHidden = true;
```

The tree is built only while a reader listens (`IsScreenReaderActive`), so leave the bridge attached.

## Projects

- `src/MonoGame.PortableUI` contains the library (multi-targeted `net10.0` + `net10.0-windows` + `net10.0-android`).
- `samples/MonoGame.PortableUI.Demo` contains the DesktopGL demo and MGCB content.
- `samples/MonoGame.PortableUI.Demo.Android` contains a minimal Android host (activity + manifest) that runs the same controls on device/emulator. Android hosts must pin the back buffer to the real display size (`PreferredBackBufferWidth/Height` from `Resources.DisplayMetrics`); otherwise MonoGame's density-scaled default back buffer diverges from the GL surface and clips text drawn in content-tight controls (buttons, list rows). See `AndroidDemoGame`.
- `benchmarks/MonoGame.PortableUI.Benchmarks` contains BenchmarkDotNet layout and visual-tree baselines.
- `tests/MonoGame.PortableUI.Tests` contains windowless regression tests for layout, state, input and composite controls.
- `docs/issues.md` maps the historical GitHub issue backlog to fixes, tests or obsolete platform notes.

## Fonts

The demo bundles only free, open-licensed fonts (SIL OFL 1.1, CC BY-SA 4.0 — all usable in
commercial projects; no proprietary system fonts are redistributed). The full per-font list with
authors, licenses and sources lives in [docs/FONTS.md](docs/FONTS.md).
The MIT license covers the MonoGame.PortableUI source code only; the bundled fonts keep their own
licenses.

## Packaging

The package ID remains `MonoGame.PortableUI`. Packaging is SDK-based and uses modern NuGet metadata:

- `PackageLicenseExpression=MIT`
- `PackageReadmeFile=README.md`
- repository metadata and SourceLink
- symbol packages via `.snupkg`

The project file uses `0.0.0-local` as a local fallback. Published package versions are derived from release tags such as `v0.2.0-alpha.1`.

## Release Flow

`master` is the release source; releases are tags on `master`.

1. Merge changes into `master`.
2. Create a tag such as `v0.2.0-alpha.2`.
3. GitHub Actions derives the package version from the tag, then builds, tests and packs.
4. The NuGet publish workflow uses Trusted Publishing for tags.
5. NuGet.org still needs the one-time trusted publisher setup for this repository, `release-nuget.yml` workflow file and `NuGet` environment.
