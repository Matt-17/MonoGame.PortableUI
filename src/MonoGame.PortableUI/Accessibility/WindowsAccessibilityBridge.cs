#if !ANDROID
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Threading;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Accessibility.Windows;

namespace MonoGame.PortableUI.Accessibility
{
    /// <summary>
    ///     Exposes the PortableUI control tree to Narrator, NVDA, JAWS and other UI Automation clients on Windows: one
    ///     element per <see cref="AccessibilityNode"/> under the game window, in reading order, with the patterns to
    ///     invoke, toggle, select and set values, and events for focus, state and live regions. Works on DesktopGL and
    ///     WindowsDX, in trimmed and native AOT apps too.
    /// </summary>
    /// <remarks>
    ///     <code>WindowsAccessibilityBridge.TryAttach(game, engine);</code>
    ///     is all a game needs; on other systems it does nothing. Call it on the game thread, for example in
    ///     <c>Initialize</c>. The bridge follows the window if MonoGame creates a new one.
    /// </remarks>
    public sealed unsafe class WindowsAccessibilityBridge : IAccessibilityBridge, IDisposable
    {
        private const int RetryMilliseconds = 1000;

        private static int _nextSubclassId;
        private static bool _hasNoNotifications;

        private readonly Game _game;
        private readonly ScreenEngine _engine;
        private readonly UiaTree _tree;
        private readonly nuint _subclassId;
        private readonly List<AccessibilityNode> _liveRegions = new List<AccessibilityNode>();
        private GCHandle _self;
        private nint _gameHandle;
        private volatile nint _hwnd;
        private long _nextAttempt;
        private volatile bool _isAsked;
        private volatile bool _isFlagged;
        private bool _focusReturned;
        private bool _disposed;

        /// <summary>Attaches to the game's window. Set the bridge on <see cref="ScreenEngine.AccessibilityBridge"/>, or let
        /// <see cref="TryAttach"/> do both.</summary>
        /// <exception cref="PlatformNotSupportedException">Not on Windows.</exception>
        [SupportedOSPlatform("windows")]
        public WindowsAccessibilityBridge(Game game, ScreenEngine engine)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException();
            _subclassId = (nuint)Interlocked.Increment(ref _nextSubclassId);
            _tree = new UiaTree(engine, () => NativeMethods.GetPlacement(_hwnd), CreateHostProvider);
            FollowWindow();
        }

        /// <summary>
        ///     Creates the bridge and sets it on <paramref name="engine"/>. Returns null and does nothing where there is no
        ///     UI Automation (Linux, macOS), so a cross-platform game can call it without asking for the system.
        /// </summary>
        public static WindowsAccessibilityBridge? TryAttach(Game game, ScreenEngine engine)
        {
            if (!OperatingSystem.IsWindows())
                return null;
            var bridge = new WindowsAccessibilityBridge(game, engine);
            engine.AccessibilityBridge = bridge;
            return bridge;
        }

        /// <summary>
        ///     True while a screen reader announces itself to Windows (NVDA, JAWS), and from the moment any UI Automation
        ///     client asked for the window (Narrator does only that).
        /// </summary>
        public bool IsScreenReaderActive
        {
            get
            {
                // The engine reads this once per update, which makes it the place to keep up with the window.
                FollowWindow();
                return _isAsked || _isFlagged;
            }
        }

        private void FollowWindow()
        {
            if (_disposed)
                return;
            var handle = _game.Window?.Handle ?? 0;
            if (handle != _gameHandle || _hwnd == 0)
                Attach(handle);
            if (_hwnd == 0 || !(_isAsked || _isFlagged))
                return;
            _tree.FollowView();
            if (_focusReturned)
            {
                _focusReturned = false;
                RaiseFocus();
            }
        }

        private void Attach(nint handle)
        {
            if (handle == _gameHandle && Environment.TickCount64 < _nextAttempt)
                return;
            var hwnd = GameWindowHandle.Resolve(handle);
            // A window can only be subclassed on its own thread.
            if (hwnd != 0 && NativeMethods.GetWindowThreadProcessId(hwnd, out _) != NativeMethods.GetCurrentThreadId())
                return;
            Detach();
            _gameHandle = handle;
            _nextAttempt = Environment.TickCount64 + RetryMilliseconds;
            if (hwnd == 0)
                return;

            var self = GCHandle.Alloc(this);
            if (!NativeMethods.SetWindowSubclass(hwnd, &WindowProc, _subclassId, GCHandle.ToIntPtr(self)))
            {
                self.Free();
                return;
            }
            _self = self;
            _hwnd = hwnd;
            _tree.WindowHasFocus = NativeMethods.GetFocus() == hwnd;
            _isFlagged = NativeMethods.IsScreenReaderFlagSet();
        }

