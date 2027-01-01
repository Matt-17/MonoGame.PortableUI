using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Controls.Events;
using MonoGame.PortableUI.Effects;

namespace MonoGame.PortableUI
{
    public partial class ScreenEngine : IDisposable
    {
        public Game Game { get; set; }

        /// <summary>Whether screens read <see cref="Input.DeviceInputSource"/> now: the window is active,
        /// or <see cref="ScreenEngineOptions.InputWhenInactive"/> is set.</summary>
        internal bool ReadsDeviceInput => Options.InputWhenInactive || Game.IsActive;
        private Control? _focusedControl;
        private readonly Dictionary<string, IKeyboard> _keyboards;

        //probably better if it's internal. making it public for a small hack
        public IKeyboard? CurrentKeyboard;

        private ScreenEngine(Game game, ScreenEngineOptions options, bool isSurfaceEngine = false)
        {
            Game = game;
            Options = options;
            Options.Owner = this;
            IsSurfaceEngine = isSurfaceEngine;
            ScreenHistory = new Stack<Screen>();
            _keyboards = new Dictionary<string, IKeyboard>();
            // Surface engines subscribe only while they own the window's text input (SetTextInputOwner):
            // a hall of surfaces would otherwise add one handler per surface to every keystroke.
            if (!isSurfaceEngine)
                SubscribeWindowTextInput(true);
            else
                JoinSharedLayerBudget();
            if (options.AddComponentToGame && !game.Components.Contains(Component))
                game.Components.Add(Component);
        }

        public static float ScaleFactor { get; set; } = 1;
        public ScreenEngineOptions Options { get; }

        /// <summary>
        /// Factor the logical (layout) space is magnified by to fill the real window when
        /// <see cref="ScreenEngineOptions.ReferenceSize"/> is set. 1 means no scaling — layout and
        /// pixels coincide. The <see cref="ScreenComponent"/> uses it to scale the drawn frame and
        /// the active <see cref="Screen"/> uses it to map pointer input back into logical space.
        /// </summary>
        public float RenderScale { get; private set; } = 1;

        /// <summary>
        /// Top-left of the scaled UI within the window, in window pixels. Non-zero when the window's
        /// aspect ratio differs from the reference and the UI is letter-boxed (centred with bars).
        /// The <see cref="ScreenComponent"/> blits the frame here and the active <see cref="Screen"/>
        /// subtracts it before un-scaling pointer input.
        /// </summary>
        public PointF RenderOffset { get; private set; }

        /// <summary>
        ///     Sets the native render scale of a manually sized engine (e.g. a <see cref="UISurface"/>):
        ///     layout stays in <see cref="ScreenRect"/> units, drawing is scaled by <paramref name="scale"/>.
        /// </summary>
        internal void SetNativeRenderScale(float scale)
        {
            scale = scale > 0 ? scale : 1f;
            if (RenderScale == scale)
                return;
            RenderScale = scale;
            RenderOffset = new PointF(0, 0);
            InvalidateScreens();
        }

        /// <summary>True when <see cref="RenderScale"/> is applied by the draw transform (LayoutScale)
        /// rather than by blitting a reference-size render target.</summary>
        internal bool ScalesNatively => RenderScale != 1 && !(Options.ReferenceSize.X > 0 && Options.ReferenceSize.Y > 0);

        private float _drawResolution = 1f;

        /// <summary>Draw-only resolution factor on top of <see cref="RenderScale"/>, set by a
        /// <see cref="UISurface"/> while it renders a distant screen smaller (layout and pointer
        /// mapping stay untouched). 1 outside such a draw.</summary>
        internal float DrawResolution
        {
            get => _drawResolution;
            set => _drawResolution = value > 0 ? value : 1f;
        }

        /// <summary>Render pixels per layout unit while drawing: the native LayoutScale times
        /// <see cref="DrawResolution"/>. Drawing code reads this, input mapping reads RenderScale.</summary>
        internal float DrawScale => (ScalesNatively ? RenderScale : 1f) * _drawResolution;

        /// <summary>
        ///     The control with keyboard/gamepad focus in this engine. Each engine (a window, a
        ///     <see cref="UISurface"/>, one player's computer in a game) has its own focus.
        /// </summary>
        public Control? FocusedControl
        {
            get { return _focusedControl; }
            set
            {
                if (_focusedControl == value)
                    return;
                var oldElement = _focusedControl;
                _focusedControl = value;
                oldElement?.OnLostFocus(new LostFocusEventArgs(_focusedControl));
                _focusedControl?.OnGotFocus(new GotFocusEventArgs(oldElement));
            }
        }

        /// <summary>The engine that owns <paramref name="control"/>'s focus: the one hosting its screen,
        /// or <see cref="Instance"/> for a control that is not attached to a screen yet.</summary>
        public static ScreenEngine? For(Control? control) => control?.Screen?.ScreenEngine ?? Instance;

        public Rect ScreenRect { get; set; }

        private readonly object _insetLock = new object();
        private Thickness _pendingSystemInsets;
        private float _pendingKeyboardInset;
        // Volatile: Update tests it without the lock (every frame, for every surface engine).
        private volatile bool _insetsPending;
        private Thickness _systemInsetPixels;
        private float _keyboardInsetPixels;

        /// <summary>
        ///     The part of each screen edge covered by notches, rounded corners, system bars or the
        ///     on-screen keyboard (bottom), in layout units. Zero on desktop.
        ///     <see cref="Controls.SafeAreaPanel"/> pads itself by it.
        /// </summary>
        public Thickness SafeAreaInsets { get; private set; }

        /// <summary>Height of the on-screen keyboard in layout units (0 when hidden).</summary>
        public float KeyboardInset { get; private set; }

        private Input.IOnScreenKeyboard? _onScreenKeyboard;

