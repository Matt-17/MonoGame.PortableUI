#if !ANDROID
using System;
using System.Runtime.InteropServices;

namespace MonoGame.PortableUI.Accessibility.Windows
{
    /// <summary>
    ///     The HWND behind <c>Game.Window.Handle</c>. On WindowsDX that is the handle itself, on DesktopGL it is an
    ///     <c>SDL_Window*</c> (MonoGame 3.8.5 and 3.8.6 ship SDL 2.32).
    /// </summary>
    internal static unsafe class GameWindowHandle
    {
        private const uint SdlInitVideo = 0x20;
        private const int SdlSysWmWindows = 1;

        /// <summary>The HWND, or zero when there is none (yet).</summary>
        public static nint Resolve(nint handle)
        {
            if (handle == 0)
                return 0;
            var hwnd = FromSdl(handle);
            if (hwnd != 0)
                return hwnd;
            return IsOwnWindow(handle) ? handle : FindSdlWindowOfThisThread();
        }

        /// <summary>Asks the SDL that MonoGame loaded. Never loads one: an SDL nobody started cannot know the window.</summary>
        private static nint FromSdl(nint window)
        {
            var library = NativeMethods.GetModuleHandle("SDL2.dll");
            if (library == 0
                || !NativeLibrary.TryGetExport(library, "SDL_WasInit", out var wasInit)
                || !NativeLibrary.TryGetExport(library, "SDL_GetVersion", out var getVersion)
                || !NativeLibrary.TryGetExport(library, "SDL_GetWindowWMInfo", out var getWindowInfo)
                // Without video SDL the handle is not one of its windows.
                || ((delegate* unmanaged[Cdecl]<uint, uint>)wasInit)(SdlInitVideo) == 0)
                return 0;

            // SDL_SysWMinfo: version (3 bytes), subsystem (int at 4), then a 64 byte union that starts with the HWND.
            var info = stackalloc byte[128];
            new Span<byte>(info, 128).Clear();
            ((delegate* unmanaged[Cdecl]<byte*, void>)getVersion)(info);
            if (((delegate* unmanaged[Cdecl]<nint, byte*, int>)getWindowInfo)(window, info) == 0 || *(int*)(info + 4) != SdlSysWmWindows)
                return 0;
            return *(nint*)(info + 8);
        }

        private static bool IsOwnWindow(nint hwnd)
        {
            if (!NativeMethods.IsWindow(hwnd))
                return false;
            NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
            return process == (uint)Environment.ProcessId;
        }

        private static nint FindSdlWindowOfThisThread()
        {
            var thread = NativeMethods.GetCurrentThreadId();
            nint hwnd = 0;
            while ((hwnd = NativeMethods.FindWindowEx(0, hwnd, "SDL_app", null)) != 0)
            {
                if (NativeMethods.GetWindowThreadProcessId(hwnd, out _) == thread)
                    return hwnd;
            }
            return 0;
        }
    }
}
#endif