        private void Detach()
        {
            var hwnd = _hwnd;
            if (hwnd == 0)
                return;
            _hwnd = 0;
            if (_isAsked)
            {
                // Lets UI Automation drop what it holds for the window.
                NativeMethods.UiaReturnRawElementProvider(hwnd, 0, 0, 0);
                using var root = new Pointer(_tree.Root);
                NativeMethods.UiaDisconnectProvider(root.Value);
            }
            NativeMethods.RemoveWindowSubclass(hwnd, &WindowProc, _subclassId);
            _self.Free();
        }

        /// <summary>Takes the bridge off the window and off the engine. Ends by itself with the window.</summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (ReferenceEquals(_engine.AccessibilityBridge, this))
                _engine.AccessibilityBridge = null;
            _tree.Publish(Array.Empty<AccessibilityNode>());
            var hwnd = _hwnd;
            if (hwnd == 0)
                return;
            if (NativeMethods.GetWindowThreadProcessId(hwnd, out _) == NativeMethods.GetCurrentThreadId())
                Detach();
            else
                _engine.InvokeOnGameThread(Detach);
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
        private static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nint data)
        {
            try
            {
                if (GCHandle.FromIntPtr(data).Target is WindowsAccessibilityBridge bridge
                    && bridge.OnMessage(hwnd, message, wParam, lParam) is { } result)
                    return result;
            }
            catch (Exception e)
            {
                // Nothing may leave a window procedure; the game goes on without the reader.
                Trace.TraceError("PortableUI screen reader support: " + e);
            }
            return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
        }

        private nint? OnMessage(nint hwnd, uint message, nint wParam, nint lParam)
        {
            switch (message)
            {
                // The parameter is 32 bits wide, the upper half of lParam is not always filled.
                case NativeMethods.WmGetObject when (int)lParam == Uia.RootObjectId && !_disposed:
                    using (var root = new Pointer(_tree.Root))
                    {
                        var result = NativeMethods.UiaReturnRawElementProvider(hwnd, wParam, lParam, root.Value);
                        if (!_isAsked)
                        {
                            _isAsked = true;
                            _engine.WakeUp();
                        }
                        return result;
                    }
                case NativeMethods.WmSetFocus:
                    _tree.WindowHasFocus = true;
                    _focusReturned = true;
                    break;
                case NativeMethods.WmKillFocus:
                    _tree.WindowHasFocus = false;
                    break;
                case NativeMethods.WmSettingChange:
                    _isFlagged = NativeMethods.IsScreenReaderFlagSet();
                    break;
                case NativeMethods.WmNcDestroy:
                    Detach();
                    break;
            }
            return null;
        }

        private nint CreateHostProvider()
            => _hwnd != 0 && NativeMethods.UiaHostProviderFromHwnd(_hwnd, out var provider) >= 0 ? provider : 0;

        // --- Events, raised on the game thread. UI Automation itself drops those nobody subscribed to.

        private bool HasListeners => _isAsked && _hwnd != 0 && NativeMethods.UiaClientsAreListening();

        void IAccessibilityBridge.OnTreeChanged(IReadOnlyList<AccessibilityNode> nodes)
        {
            var before = _tree.Publish(nodes);
            if (HasListeners)
            {
                var now = _tree.Current;
                if (!now.HasSameOrder(before))
                {
                    using var root = new Pointer(_tree.Root);
                    NativeMethods.UiaRaiseStructureChangedEvent(root.Value, Uia.ChildrenInvalidated, null, 0);
                }
                foreach (var node in nodes)
                {
                    if (before.Find(node.Id) is { } old && !ReferenceEquals(old, node))
                        RaiseChanges(old, node);
                }
                // A row that scrolls by is recycled: the same element then is another item.
                if (now.Focused is { } focused && (focused.Id != before.Focused?.Id || focused.Label != before.Focused.Label && focused.Role == AccessibilityRole.ListItem))
                    RaiseFocus();
                foreach (var node in _liveRegions)
                    Announce(node);
            }
            _liveRegions.Clear();
        }

        void IAccessibilityBridge.OnFocusChanged(AccessibilityNode? node)
        {
            // The focus is a state of its node, so the tree has changed with it and the event is out.
        }

        // The engine reports live regions before the tree they are in: announced once that is published.
        void IAccessibilityBridge.OnLiveRegionChanged(AccessibilityNode node) => _liveRegions.Add(node);

        /// <summary>In the background the focus is another window's.</summary>
        private void RaiseFocus()
        {
            if (!_tree.WindowHasFocus || !HasListeners || _tree.Current.Focused is not { } node)
                return;
            using var provider = new Pointer(_tree.Provider(node));
            NativeMethods.UiaRaiseAutomationEvent(provider.Value, Uia.FocusChangedEvent);
        }

        private void RaiseChanges(AccessibilityNode old, AccessibilityNode node)
        {
            if (old.Label != node.Label)
                Raise(node, Uia.NameProperty, UiaVariant.From(old.Label), UiaVariant.From(node.Label));
            if (old.Value != node.Value)
            {
                Raise(node, Uia.ValueProperty, UiaVariant.From(old.Value ?? ""), UiaVariant.From(node.Value ?? ""));
                if (old.Range is { } from && node.Range is { } to)
                    Raise(node, Uia.RangeValueProperty, UiaVariant.From((double)from.Value), UiaVariant.From((double)to.Value));
            }
            if (old.States == node.States)
                return;
            if (old.Has(AccessibilityStates.Disabled) != node.Has(AccessibilityStates.Disabled))
                Raise(node, Uia.IsEnabledProperty, UiaVariant.From(node.Has(AccessibilityStates.Disabled)), UiaVariant.From(!node.Has(AccessibilityStates.Disabled)));
            if (UiaMapping.Supports(node, Uia.TogglePattern) && UiaMapping.ToggleState(old) != UiaMapping.ToggleState(node))
                Raise(node, Uia.ToggleStateProperty, UiaVariant.From(UiaMapping.ToggleState(old)), UiaVariant.From(UiaMapping.ToggleState(node)));
            if (UiaMapping.Supports(node, Uia.SelectionItemPattern) && UiaMapping.IsSelected(old) != UiaMapping.IsSelected(node))
            {
                Raise(node, Uia.IsSelectedProperty, UiaVariant.From(UiaMapping.IsSelected(old)), UiaVariant.From(UiaMapping.IsSelected(node)));
                if (UiaMapping.IsSelected(node))
                {
                    using var provider = new Pointer(_tree.Provider(node));
                    NativeMethods.UiaRaiseAutomationEvent(provider.Value, Uia.ElementSelectedEvent);
                }
            }
        }

        private void Raise(AccessibilityNode node, int property, UiaVariant before, UiaVariant after)
        {
            using (var provider = new Pointer(_tree.Provider(node)))
                NativeMethods.UiaRaiseAutomationPropertyChangedEvent(provider.Value, property, before, after);
            before.Free();
            after.Free();
        }

        /// <summary>A score or timer can change faster than it is read: what is being said is finished, then the latest text follows.</summary>
        private void Announce(AccessibilityNode node)
        {
            using var provider = new Pointer(_tree.Provider(node));
            if (!_hasNoNotifications)
            {
                try
                {
                    var text = string.IsNullOrEmpty(node.Value) ? node.Label : node.Label + ", " + node.Value;
                    NativeMethods.UiaRaiseNotificationEvent(provider.Value, Uia.NotificationOther, Uia.NotificationCurrentThenMostRecent,
                        text, UiaRoot.FrameworkId + node.Id);
                    return;
                }
                catch (EntryPointNotFoundException)
                {
                    _hasNoNotifications = true; // before Windows 10 1709
                }
            }
            NativeMethods.UiaRaiseAutomationEvent(provider.Value, Uia.LiveRegionChangedEvent);
        }

        /// <summary>The COM pointer of a provider for the time of a call.</summary>
        private readonly ref struct Pointer
        {
            public Pointer(IRawElementProviderSimple provider)
            {
                Value = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider);
            }

            public nint Value { get; }

            public void Dispose() => ComInterfaceMarshaller<IRawElementProviderSimple>.Free((void*)Value);
        }
    }
}
#endif