        /// <summary>
        ///     The platform software keyboard (from <see cref="ScreenEngineOptions.OnScreenKeyboard"/>).
        ///     Replaceable at runtime, e.g. to register Steam's keyboard once the Steam API is up.
        /// </summary>
        public Input.IOnScreenKeyboard OnScreenKeyboard
        {
            get => _onScreenKeyboard ??= Attach(Options.OnScreenKeyboard);
            set
            {
                if (ReferenceEquals(_onScreenKeyboard, value))
                    return;
                if (_onScreenKeyboard != null)
                    _onScreenKeyboard.VisibilityChanged -= OnScreenKeyboardVisibilityChanged;
                _onScreenKeyboard = Attach(value ?? Input.NullOnScreenKeyboard.Instance);
            }
        }

        private Input.IOnScreenKeyboard Attach(Input.IOnScreenKeyboard keyboard)
        {
            keyboard.VisibilityChanged += OnScreenKeyboardVisibilityChanged;
            return keyboard;
        }

        private void OnScreenKeyboardVisibilityChanged(object? sender, Input.OnScreenKeyboardEventArgs args)
        {
            // A keyboard that reports no height (floating, or Android where the insets listener
            // delivers the real IME height) only clears the inset when it hides.
            if (!args.IsVisible)
                SetKeyboardInset(0);
            else if (args.CoveredHeightPixels > 0)
                SetKeyboardInset(args.CoveredHeightPixels);
        }

        private readonly Accessibility.AccessibilityService _accessibilityService = new Accessibility.AccessibilityService();

        /// <summary>
        ///     The platform screen-reader bridge (null: none). The tree is only built while
        ///     <see cref="Accessibility.IAccessibilityBridge.IsScreenReaderActive"/> is true.
        /// </summary>
        public Accessibility.IAccessibilityBridge? AccessibilityBridge { get; set; }

        /// <summary>The last accessibility snapshot of the active screen (empty while no reader is active).</summary>
        public IReadOnlyList<Accessibility.AccessibilityNode> AccessibilityNodes => _accessibilityService.Nodes;

        /// <summary>Converts a rectangle in layout units to window pixels (scale and letter-box offset).</summary>
        public Rect LayoutToWindow(Rect rect)
            => new Rect(rect.Left * RenderScale + RenderOffset.X, rect.Top * RenderScale + RenderOffset.Y, rect.Width * RenderScale, rect.Height * RenderScale);

        /// <summary>Converts a window pixel position to layout units.</summary>
        public PointF WindowToLayout(PointF point)
            => new PointF((point.X - RenderOffset.X) / RenderScale, (point.Y - RenderOffset.Y) / RenderScale);

        /// <summary>
        ///     Draws <paramref name="content"/> (a control not in any tree) into a PNG instead of onto the screen: laid out
        ///     at <paramref name="width"/> layout units and as tall as it wants, in the active screen's theme and fonts, at
        ///     <paramref name="scale"/> pixels per unit (0: as the screen is drawn; less where the image would be more than
        ///     4096 pixels a side, the limit of a texture). For a card to share or a code to
        ///     save. Uncovered parts stay transparent, so give the content a background. Game thread only (an event
        ///     handler, an update); the screen on display is not disturbed.
        /// <code>
        /// var png = engine.RenderToPng(new Border { BackgroundBrush = Color.White, Padding = new Thickness(24), Content = card }, 360);
        /// </code>
        /// </summary>
        public byte[] RenderToPng(Controls.Control content, float width, float scale = 0)
        {
            if (content == null)
                throw new ArgumentNullException(nameof(content));
            var screen = ActiveScreen ?? throw new InvalidOperationException("No screen is shown yet.");
            return screen.RenderToPng(Game.GraphicsDevice, content, width, scale);
        }

        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _gameThreadQueue = new System.Collections.Concurrent.ConcurrentQueue<Action>();

        /// <summary>
        ///     Runs <paramref name="action"/> on the game thread at the start of the next update. For
        ///     platform callbacks (screen-reader actions, IME events) that arrive on the UI thread.
        /// </summary>
        public void InvokeOnGameThread(Action action)
        {
            if (action == null)
                return;
            _gameThreadQueue.Enqueue(action);
            WakeUp();
        }

        private void DrainGameThreadQueue()
        {
            while (_gameThreadQueue.TryDequeue(out var action))
            {
                action();
                RequestRedraw();
                NoteDiscreteInput();
            }
        }

        private void UpdateAccessibility()
        {
            var bridge = AccessibilityBridge;
            if (bridge == null || !bridge.IsScreenReaderActive)
            {
                if (_accessibilityService.Nodes.Count > 0)
                    _accessibilityService.Reset();
                return;
            }
            _accessibilityService.Update(ActiveScreen, bridge);
        }

        /// <summary>Raised on the game thread after <see cref="SafeAreaInsets"/> changed.</summary>
        public event EventHandler? SafeAreaChanged;

        /// <summary>
        ///     Reports the system insets (cutouts, status/navigation bars) in window pixels. Safe to call
        ///     from any thread (e.g. an Android insets listener); applied on the next update.
        /// </summary>
        public void SetSystemInsets(Thickness windowPixels)
        {
            lock (_insetLock)
            {
                _pendingSystemInsets = windowPixels;
                _pendingKeyboardInset = _insetsPending ? _pendingKeyboardInset : _keyboardInsetPixels;
                _insetsPending = true;
            }
        }

        /// <summary>Reports the on-screen keyboard height in window pixels (0 = hidden). Any thread.</summary>
        public void SetKeyboardInset(float windowPixels)
        {
            lock (_insetLock)
            {
                _pendingSystemInsets = _insetsPending ? _pendingSystemInsets : _systemInsetPixels;
                _pendingKeyboardInset = Math.Max(0, windowPixels);
                _insetsPending = true;
            }
        }

