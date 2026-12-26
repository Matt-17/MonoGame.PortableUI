using System;

namespace MonoGame.PortableUI.Demo
{
    public sealed class DemoRunOptions
    {
        public DemoThemePreset InitialThemePreset { get; init; } = DemoThemeRegistry.Default;
        public string? ScreenshotDirectory { get; init; }
        public string ScreenshotScreen { get; init; } = "controls";
        /// <summary>Optional overlay in screenshots: modal, sheet or toast.</summary>
        public string? ScreenshotOverlay { get; init; }
        public bool IsScreenshotMode => !string.IsNullOrWhiteSpace(ScreenshotDirectory);

        /// <summary>--layout-scale 2: screenshots rendered at 2x pixels for the same layout (HiDPI check).</summary>
        public float LayoutScale { get; init; } = 1f;

        /// <summary>--layout-rounding: screenshots laid out in whole pixels (<see cref="ScreenEngineOptions.UseLayoutRounding"/>).</summary>
        public bool LayoutRounding { get; init; }

        /// <summary>--screenshot-themes win95,luna: only render these theme ids.</summary>
        public string[]? ScreenshotThemes { get; init; }

        /// <summary>--screenshot-cursor 400,300: draw the theme's software pointer there.</summary>
        public PortableUI.Common.PointF? ScreenshotCursor { get; init; }

        /// <summary>--screenshot-tabs 3: press Tab that often before capturing (shows a focus ring).</summary>
        public int ScreenshotTabs { get; init; }

        /// <summary>--benchmark-themes out.csv: frame time and draw calls per theme.</summary>
        public string? BenchmarkFile { get; init; }

        /// <summary>--benchmark-surfaces out.csv [--surface-count 100]: cost of hosting many UISurfaces.</summary>
        public string? SurfaceBenchmarkFile { get; init; }

        /// <summary>--benchmark-garbage out.csv: managed bytes allocated per frame, per theme and tab, idle and with a moving pointer.</summary>
        public string? GarbageBenchmarkFile { get; init; }

        /// <summary>--benchmark-navigation out.csv: frame times while never-seen pages slide or fade in.</summary>
        public string? NavigationBenchmarkFile { get; init; }

        /// <summary>--benchmark-scale out.csv: frame times while a shadowed card (solid, gradient, glass) scales.</summary>
        public string? ScaleBenchmarkFile { get; init; }

        public int SurfaceCount { get; init; } = 100;

        /// <summary>--record-motion dir: renders the Motion tab playing its demos as numbered PNG frames (30 fps).</summary>
        public string? MotionRecordDirectory { get; init; }

        /// <summary>--record-timeline transitions / enterexit / rotation / flip / hero / screens: records the implicit-transition demo (with a scripted pointer), the enter/exit cards, the rotation and skew demos, the layout transitions, the shared-element flight or every screen transition instead.</summary>
        public string? MotionRecordTimeline { get; init; }

        /// <summary>--sound-test: builds the synthesized UI sound sets, plays each sound once and exits.</summary>
        public bool SoundTest { get; init; }

        /// <summary>--mute: the demo starts without UI sounds.</summary>
        public bool Mute { get; init; }

        /// <summary>--sprite-fonts: themes draw with their baked SpriteFonts instead of the runtime TTF fonts.</summary>
        public bool SpriteFonts { get; init; }

        public static DemoRunOptions Parse(string[]? args)
        {
            // --text-scale 1.5 sets the app text size (TextScaling.AppScale) before anything is built.
            if (float.TryParse(TryParseValue(args, "--text-scale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var textScale))
                MonoGame.PortableUI.Text.TextScaling.AppScale = textScale;

            // --language de switches the demo's Localizer before the screens are built.
            var language = TryParseValue(args, "--language");
            if (!string.IsNullOrWhiteSpace(language))
                MonoGame.PortableUI.Localization.Localizer.Default.Language = language;

            return new DemoRunOptions
            {
                InitialThemePreset = DemoThemeRegistry.ResolveStartupTheme(args),
                ScreenshotDirectory = TryParseValue(args, "--screenshot"),
                ScreenshotScreen = TryParseValue(args, "--screenshot-screen") ?? "controls",
                ScreenshotOverlay = TryParseValue(args, "--screenshot-overlay"),
                BenchmarkFile = TryParseValue(args, "--benchmark-themes"),
                SurfaceBenchmarkFile = TryParseValue(args, "--benchmark-surfaces"),
                NavigationBenchmarkFile = TryParseValue(args, "--benchmark-navigation"),
                ScaleBenchmarkFile = TryParseValue(args, "--benchmark-scale"),
                GarbageBenchmarkFile = TryParseValue(args, "--benchmark-garbage"),
                MotionRecordDirectory = TryParseValue(args, "--record-motion"),
                MotionRecordTimeline = TryParseValue(args, "--record-timeline"),
                SoundTest = args != null && Array.IndexOf(args, "--sound-test") >= 0,
                Mute = args != null && Array.IndexOf(args, "--mute") >= 0,
                SpriteFonts = args != null && Array.IndexOf(args, "--sprite-fonts") >= 0,
                LayoutRounding = args != null && Array.IndexOf(args, "--layout-rounding") >= 0,
                SurfaceCount = int.TryParse(TryParseValue(args, "--surface-count"), out var surfaceCount) && surfaceCount > 0 ? surfaceCount : 100,
                ScreenshotTabs = int.TryParse(TryParseValue(args, "--screenshot-tabs"), out var tabs) ? tabs : 0,
                ScreenshotCursor = ParsePoint(TryParseValue(args, "--screenshot-cursor")),
                ScreenshotThemes = TryParseValue(args, "--screenshot-themes")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                LayoutScale = float.TryParse(TryParseValue(args, "--layout-scale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var layoutScale) && layoutScale > 0 ? layoutScale : 1f
            };
        }

        private static string? TryParseValue(string[]? args, string name)
        {
            if (args == null)
                return null;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase))
                    return i + 1 < args.Length ? args[i + 1] : null;

                var prefix = name + "=";
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return arg.Substring(prefix.Length);
            }

            return null;
        }

        private static PortableUI.Common.PointF? ParsePoint(string? value)
        {
            var parts = value?.Split(',');
            if (parts is not { Length: 2 })
                return null;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return float.TryParse(parts[0], System.Globalization.NumberStyles.Float, culture, out var x)
                && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, culture, out var y)
                ? new PortableUI.Common.PointF(x, y)
                : null;
        }
    }
}
