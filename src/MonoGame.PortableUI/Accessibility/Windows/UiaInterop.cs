#if !ANDROID
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace MonoGame.PortableUI.Accessibility.Windows
{
    // The provider side of UI Automation (UIAutomationCore.h), declared by hand: the net10.0 target cannot
    // reference WPF's UIAutomationProvider, and a trimmed app has no built-in COM interop. Everything here is
    // source generated and blittable. Method order is the vtable order of the native interfaces.

    [GeneratedComInterface]
    [Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
    internal partial interface IRawElementProviderSimple
    {
        int GetProviderOptions();
        /// <summary>An IUnknown with a reference for the caller, or zero.</summary>
        nint GetPatternProvider(int patternId);
        UiaVariant GetPropertyValue(int propertyId);
        /// <summary>An IRawElementProviderSimple with a reference for the caller, or zero.</summary>
        nint GetHostRawElementProvider();
    }

    [GeneratedComInterface]
    [Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
    internal partial interface IRawElementProviderFragment
    {
        IRawElementProviderFragment? Navigate(int direction);
        /// <summary>A SAFEARRAY of int the caller frees, or zero.</summary>
        nint GetRuntimeId();
        UiaRect GetBoundingRectangle();
        nint GetEmbeddedFragmentRoots();
        void SetFocus();
        IRawElementProviderFragmentRoot GetFragmentRoot();
    }

    [GeneratedComInterface]
    [Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
    internal partial interface IRawElementProviderFragmentRoot
    {
        IRawElementProviderFragment? ElementProviderFromPoint(double x, double y);
        IRawElementProviderFragment? GetFocus();
    }

    [GeneratedComInterface]
    [Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
    internal partial interface IInvokeProvider
    {
        void Invoke();
    }

    [GeneratedComInterface]
    [Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892")]
    internal partial interface IToggleProvider
    {
        void Toggle();
        int GetToggleState();
    }

    [GeneratedComInterface]
    [Guid("2acad808-b2d4-452d-a407-91ff1ad167b2")]
    internal partial interface ISelectionItemProvider
    {
        void Select();
        void AddToSelection();
        void RemoveFromSelection();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetIsSelected();
        nint GetSelectionContainer();
    }

    [GeneratedComInterface]
    [Guid("36dc7aef-33e6-4691-afe1-2be7274b3d33")]
    internal partial interface IRangeValueProvider
    {
        void SetValue(double value);
        double GetValue();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetIsReadOnly();
        double GetMaximum();
        double GetMinimum();
        double GetLargeChange();
        double GetSmallChange();
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("c7935180-6fb3-4201-b174-7df73adbf64a")]
    internal partial interface IValueProvider
    {
        void SetValue(string? value);
        [return: MarshalAs(UnmanagedType.BStr)]
        string GetValue();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetIsReadOnly();
    }

    [GeneratedComInterface]
    [Guid("d847d3a5-cab0-4a98-8c32-ecb45c59ad24")]
    internal partial interface IExpandCollapseProvider
    {
        void Expand();
        void Collapse();
        int GetExpandCollapseState();
    }

    [GeneratedComInterface]
    [Guid("2360c714-4bf1-4b26-ba65-9b21316127eb")]
    internal partial interface IScrollItemProvider
    {
        void ScrollIntoView();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct UiaRect
    {
        public double Left;
        public double Top;
        public double Width;
        public double Height;
    }

    /// <summary>A VARIANT with the types UI Automation properties use. A string is a BSTR its receiver frees.</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct UiaVariant
    {
        private const ushort VtI4 = 3, VtR8 = 5, VtBstr = 8, VtBool = 11;

        [FieldOffset(0)] private ushort _type;
        [FieldOffset(8)] private int _int;
        [FieldOffset(8)] private short _bool;
        [FieldOffset(8)] private double _double;
        [FieldOffset(8)] private nint _pointer;
        // The largest member of the native union is two pointers: it gives the struct its size.
        [FieldOffset(8)] private TwoPointers _size;

        [StructLayout(LayoutKind.Sequential)]
        private struct TwoPointers
        {
            public nint First;
            public nint Second;
        }

        public static UiaVariant From(int value) => new UiaVariant { _type = VtI4, _int = value };
        public static UiaVariant From(bool value) => new UiaVariant { _type = VtBool, _bool = (short)(value ? -1 : 0) };
        public static UiaVariant From(double value) => new UiaVariant { _type = VtR8, _double = value };
        public static UiaVariant From(string? value) => value == null ? default : new UiaVariant { _type = VtBstr, _pointer = Marshal.StringToBSTR(value) };

        public object? ToObject() => _type switch
        {
            VtI4 => _int,
            VtBool => _bool != 0,
            VtR8 => _double,
            VtBstr => Marshal.PtrToStringBSTR(_pointer),
            _ => null
        };

        public void Free()
        {
            if (_type == VtBstr)
                Marshal.FreeBSTR(_pointer);
            this = default;
        }
    }

    /// <summary>Identifiers of UIAutomationClient.h and UIAutomationCore.h.</summary>
    internal static class Uia
    {
        public const int RootObjectId = -25;
        public const int AppendRuntimeId = 3;
        public const int ServerSideProvider = 2;

        public const int NavigateParent = 0, NavigateNextSibling = 1, NavigatePreviousSibling = 2, NavigateFirstChild = 3, NavigateLastChild = 4;

        public const int InvokePattern = 10000, ValuePattern = 10002, RangeValuePattern = 10003, ExpandCollapsePattern = 10005,
            SelectionItemPattern = 10010, TogglePattern = 10015, ScrollItemPattern = 10017;

        public const int FocusChangedEvent = 20005, ElementSelectedEvent = 20012, LiveRegionChangedEvent = 20024;

        public const int ControlTypeProperty = 30003, NameProperty = 30005, HasKeyboardFocusProperty = 30008, IsKeyboardFocusableProperty = 30009,
            IsEnabledProperty = 30010, AutomationIdProperty = 30011, HelpTextProperty = 30013, IsControlElementProperty = 30016,
            IsContentElementProperty = 30017, IsPasswordProperty = 30019, IsOffscreenProperty = 30022, FrameworkIdProperty = 30024,
            ValueProperty = 30045, RangeValueProperty = 30047, IsSelectedProperty = 30079, ToggleStateProperty = 30086,
            LiveSettingProperty = 30135, HeadingLevelProperty = 30173;

        public const int ButtonType = 50000, CheckBoxType = 50002, ComboBoxType = 50003, EditType = 50004, HyperlinkType = 50005, ImageType = 50006,
            ListItemType = 50007, ListType = 50008, ProgressBarType = 50012, RadioButtonType = 50013, SliderType = 50015, TabType = 50018,
            TabItemType = 50019, TextType = 50020;

        /// <summary>HeadingLevel_None; level n is this plus n.</summary>
        public const int HeadingLevelNone = 80050;

        public const int ChildrenInvalidated = 2;
        public const int NotificationOther = 4;
        public const int NotificationCurrentThenMostRecent = 4;

        private const int ElementNotEnabledResult = unchecked((int)0x80040200);
        private const int ElementNotAvailableResult = unchecked((int)0x80040201);

        // The generated stubs hand the HResult of an exception to the caller.
        public static Exception ElementNotEnabled() => new COMException("The control is disabled.", ElementNotEnabledResult);
        public static Exception ElementNotAvailable() => new COMException("The control is gone.", ElementNotAvailableResult);
    }

    internal static unsafe partial class NativeMethods
    {
        public const uint WmSetFocus = 0x0007, WmKillFocus = 0x0008, WmSettingChange = 0x001A, WmGetObject = 0x003D, WmNcDestroy = 0x0082;
        private const uint SpiGetScreenReader = 0x0046;
        private const ushort VtI4 = 3;

        // --- UIAutomationCore

        [LibraryImport("UIAutomationCore.dll")]
        public static partial nint UiaReturnRawElementProvider(nint hwnd, nint wParam, nint lParam, nint provider);

        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaHostProviderFromHwnd(nint hwnd, out nint provider);

        [LibraryImport("UIAutomationCore.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool UiaClientsAreListening();

        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaRaiseAutomationEvent(nint provider, int eventId);

        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaRaiseAutomationPropertyChangedEvent(nint provider, int propertyId, UiaVariant oldValue, UiaVariant newValue);

        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaRaiseStructureChangedEvent(nint provider, int changeType, int* runtimeId, int runtimeIdLength);

        /// <summary>Windows 10 1709 and later.</summary>
        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaRaiseNotificationEvent(nint provider, int kind, int processing,
            [MarshalAs(UnmanagedType.BStr)] string text, [MarshalAs(UnmanagedType.BStr)] string activityId);

        [LibraryImport("UIAutomationCore.dll")]
        public static partial int UiaDisconnectProvider(nint provider);

        // --- Window subclassing. By ordinal: older comctl32 versions export these functions without a name.

        [LibraryImport("comctl32.dll", EntryPoint = "#410")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nint, nint> proc, nuint id, nint data);

        [LibraryImport("comctl32.dll", EntryPoint = "#412")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool RemoveWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nint, nint> proc, nuint id);

        [LibraryImport("comctl32.dll", EntryPoint = "#413")]
        public static partial nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

        // --- user32, kernel32

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool IsWindow(nint hwnd);

        [LibraryImport("user32.dll")]
        public static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

        [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
        public static partial nint FindWindowEx(nint parent, nint after, string? className, string? title);

        [LibraryImport("user32.dll")]
        public static partial nint GetFocus();

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ClientToScreen(nint hwnd, Point* point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetClientRect(nint hwnd, ClientRect* rect);

        [LibraryImport("user32.dll")]
        private static partial nint SetThreadDpiAwarenessContext(nint context);

        [LibraryImport("user32.dll")]
        private static partial nint GetWindowDpiAwarenessContext(nint hwnd);

        [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SystemParametersInfo(uint action, uint parameter, int* value, uint flags);

        [LibraryImport("kernel32.dll")]
        public static partial uint GetCurrentThreadId();

        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
        public static partial nint GetModuleHandle(string name);

        // --- oleaut32

        [LibraryImport("oleaut32.dll")]
        private static partial nint SafeArrayCreateVector(ushort type, int lowerBound, uint count);

        [LibraryImport("oleaut32.dll")]
        private static partial int SafeArrayPutElement(nint array, int* index, void* value);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ClientRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        /// <summary>The flag JAWS and NVDA set while they run. Narrator does not.</summary>
        public static bool IsScreenReaderFlagSet()
        {
            var value = 0;
            return SystemParametersInfo(SpiGetScreenReader, 0, &value, 0) && value != 0;
        }

        public static nint CreateIntArray(params ReadOnlySpan<int> values)
        {
            var array = SafeArrayCreateVector(VtI4, 0, (uint)values.Length);
            for (var i = 0; i < values.Length && array != 0; i++)
            {
                var value = values[i];
                SafeArrayPutElement(array, &i, &value);
            }
            return array;
        }

        /// <summary>Where the window's pixels are on the screen, in the physical pixels UI Automation works with.</summary>
        public static WindowPlacement GetPlacement(nint hwnd)
        {
            Point origin = default;
            ClientRect own = default, physical = default;
            nint previous;
            try
            {
                // Windows gives a process that is not DPI aware scaled-down coordinates: ask once as the window sees
                // itself and once as the screen is.
                previous = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(hwnd));
            }
            catch (EntryPointNotFoundException)
            {
                // Before Windows 10 1607.
                GetClientRect(hwnd, &own);
                ClientToScreen(hwnd, &origin);
                return new WindowPlacement(origin.X, origin.Y, own.Right, own.Bottom, 1, 1);
            }
            GetClientRect(hwnd, &own);
            if (SetThreadDpiAwarenessContext(-4) == 0) // per monitor, version 2
                SetThreadDpiAwarenessContext(-3);
            GetClientRect(hwnd, &physical);
            ClientToScreen(hwnd, &origin);
            if (previous != 0)
                SetThreadDpiAwarenessContext(previous);
            return new WindowPlacement(origin.X, origin.Y, physical.Right, physical.Bottom,
                own.Right > 0 ? physical.Right / (double)own.Right : 1, own.Bottom > 0 ? physical.Bottom / (double)own.Bottom : 1);
        }
    }

    /// <summary>The client area on the screen: its top left corner, its size, and screen pixels per window pixel.</summary>
    internal readonly record struct WindowPlacement(double Left, double Top, double Width, double Height, double ScaleX, double ScaleY);
}
#endif