        private void ApplyPendingInsets(bool force)
        {
            // Common case: nothing pending - no lock (many surfaces update every frame).
            if (_insetsPending)
            {
                lock (_insetLock)
                {
                    if (_insetsPending)
                    {
                        _systemInsetPixels = _pendingSystemInsets;
                        _keyboardInsetPixels = _pendingKeyboardInset;
                        _insetsPending = false;
                        force = true;
                    }
                }
            }
            if (!force)
                return;

            // Window pixels -> layout units: the letter-box bars already keep the UI clear of
            // whatever they cover, so only the part reaching into the scaled area counts.
            var scale = RenderScale > 0 ? RenderScale : 1f;
            var keyboard = Math.Max(0, _keyboardInsetPixels - RenderOffset.Y) / scale;
            var insets = new Thickness(
                Math.Max(0, _systemInsetPixels.Left - RenderOffset.X) / scale,
                Math.Max(0, _systemInsetPixels.Top - RenderOffset.Y) / scale,
                Math.Max(0, _systemInsetPixels.Right - RenderOffset.X) / scale,
                Math.Max(Math.Max(0, _systemInsetPixels.Bottom - RenderOffset.Y) / scale, keyboard));

            if (insets.Equals(SafeAreaInsets) && keyboard == KeyboardInset)
                return;
            RequestRedraw();
            var keyboardGrew = keyboard > KeyboardInset;
            SafeAreaInsets = insets;
            KeyboardInset = keyboard;
            InvalidateScreens();
            // Keep the field being typed into visible above the keyboard.
            if (keyboardGrew)
                ActiveScreen?.RequestBringFocusIntoView();
            SafeAreaChanged?.Invoke(this, EventArgs.Empty);
        }

        private ScreenComponent? _component;

        // Created on demand: surface engines draw through their UISurface and never need one.
        internal ScreenComponent Component => _component ??= new ScreenComponent(this, Game);

        private IBackdropRenderer? _backdrop;
        private IPostEffectRenderer? _postEffects;
        private ProgressiveBlurRenderer? _progressiveBlur;

        /// <summary>Renderer of <see cref="ProgressiveBlur"/> bands (core shader), recreated when the GraphicsDevice is replaced.</summary>
        internal ProgressiveBlurRenderer? ProgressiveBlurRenderer
        {
            get
            {
                var device = Game.GraphicsDevice;
                if (device == null)
                    return null;
                if (_progressiveBlur == null || !ReferenceEquals(_progressiveBlur.GraphicsDevice, device))
                {
                    _progressiveBlur?.Dispose();
                    _progressiveBlur = new ProgressiveBlurRenderer(device);
                }

                return _progressiveBlur;
            }
        }

        /// <summary>
        ///     Backdrop-blur renderer shared by all screens of this engine: the core's <see cref="Effects.BackdropRenderer"/>
        ///     unless <see cref="EffectRenderers.Backdrop"/> supplies another. Created on first use and recreated
        ///     when the game's GraphicsDevice is replaced (Android activity restart, device reset).
        /// </summary>
        public IBackdropRenderer? BackdropRenderer
        {
            get
            {
                var device = Game.GraphicsDevice;
                if (device == null)
                    return null;
                if (_backdrop == null || !ReferenceEquals(_backdrop.GraphicsDevice, device))
                {
                    _backdrop?.Dispose();
                    _backdrop = EffectRenderers.Backdrop?.Invoke(device) ?? new BackdropRenderer(device);
                }

                return _backdrop;
            }
        }

        /// <summary>
        ///     Post-effect renderer shared by all screens of this engine, or null without the optional
        ///     effects package (the UI then draws flat). Recreated when the GraphicsDevice is replaced.
        /// </summary>
        public IPostEffectRenderer? PostEffectRenderer
        {
            get
            {
                var factory = EffectRenderers.PostEffects;
                var device = Game.GraphicsDevice;
                if (factory == null || device == null)
                    return null;
                if (_postEffects == null || !ReferenceEquals(_postEffects.GraphicsDevice, device))
                {
                    _postEffects?.Dispose();
                    _postEffects = factory(device);
                }

                return _postEffects;
            }
        }

        private ClipLayerPool? _clipLayers;

        /// <summary>Offscreen layers for non-rectangular clips, bound to <paramref name="device"/>.</summary>
        internal ClipLayerPool GetClipLayers(Microsoft.Xna.Framework.Graphics.GraphicsDevice device)
        {
            if (_clipLayers == null || !ReferenceEquals(_clipLayers.GraphicsDevice, device))
            {
                _clipLayers?.Dispose();
                _clipLayers = new ClipLayerPool(device) { SharesTargets = IsSurfaceEngine };
            }
            return _clipLayers;
        }

        public bool DebugOverlayEnabled { get; private set; }

        public double FramesPerSecond { get; private set; }

        public int BatchFlushesThisFrame { get; private set; }

        public int LayoutPassesThisFrame { get; private set; }

        public static DrawableGameComponent ScreenComponent
        {
            get
            {
                if (Instance == null)
                    throw new TypeInitializationException("ScreenEngine", new ArgumentNullException());
                return Instance.Component;
            }
        }

        public static ScreenEngine? Instance { get; private set; }

        public static ScreenEngine Initialize(Game game)
        {
            return Initialize(game, new ScreenEngineOptions());
        }

        public static ScreenEngine Initialize(Game game, bool addComponent)
        {
            return Initialize(game, new ScreenEngineOptions { AddComponentToGame = addComponent });
        }

        public static ScreenEngine Initialize(Game game, ScreenEngineOptions options)
        {
            Instance = new ScreenEngine(game, options ?? new ScreenEngineOptions());
            return Instance;
        }

        public static ScreenEngine CreateSurfaceEngine(Game game, ScreenEngineOptions options)
        {
            return new ScreenEngine(game, options ?? new ScreenEngineOptions(), isSurfaceEngine: true);
        }

        /// <summary>True for engines behind a <see cref="UISurface"/> (in-world screens).</summary>
        internal bool IsSurfaceEngine { get; }

        // Per game: the engine that receives the window's text input. Null = the regular
        // (non-surface) engines; a surface with keyboard focus takes it over.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Game, System.Runtime.CompilerServices.StrongBox<ScreenEngine?>> TextOwners = new();

