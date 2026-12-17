using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Framework.Utilities;

namespace MonoGame.PortableUI.Effects
{
    /// <summary>
    ///     Shaders of core visuals (<see cref="Controls.ProgressiveBlur"/>, the backdrop blur and liquid glass), embedded in this assembly so they work with
    ///     no install and no optional package. Each ships compiled for OpenGL (<c>.ogl</c>, DesktopGL and Android) and for
    ///     DirectX 11 (<c>.dx11</c>, WindowsDX); <see cref="Profile"/> picks the one of the running backend. Loaded once per
    ///     device; a shader that cannot load is reported once and its visual draws without it.
    /// </summary>
    internal static class CoreShaders
    {
        public const string ProgressiveBlur = "ProgressiveBlur";
        public const string Blur = "Blur";
        public const string LiquidGlass = "LiquidGlass";

        /// <summary>File suffix of the compiled shaders the running graphics backend reads: <c>dx11</c> or <c>ogl</c>.</summary>
        public static string Profile => PlatformInfo.GraphicsBackend == GraphicsBackend.DirectX ? "dx11" : "ogl";

        private static readonly ConditionalWeakTable<GraphicsDevice, Dictionary<string, Effect?>> Loaded = new();
        private static readonly HashSet<string> Reported = new();

        public static bool TryGet(GraphicsDevice device, string name, out Effect? effect)
        {
            var loaded = Loaded.GetValue(device, static _ => new Dictionary<string, Effect?>(StringComparer.Ordinal));
            if (!loaded.TryGetValue(name, out effect))
                loaded[name] = effect = Load(device, name);
            return effect != null;
        }

        private static Effect? Load(GraphicsDevice device, string name)
        {
            var resource = $"MonoGame.PortableUI.Shaders.{name}.{Profile}.mgfxo";
            try
            {
                using var stream = typeof(CoreShaders).Assembly.GetManifestResourceStream(resource);
                if (stream == null)
                {
                    Report(name, $"resource '{resource}' is missing");
                    return null;
                }
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return new Effect(device, memory.ToArray());
            }
            catch (Exception exception)
            {
                Report(name, exception.Message);
                return null;
            }
        }

        private static void Report(string name, string reason)
        {
            lock (Reported)
            {
                if (!Reported.Add(name))
                    return;
            }
            System.Diagnostics.Trace.TraceWarning($"MonoGame.PortableUI: shader '{name}' could not be loaded ({reason}); its visual draws without it.");
        }
    }
}