        /// <summary>Makes <paramref name="engine"/> the only receiver of <paramref name="game"/>'s window text input (null = back to the main engine).</summary>
        internal static void SetTextInputOwner(Game game, ScreenEngine? engine)
        {
            var box = TextOwners.GetValue(game, _ => new System.Runtime.CompilerServices.StrongBox<ScreenEngine?>());
            var previous = box.Value;
            box.Value = engine;
            if (previous is { IsSurfaceEngine: true } && !ReferenceEquals(previous, engine))
                previous.SubscribeWindowTextInput(false);
            if (engine is { IsSurfaceEngine: true, _disposed: false })
                engine.SubscribeWindowTextInput(true);
        }

        private bool _textInputSubscribed;

        private void SubscribeWindowTextInput(bool subscribe)
        {
            if (_textInputSubscribed == subscribe)
                return;
            _textInputSubscribed = subscribe;
#if !ANDROID
            // GameWindow.TextInput is provided by the DesktopGL/WindowsDX backends only. On Android
            // text arrives via the soft keyboard/IME; consumers route it through HandleTextInput.
            if (subscribe)
                Game.Window.TextInput += GameWindowTextInput;
            else
                Game.Window.TextInput -= GameWindowTextInput;
#endif
        }

        internal static ScreenEngine? GetTextInputOwner(Game game)
        {
            return TextOwners.TryGetValue(game, out var box) ? box.Value : null;
        }

        /// <summary>
        ///     Window text input goes to exactly one engine per game: the surface that has keyboard
        ///     focus, otherwise the regular engine(s). Without this every engine (each UISurface owns
        ///     one) typed every character into its own focused control.
        /// </summary>
        internal bool ReceivesWindowTextInput
        {
            get
            {
                var owner = GetTextInputOwner(Game);
                return owner != null && !owner._disposed ? ReferenceEquals(owner, this) : !IsSurfaceEngine;
            }
        }

        public void RegisterKeyboard(IKeyboard keyboard, string? inputScope = "default")
        {
            _keyboards[inputScope ?? "default"] = keyboard;
        }

        public void UnregisterKeyboard(string? inputScope = "default")
        {
            inputScope = inputScope ?? "default";
            if (_keyboards.ContainsKey(inputScope))
                _keyboards.Remove(inputScope);
        }

        //probably better if it's internal. making it public for a small hack
        public void RequestKeyboard(string? inputScope)
        {
            inputScope = inputScope ?? "default";
            if (!_keyboards.TryGetValue(inputScope, out var keyboard))
                return;
            CurrentKeyboard = keyboard;
            CurrentKeyboard?.Control.UpdateLayout(new Rect(0, ScreenRect.Height - CurrentKeyboard.Height, ScreenRect.Width, CurrentKeyboard.Height));
            ActiveScreen?.ShowKeyboard();
            CurrentKeyboard?.OnKeyboardAppear();
        }

        //probably better if it's internal. making it public for a small hack
        public void HideKeyboard()
        {
            if (CurrentKeyboard == null)
                return;
            ActiveScreen?.HideKeyboard();
            CurrentKeyboard.OnKeyboardDisappear();
            CurrentKeyboard = null;
        }

        public void SetScreenSize(int width, int height) => SetScreenSize((float)width, height);

        /// <summary>Layout size in (possibly fractional) layout units, e.g. a window's pixels divided by a scale.</summary>
        public void SetScreenSize(float width, float height)
        {
            ScreenRect = new Rect(width, height);
            InvalidateScreens();
        }

        /// <summary>Lays out every screen again, not only the active one: the others are drawn under an overlay, during a
        /// transition, or once the screens above them are gone.</summary>
        private void InvalidateScreens()
        {
            foreach (var screen in ScreenHistory)
                screen.InvalidateLayout(true);
            LeavingScreen?.InvalidateLayout(true);
            _toasts?.Layer.InvalidateLayout(true);
        }

        /// <summary>The size of the window in pixels, from which the layout size follows. The screen component sets it in
        /// every frame; call this only where there is none, such as in tests without a graphics device.</summary>
        /// <returns>True if anything has changed.</returns>
        public bool ApplyViewportSize(int width, int height)
        {
            if (Options.ScreenSizeMode != ScreenSizeMode.Viewport)
                return false;

            float scale;
            float logicalWidth, logicalHeight;
            PointF offset;

            var reference = Options.ReferenceSize;
            if (reference.X > 0 && reference.Y > 0 && width > 0 && height > 0)
            {
                // Letter-box: lay out at exactly the reference resolution and scale that uniformly to
                // fit the window (tighter axis wins), then centre it. Surplus window space becomes
                // bars rather than extra logical room, so the UI never distorts on odd aspects.
                scale = Math.Min(width / reference.X, height / reference.Y);
                logicalWidth = reference.X;
                logicalHeight = reference.Y;
                offset = new PointF((width - reference.X * scale) / 2f, (height - reference.Y * scale) / 2f);
            }
            else if (Options.LayoutScale > 0 && Math.Abs(Options.LayoutScale - 1) > 0.0001f && width > 0 && height > 0)
            {
                // Density scaling: lay out in dp, draw natively through the root transform.
                scale = Options.LayoutScale;
                logicalWidth = width / scale;
                logicalHeight = height / scale;
                offset = new PointF(0, 0);
            }
            else
            {
                // No reference set: layout maps 1:1 to the viewport, exactly as before.
                scale = 1;
                logicalWidth = width;
                logicalHeight = height;
                offset = new PointF(0, 0);
            }

            if (RenderScale == scale && RenderOffset.X == offset.X && RenderOffset.Y == offset.Y
                && ScreenRect.Width == logicalWidth && ScreenRect.Height == logicalHeight)
                return false;

            RenderScale = scale;
            RenderOffset = offset;
            ScreenRect = new Rect(logicalWidth, logicalHeight);
            InvalidateScreens();
            ApplyPendingInsets(force: true);
            return true;
        }

        public Stack<Screen> ScreenHistory { get; }
        public Screen? ActiveScreen => ScreenHistory.Count > 0 ? ScreenHistory.Peek() : null;

        public void NavigateToScreen<T>(T screen) where T : Screen
        {
            Push(screen, isOverlay: false, null);
        }

        /// <summary>Replaces the visible screen with <paramref name="screen"/>, animated.</summary>
        public void NavigateToScreen(Screen screen, ScreenTransition transition)
        {
            Push(screen, isOverlay: false, ScreenTransitionAnimation.For(transition));
        }

        /// <summary>Replaces the visible screen with <paramref name="screen"/>, animated by <paramref name="transition"/> (null = at once).</summary>
        public void NavigateToScreen(Screen screen, ScreenTransitionAnimation? transition)
        {
            Push(screen, isOverlay: false, transition);
        }

        /// <summary>
        ///     Pushes <paramref name="screen"/> on top of the current one without hiding it (pause
        ///     menu over the HUD, dialogs). The screens below keep being drawn but are frozen: only
        ///     the top screen updates and receives input, the others just follow the window size, theme,
        ///     text scale and language. Close it with <see cref="NavigateBack()"/>.
        /// </summary>
        public void PushOverlay(Screen screen, ScreenTransition transition = ScreenTransition.Fade)
        {
            Push(screen, isOverlay: true, ScreenTransitionAnimation.For(transition));
        }

        /// <summary><see cref="PushOverlay(Screen, ScreenTransition)"/> with an own transition (null = at once).</summary>
        public void PushOverlay(Screen screen, ScreenTransitionAnimation? transition)
        {
            Push(screen, isOverlay: true, transition);
        }

        private ToastService? _toasts;

        /// <summary>Self-dismissing messages shown above every screen (see <see cref="ToastService"/>).</summary>
        public ToastService Toasts => _toasts ??= new ToastService(this);

        /// <summary>UI sounds of this engine: set <see cref="Audio.UiSoundService.Player"/> (e.g.
        /// <see cref="Audio.SoundEffectUiSoundPlayer.CreateDefault"/>) and controls click, tick and whoosh.</summary>
        public Audio.UiSoundService Sounds => _sounds ??= new Audio.UiSoundService(this);

        private Audio.UiSoundService? _sounds;

        /// <summary>Haptic feedback for the same events: add <see cref="Haptics.GamePadRumbleHaptics"/> or
        /// <c>AndroidHaptics</c> to <see cref="Haptics.UiHapticService.Players"/>.</summary>
        public Haptics.UiHapticService Haptics => _haptics ??= new Haptics.UiHapticService(this);

        private Haptics.UiHapticService? _haptics;

        /// <summary>The kind of input the user used last (haptics answer on that device).</summary>
        public Haptics.UiInputDevice LastInputDevice { get; internal set; }

        /// <summary>Sound and haptic feedback for a UI event of <paramref name="source"/> (a user action).</summary>
        public bool PlayFeedback(Audio.UiSound sound, Controls.Control? source = null)
        {
            _haptics?.Play(sound, source, LastInputDevice);
            return Sounds.Play(sound, source);
        }

        internal ToastService? ToastsIfCreated => _toasts;

        /// <summary>Draws the visible screen stack bottom to top (overlays over what they cover), a
        /// screen still playing its exit transition, then toasts on top of everything.</summary>
        internal void DrawStack(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch)
        {
            var previous = EnterDraw();
            // A surface drawn inside another surface's draw shares its tick: the outer one's caches
            // still sit in its batches and must not look old enough to evict.
            if (previous == null)
                AdvanceLayerCacheTick();
            try
            {
                AboveFlightScreens.Clear();
                if (_warmUpScreen != null)
                    WarmUpPushedScreen(spriteBatch);
                var screens = VisibleScreens;
                // During a transition the screen under the moving one is drawn too: a covered screen (non-overlay
                // push) under the new one, the revealed one under the leaving one - or above it for a reveal.
                var covered = CoveredScreen;
                var leaving = LeavingScreen;
                var belowOnTop = TransitionBelowOnTop;
                var revealedLast = belowOnTop && leaving != null && screens.Count > 0;
                var top = screens.Count > 0 ? screens[screens.Count - 1] : null;
                ChooseSharedFlightHost(covered != null && belowOnTop ? covered : revealedLast ? top : leaving ?? top);
                if (covered != null && !belowOnTop)
                    covered.DrawInStack(spriteBatch);
                var start = DrawCoveredScreensForGlass(spriteBatch, screens);
                var end = revealedLast ? screens.Count - 1 : screens.Count;
                for (var i = start; i < end; i++)
                    screens[i].DrawInStack(spriteBatch);
                for (var i = 0; i < screens.Count; i++)
                    screens[i].StackBackdrop = null;
                leaving?.DrawInStack(spriteBatch);
                if (revealedLast)
                    top!.DrawInStack(spriteBatch);
                if (covered != null && belowOnTop)
                    covered.DrawInStack(spriteBatch);
                if (_toasts is { HasContent: true } toasts)
                    toasts.Layer.Draw(spriteBatch);
            }
            finally
            {
                ExitDraw(previous);
                TrimLayerCaches();
                if (IsSurfaceEngine)
                {
                    // Offscreen targets needed only while drawing go back to the per-device pool.
                    _clipLayers?.ReleaseShared();
                    if (_stackBackdropTarget != null)
                        RenderTargetPool.Return(spriteBatch.GraphicsDevice, _stackBackdropTarget);
                    _stackBackdropTarget = null;
                }
            }
        }

        private RenderTarget2D? _stackBackdropTarget;
        private RenderTargetBinding[]? _stackPreviousTargets;

        /// <summary>
        ///     Nested glass: when an overlay (modal, sheet) higher in the stack has glass, the screens
        ///     below it are rendered into an offscreen picture first, shown as usual, and handed to the
        ///     overlays as their backdrop — so the overlay's glass blurs/refracts the real UI under it,
        ///     not just the wallpaper. Returns the index of the first screen still to draw.
        /// </summary>
        private int DrawCoveredScreensForGlass(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, IReadOnlyList<Screen> screens)
        {
            var first = -1;
            for (var i = 1; i < screens.Count; i++)
            {
                if (screens[i].IsOverlay && screens[i].RequiresBackdropNow)
                {
                    first = i;
                    break;
                }
            }
            if (first < 0 || EffectiveRenderQuality == RenderQuality.Low)
                return 0;

            var device = spriteBatch.GraphicsDevice;
            var width = device.Viewport.Width;
            var height = device.Viewport.Height;
            if (IsSurfaceEngine)
                _stackBackdropTarget = RenderTargetPool.Rent(device, Math.Max(1, width), Math.Max(1, height));
            else if (_stackBackdropTarget == null || _stackBackdropTarget.IsDisposed || _stackBackdropTarget.Width != width || _stackBackdropTarget.Height != height)
            {
                _stackBackdropTarget?.Dispose();
                _stackBackdropTarget = new RenderTarget2D(device, Math.Max(1, width), Math.Max(1, height), false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }

            var previousTargets = Effects.RenderTargetHelper.SnapshotRenderTargets(device, ref _stackPreviousTargets);
            device.SetRenderTarget(_stackBackdropTarget);
            device.Clear(Color.Transparent);
            for (var i = 0; i < first; i++)
                screens[i].DrawInStack(spriteBatch);
            if (previousTargets.Length == 0)
                device.SetRenderTarget(null);
            else
                device.SetRenderTargets(previousTargets);

            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
            spriteBatch.Draw(_stackBackdropTarget, new Rectangle(0, 0, width, height), Color.White);
            spriteBatch.End();
            RecordBatchFlush();

            for (var i = first; i < screens.Count; i++)
                screens[i].StackBackdrop = _stackBackdropTarget;
            return first;
        }

        /// <summary>True after keyboard/gamepad input, false after pointer input.</summary>
        public bool KeyboardNavigationActive
        {
            get => _keyboardNavigationActive;
            internal set
            {
                if (_keyboardNavigationActive == value)
                    return;
                _keyboardNavigationActive = value;
                FocusedControl?.InvalidateLayout(false); // the focus ring shows only while navigating
            }
        }

        private bool _keyboardNavigationActive;

        /// <summary>
        ///     Opens <paramref name="content"/> as a modal over the current screen (scrim, input and
        ///     focus captured, dismissable per <see cref="ModalOptions"/>). Close it with
        ///     <see cref="ModalScreen.Close"/> or let the user cancel it.
        /// </summary>
        public ModalScreen ShowModal(Control content, ModalOptions? options = null)
        {
            var modal = new ModalScreen(content, options);
            PushOverlay(modal, modal.PresentationTransition);
            PlayFeedback(Audio.UiSound.Open, content);
            return modal;
        }

        /// <summary>Duration of screen transitions (unless a <see cref="ScreenTransitionAnimation.Duration"/> sets its own).</summary>
        public TimeSpan TransitionDuration { get; set; } = TimeSpan.FromMilliseconds(300);

        /// <summary>
        ///     Draws a screen pushed with a transition once offscreen, at rest, before the transition moves (default on).
        ///     A page's first draw builds what it shows for the first time - glyphs of new text sizes, shadow and corner
        ///     masks, gradients - which takes tens of milliseconds on a phone. Unwarmed, a slide pays it in the frames where
        ///     the content enters the view and a fade in its first visible frame, so the page jumps mid-transition. Warmed,
        ///     the cost lands before the first step and the transition's clock starts after it.
        /// </summary>
        public bool WarmUpScreens { get; set; } = true;

        // The screen pushed with a transition that the next DrawStack draws once offscreen.
        private Screen? _warmUpScreen;
        private RenderTargetBinding[]? _warmUpPreviousTargets;
        // The rest pose drawn as in motion and half a pixel off: a moving screen lands between pixels, so the subpixel
        // masks the transition draws are the ones warmed.
        private static readonly ScreenVisual RestInMotion = new ScreenVisual { Translation = new Vector2(0.5f, 0.5f) };

        internal Screen? PendingWarmUp => _warmUpScreen;

        private void Push(Screen screen, bool isOverlay, ScreenTransitionAnimation? transition)
        {
            FinishTransition();
            var previous = ActiveScreen;
            CaptureSharedElements(previous, screen);
            if (previous != null)
            {
                // Remembered so NavigateBack can hand focus back to where the user was.
                previous.SavedFocus = FocusedControl?.Screen == previous ? FocusedControl : null;
                // The screen being covered must not keep a drag, mouse capture or pressed state alive.
                previous.OnNavigationFrom(this);
                previous.RaiseNavigatedFrom();
            }

            FocusedControl = null;
            screen.ScreenEngine = this;
            screen.IsOverlay = isOverlay;
            screen.PushTransition = transition;
            ScreenHistory.Push(screen);
            screen.InvalidateLayout(true);
            RebuildVisibleScreens();
            if (StartTransition(screen, previous, transition, entering: true) && WarmUpScreens)
                _warmUpScreen = screen;
            screen.RaiseNavigatedTo();
        }

        /// <summary>Pops the top screen; by default it leaves with the reverse of its push transition.</summary>
        public void NavigateBack()
        {
            if (ScreenHistory.Count == 0)
                return;
            NavigateBack(ScreenHistory.Peek().PushTransition);
        }

        public void NavigateBack(ScreenTransition transition)
        {
            NavigateBack(ScreenTransitionAnimation.For(transition));
        }

        /// <summary>Pops the top screen, which leaves with <paramref name="transition"/> played backwards (null = at once).</summary>
        public void NavigateBack(ScreenTransitionAnimation? transition)
        {
            if (ScreenHistory.Count == 0)
                return;
            FinishTransition();
            FocusedControl = null;
            var screen = ScreenHistory.Pop();
            CaptureSharedElements(screen, ScreenHistory.Count > 0 ? ScreenHistory.Peek() : null);
            screen.OnNavigationFrom(this);
            screen.RaiseNavigatedFrom();
            RebuildVisibleScreens();

            var revealed = ActiveScreen;
            revealed?.InvalidateLayout(true);
            if (revealed?.SavedFocus is { } saved)
            {
                revealed.SavedFocus = null;
                if (saved.Screen == revealed && saved.IsEffectivelyInteractive)
                    FocusedControl = saved;
            }

            if (!StartTransition(screen, revealed, transition, entering: false))
                screen.ScreenEngine = null;
            revealed?.RaiseNavigatedTo();
        }

        // Bottom-to-top list of what is drawn: the top screen and every screen below it down to
        // (and including) the first non-overlay one. Rebuilt on navigation, read every frame.
        private readonly List<Screen> _visibleScreens = new List<Screen>();

        internal IReadOnlyList<Screen> VisibleScreens
        {
            get
            {
                // ScreenHistory is public; resync if it was changed directly.
                var top = ActiveScreen;
                if (_visibleScreens.Count == 0 ? top != null : !ReferenceEquals(_visibleScreens[_visibleScreens.Count - 1], top))
                    RebuildVisibleScreens();
                return _visibleScreens;
            }
        }

        /// <summary>The popped screen while its exit transition plays (drawn on top), else null.</summary>
        internal Screen? LeavingScreen => _transitionEntering ? null : _transitionScreen;

        private void RebuildVisibleScreens()
        {
            _visibleScreens.Clear();
            foreach (var screen in ScreenHistory)
            {
                _visibleScreens.Insert(0, screen);
                if (!screen.IsOverlay)
                    break;
            }
        }

        // The screen higher in the stack (pushed, or popped and leaving) and the one under it.
        private Screen? _transitionScreen;
        private Screen? _transitionBelow;
        private ScreenTransitionAnimation? _transitionAnimation;
        private TimeSpan _transitionDuration;
        private bool _transitionEntering;
        private TimeSpan _transitionStart;
        private readonly ScreenTransitionFrame _transitionFrame = new ScreenTransitionFrame();

        /// <summary>False when there is nothing to animate (no transition, zero duration).</summary>
        private bool StartTransition(Screen screen, Screen? below, ScreenTransitionAnimation? animation, bool entering)
        {
            var duration = animation?.Duration ?? TransitionDuration;
            if (animation == null || duration <= TimeSpan.Zero)
            {
                screen.SetTransitionVisual(null);
                return false;
            }

            _transitionScreen = screen;
            _transitionBelow = below;
            _transitionAnimation = animation;
            _transitionDuration = duration;
            _transitionEntering = entering;
            _transitionStart = ScreenSystem.TotalTime;
            ApplyTransition(0);
            return true;
        }

        private void UpdateTransition()
        {
            if (_transitionScreen == null)
                return;

            var progress = TransitionProgress();
            if (progress >= 1)
                FinishTransition();
            else
                ApplyTransition(progress);
        }

        private float TransitionProgress()
        {
            var elapsed = (ScreenSystem.TotalTime - _transitionStart).TotalMilliseconds;
            return (float)Math.Clamp(elapsed / Math.Max(1, _transitionDuration.TotalMilliseconds), 0, 1);
        }

        /// <summary>
        ///     Draws the screen being pushed into a scratch target, at rest, and postpones its transition and the
        ///     shared-element flights by the time that took (see <see cref="WarmUpScreens"/>).
        /// </summary>
        private void WarmUpPushedScreen(SpriteBatch spriteBatch)
        {
            var screen = _warmUpScreen!;
            _warmUpScreen = null;
            var device = spriteBatch.GraphicsDevice;
            var width = device.Viewport.Width;
            var height = device.Viewport.Height;
            if (!ReferenceEquals(screen, _transitionScreen) || !_transitionEntering || width <= 0 || height <= 0)
                return;

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref _warmUpPreviousTargets);
            var target = RenderTargetPool.Rent(device, width, height);
            screen.SetTransitionVisual(RestInMotion);
            try
            {
                device.SetRenderTarget(target);
                device.Clear(Color.Transparent);
                IsWarmingUp = true;
                screen.Draw(spriteBatch);
            }
            finally
            {
                IsWarmingUp = false;
                if (previousTargets.Length == 0)
                    device.SetRenderTarget(null);
                else
                    device.SetRenderTargets(previousTargets);
                RenderTargetPool.Return(device, target);
                ApplyTransition(TransitionProgress());
            }

            var spent = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            _transitionStart += spent;
            PostponeSharedFlights(spent);
            // Already postponed: the hitch compensation must not count this draw again.
            if (_lastUpdateTime is { } last)
                _lastUpdateTime = last + spent;
        }

        private void ApplyTransition(float time)
        {
            var animation = _transitionAnimation!;
            // Popping plays the push curve backwards.
            var eased = (float)animation.Easing(time);
            var frame = _transitionFrame;
            frame.ScreenSize = new Vector2(ScreenRect.Width, ScreenRect.Height);
            frame.IsPush = _transitionEntering;
            frame.Top.Reset();
            frame.Below.Reset();
            animation.Apply(_transitionEntering ? eased : 1 - eased, frame);
            _transitionScreen!.SetTransitionVisual(frame.Top);
            _transitionBelow?.SetTransitionVisual(frame.Below);
        }

        /// <summary>Jumps a running transition to its end (also before starting another one).</summary>
        private void FinishTransition()
        {
            var screen = _transitionScreen;
            if (screen == null)
                return;

            // The last frame lands exactly on the end, for animations that move parts of a screen themselves.
            ApplyTransition(1);
            _transitionScreen = null;
            _warmUpScreen = null;
            screen.SetTransitionVisual(null);
            _transitionBelow?.SetTransitionVisual(null);
            _transitionBelow = null;
            _transitionAnimation = null;
            if (!_transitionEntering)
                screen.ScreenEngine = null;
        }

        /// <summary>
        ///     The screen being covered by a push that is not part of the visible stack (a non-overlay push draws only
        ///     the new screen): drawn under it, or over it for <see cref="ScreenTransitionAnimation.BelowOnTop"/>, until
        ///     the transition ends.
        /// </summary>
        internal Screen? CoveredScreen
            => _transitionEntering && _transitionBelow != null && !_visibleScreens.Contains(_transitionBelow) ? _transitionBelow : null;

        /// <summary>The screen under the moving one is drawn above it during this transition.</summary>
        internal bool TransitionBelowOnTop => _transitionScreen != null && _transitionAnimation?.BelowOnTop == true;

        /// <summary>A gap between updates longer than this is a hitch, not animation time (see <see cref="CompensateHitch"/>).</summary>
        private static readonly TimeSpan MaxAnimationStep = TimeSpan.FromMilliseconds(100);

        private TimeSpan? _lastUpdateTime;

        /// <summary>
        ///     The first frame of a new screen can take long (fonts rasterized, code jitted, textures loaded). Screen
        ///     transitions and shared-element flights timed from the navigation would be over before they show, so the
        ///     part of a gap between updates beyond <see cref="MaxAnimationStep"/> postpones them.
        /// </summary>
        private void CompensateHitch()
        {
            var now = ScreenSystem.TotalTime;
            var gap = _lastUpdateTime is { } last ? now - last : TimeSpan.Zero;
            _lastUpdateTime = now;
            if (gap <= MaxAnimationStep)
                return;
            var hitch = gap - MaxAnimationStep;
            if (_transitionScreen != null)
                _transitionStart += hitch;
            PostponeSharedFlights(hitch);
        }

        /// <summary>Whether a screen transition is currently animating.</summary>
        public bool IsTransitioning => _transitionScreen != null;

        public void Update(GameTime gameTime)
        {
            ScreenSystem.TotalTime = gameTime.TotalGameTime;
            MarkGameThread();
            BatchFlushesThisFrame = 0;
            LayoutPassesThisFrame = 0;
            FramesPerSecond = gameTime.ElapsedGameTime.TotalSeconds > 0 ? 1 / gameTime.ElapsedGameTime.TotalSeconds : 0;
            DrainGameThreadQueue();
            ApplyPendingTheme();
            UpdateRenderQuality();
            ApplyGlobalBrushChanges();
            CompensateHitch();
            UpdateTransition();
            ApplyPendingInsets(force: false);
            RefreshFrozenScreens();
            ActiveScreen?.Update();
            UpdateLiveTheme();
            UpdateSharedFlights();
            _haptics?.Update(ScreenSystem.TotalTime);
            _toasts?.Update();
            UpdateAccessibility();
            ApplyDiscreteInputToLayerCaches();
        }

        /// <summary>
        ///     Screens that are drawn without being updated - under an overlay, or only during a transition - take over a new
        ///     theme, text scale, font or language too. An options page would otherwise change everything but the HUD below it.
        /// </summary>
        private void RefreshFrozenScreens()
        {
            var visible = VisibleScreens;
            for (var i = 0; i < visible.Count - 1; i++)
                visible[i].ApplyGlobalChanges();
            CoveredScreen?.ApplyGlobalChanges();
            LeavingScreen?.ApplyGlobalChanges();
        }

        public void ToggleDebugOverlay()
        {
            DebugOverlayEnabled = !DebugOverlayEnabled;
        }

        internal void RecordBatchFlush()
        {
            BatchFlushesThisFrame++;
        }

        internal void RecordLayoutPass()
        {
            LayoutPassesThisFrame++;
        }

#if !ANDROID
        private void GameWindowTextInput(object? sender, TextInputEventArgs args) => OnWindowTextInput(args.Character);
#endif

        /// <summary>One character from the game window's TextInput (every engine is subscribed; only the owner types it).</summary>
        internal void OnWindowTextInput(char character)
        {
            if (!ReceivesWindowTextInput)
                return;
            NoteInputActivity();
            ActiveScreen?.HandleTextInput(character);
        }

        /// <summary>
        /// Routes a typed character into the active screen's focused control. Desktop backends call this
        /// from the game window's TextInput event; on Android the host activity/soft keyboard calls it directly.
        /// </summary>
        public void HandleTextInput(char character)
        {
            NoteInputActivity();
            NoteDiscreteInput();
            ActiveScreen?.HandleTextInput(character);
        }

        /// <summary>
        /// Routes an editing command (Backspace, Delete, Enter, ...) from a platform keyboard into the
        /// focused control, for soft keyboards whose key presses are too short for polled keyboard state.
        /// </summary>
        public void HandleKeyCommand(KeyboardCommand command)
        {
            NoteInputActivity();
            NoteDiscreteInput();
            ActiveScreen?.HandleKeyCommand(command);
        }

        private bool _disposed;

        /// <summary>
        /// Unsubscribes from the game window's TextInput event and disposes the backdrop/post-process
        /// pipelines. Required for surface engines created via <see cref="CreateSurfaceEngine"/> (e.g.
        /// one per <see cref="UISurface"/>) so discarding a surface doesn't leak a handler on the shared
        /// game window or its GPU render targets.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            SubscribeWindowTextInput(false);
            if (_component != null && Game.Components.Contains(_component))
                Game.Components.Remove(_component);
            _backdrop?.Dispose();
            _postEffects?.Dispose();
            _progressiveBlur?.Dispose();
            DisposeLayerCaches();
            _stackBackdropTarget?.Dispose();
            foreach (var layer in _themeLayers)
                layer.Target?.Dispose();
            _themePending?.Target?.Dispose();
            _wake.Dispose();
        }
    }
}
