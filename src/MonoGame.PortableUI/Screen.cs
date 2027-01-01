using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using MonoGame.PortableUI.Animation;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Controls.Events;
using MonoGame.PortableUI.Controls.Input;
using MonoGame.PortableUI.Effects;
using MonoGame.PortableUI.Input;
using MonoGame.PortableUI.Media;

namespace MonoGame.PortableUI
{
    public abstract partial class Screen : FrameworkElement
    {

        protected Dictionary<MouseButton, ButtonState> MouseButtonStates { get; } = new Dictionary<MouseButton, ButtonState>
        {
            {MouseButton.Left, ButtonState.Released},
            {MouseButton.Middle, ButtonState.Released},
            {MouseButton.Right, ButtonState.Released},
        };

        public override FrameworkElement? Parent
        {
            get { return null; }
            internal set { }
        }

        private readonly Grid _mainGrid;

        internal PointF LastMousePosition;
        // When a finger last touched: the mouse a touch platform emulates from it must not hover.
        private TimeSpan? _lastTouchTime;
        // Where the (emulated) mouse was at the last touch: until it moves away, it is still the finger.
        private PointF? _mouseAtLastTouch;
        internal PointF LastTouchPosition;
        internal int LastScrollWheelValue;
        internal int LastHorizontalScrollWheelValue;
        private FlyOut? _flyOut;
        private FlyOut? _dismissingFlyOut;
        private ToolTipPopup? _toolTip;
        private ToolTipPopup? _dismissingToolTip;
        // One popup and its two animations serve every tooltip of the screen: showing and hiding one makes no garbage.
        private ToolTipPopup? _toolTipPopup;
        private MonoGame.PortableUI.Animation.Animation? _toolTipIn, _toolTipOut;
        private long _toolTipPopupThemeVersion;
        private TextMeasure _toolTipPopupTextMeasure;
        private readonly List<Control> _visualTreeScratch = new List<Control>();
        // Per call site so nested snapshots (island inside the post-FX pass) never share a buffer.
        private RenderTargetBinding[]? _postFxPreviousTargets;
        private RenderTargetBinding[]? _islandPreviousTargets;
        private readonly List<MouseButton> _pressedMouseButtonsScratch = new List<MouseButton>(3);
        private Control? _toolTipOwner;
        private string? _toolTipText;
        private PointF _toolTipAnchorPosition;
        private ContextMenu? _activeContextMenu;
        private ContextMenu? _dismissingContextMenu;
        private FlyOutAnimationStyle _activeFlyOutAnimationStyle = FlyOutAnimationStyle.Popup;
        private Control? _capturedMouseControl;
        private Keys[] _pressedKeysBuffer = Array.Empty<Keys>();
        private Keys[] _lastPressedKeysBuffer = Array.Empty<Keys>();
        private int _lastPressedKeyCount;
        private readonly Func<Control, MouseEventArgs, bool> _mouseMovePredicate;
        private static readonly Action<Control, MouseEventArgs> MouseMoveAction = (c, a) => c.OnMouseMove(a);
        private bool _inIslandPostFx;
        private long _appliedThemeVersion = -1;
        private TextMeasure _appliedTextMeasure;
        private long _appliedLocalizationVersion;
        private bool _bringFocusIntoView;

        /// <summary>The scroll viewer that took the current touch drag: once one viewer scrolled, the
        /// gesture stays with it until the finger lifts (nested viewers never hand over mid-drag).</summary>
        internal Control? TouchScrollOwner { get; set; }

        /// <summary>What a screen reader traverses: the open flyout (it is modal) or the content.</summary>
        internal Control AccessibilityRoot => (Control?)_flyOut ?? _mainGrid;

        /// <summary>The root of the screen's tree (holds <see cref="Content"/>; screen transitions move it).</summary>
        internal Grid RootGrid => _mainGrid;

        internal void RequestBringFocusIntoView() => _bringFocusIntoView = true;
        // Rebuilt every Draw; Update reads the previous frame's entries for pointer inverse mapping.
        private static readonly ScreenEngineOptions DefaultOptions = new ScreenEngineOptions();
        private static readonly RasterizerState ScissorRasterizer = new RasterizerState { ScissorTestEnable = true };

        // The effect the current control batch was begun with, so a shader brush can end the batch,
        // draw with its own effect and resume it unchanged (see ResumeControlBatch).
        [ThreadStatic]
        private static Effect? _controlBatchEffect;

        /// <summary>Begins a control batch exactly like the screen's draw pass does.</summary>
        internal static void ResumeControlBatch(SpriteBatch spriteBatch)
        {
            spriteBatch.Begin(SpriteSortMode.Deferred, rasterizerState: ScissorRasterizer, effect: _controlBatchEffect);
        }

        /// <summary>Begins a batch for a shader brush with the scissor of the control being drawn.</summary>
        internal static void BeginEffectBatch(SpriteBatch spriteBatch, Effect effect, SamplerState sampler)
        {
            spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, sampler, rasterizerState: ScissorRasterizer, effect: effect);
        }

        protected Screen()
        {
            _mainGrid = new Grid
            {
                RowDefinitions =
                {
                    new RowDefinition(),
                    new RowDefinition {Height = GridLength.Auto}
                }
            };
            _mainGrid.Parent = this;
            _appliedTextMeasure = new TextMeasure(0, MonoGame.PortableUI.ScreenEngine.Instance?.DrawScale ?? 1);

            // Cached once: it reads LastMousePosition through `this`, so an inline lambda would
            // allocate a fresh closure on every mouse-move frame.
            _mouseMovePredicate = (c, a) => c.ClippingRect.Contains(a.Position) && c.ClippingRect.Contains(LastMousePosition);
        }

        public bool Initialized { get; set; }

        /// <summary>
        ///     Game-menu focus: moving the pointer over a focusable control focuses it, so pointer and
        ///     keyboard/gamepad drive one selection. The hover look merges into the focused look (no second
        ///     highlight) and the focus visual shows for pointer focus too. A text box still waits for a click.
        ///     Default false (desktop behaviour).
        /// </summary>
        public bool FocusFollowsPointer { get; set; }

        /// <summary>
        ///     Arrow keys / D-pad wrap around: with nothing further in a direction, focus jumps to the
        ///     control furthest the other way (the last menu entry goes to the first). Default false.
        /// </summary>
        public bool WrapFocusNavigation { get; set; }

        public Rect ScreenRect => ScreenEngine?.ScreenRect ?? Rect.Empty;

        /// <summary>The screen in render pixels: equal to <see cref="ScreenRect"/> unless the engine
        /// scales natively (LayoutScale), where drawing, render targets and backdrops work in pixels.</summary>
        private Rect PixelScreenRect
        {
            get
            {
                var rect = ScreenRect;
                var s = ScreenEngine?.DrawScale ?? 1f;
                if (s == 1f)
                    return rect;
                return new Rect(rect.Left * s, rect.Top * s, rect.Width * s, rect.Height * s);
            }
        }

        protected internal ScreenEngine? ScreenEngine { get; set; }

        /// <summary>The theme this screen's controls resolve instead of the engine's: the old look kept alive during a
        /// live theme change (<see cref="ScreenEngine.TransitionTheme"/>).</summary>
        internal PortableTheme? ThemeOverride { get; set; }

        /// <summary>Something in the tree changed since the flag was last cleared (a live theme change redraws its old
        /// look only then).</summary>
        internal bool VisualDirty { get; set; } = true;

        /// <summary>While an element fade runs on this screen: each element's old twin and curve
        /// (<see cref="ThemeTransitionStyle.ElementFade"/>); null otherwise.</summary>
        internal Dictionary<Control, ThemeTwin>? ThemeTwins { get; set; }

        /// <summary>The screen holding the old look of an element fade (its background fades out over this one's).</summary>
        internal Screen? ThemeTwinGhost { get; set; }

        internal float ThemeTwinProgress { get; set; }

        internal TimeSpan ThemeTwinDuration { get; set; }

        /// <summary>Scroll positions kept under <see cref="Controls.ScrollViewer.StateKey"/>, for the screen's lifetime.</summary>
        internal Dictionary<string, PointF> ScrollStates { get; } = new Dictionary<string, PointF>(StringComparer.Ordinal);

        /// <summary>Scroll positions of viewers without a key, by their place in the tree (<see cref="Controls.ScrollViewer.RestoresScrollState"/>).</summary>
        internal Dictionary<long, PointF> PlaceScrollStates { get; } = new Dictionary<long, PointF>();

        /// <summary>The engine whose focus this screen routes to: its own, or the default engine for
        /// a screen that is not hosted yet.</summary>
        private ScreenEngine? FocusEngine => ScreenEngine ?? MonoGame.PortableUI.ScreenEngine.Instance;

        public Control? Content
        {
            get { return _mainGrid.Children.Count > 0 ? _mainGrid.Children[0] : null; }
            set
            {
                if (value == null)
                {
                    _mainGrid.Children.Clear();
                    InvalidateLayout(true);
                    return;
                }

                if (_mainGrid.Children.Count == 0)
                    _mainGrid.AddChild(value);
                else
                    _mainGrid.Children[0] = value;
                InvalidateLayout(true);
            }
        }

        // True after key/gamepad input, false after pointer input: popups opened in keyboard mode
        // take focus so arrows/Enter work inside them.
        private bool _localKeyboardNavigationActive;

        // Engine-wide so a newly pushed screen (modal, overlay) knows how the user is navigating.
        private bool _keyboardNavigationActive
        {
            get => ScreenEngine?.KeyboardNavigationActive ?? _localKeyboardNavigationActive;
            set
            {
                _localKeyboardNavigationActive = value;
                if (ScreenEngine != null)
                    ScreenEngine.KeyboardNavigationActive = value;
            }
        }
        private Control? _focusBeforeFlyOut;

        private static Control? FindFirstTabStop(Control root)
        {
            if (root.IsGone || !root.IsVisible || !root.IsEnabled)
                return null;
            if (root.IsEffectiveTabStop)
                return root;
            var count = root.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                if (FindFirstTabStop(root.GetVisualChild(i)) is { } found)
                    return found;
            }
            return null;
        }

        /// <summary>Returns focus to the control that had it before the popup opened, when focus
        /// is now inside the closing popup (or gone).</summary>
        private void RestoreFocusAfterFlyOut(Control? closingFlyOut = null)
        {
            var previous = _focusBeforeFlyOut;
            _focusBeforeFlyOut = null;
            var focused = FocusEngine?.FocusedControl;
            if (focused != null && !(closingFlyOut != null && IsInside(focused, closingFlyOut)) && focused.Screen == this)
                return;
            if (previous != null && previous.Screen == this && previous.IsEffectivelyInteractive)
                previous.Focus();
        }

        private static bool IsInside(Control control, Control ancestor)
        {
            for (FrameworkElement? current = control; current != null; current = current.Parent)
            {
                if (ReferenceEquals(current, ancestor))
                    return true;
            }
            return false;
        }

        /// <summary>Whether a popup (flyout, context menu, dropdown) is currently open.</summary>
        public bool IsFlyOutOpen => _flyOut != null;

        private FlyOut? FlyOut
        {
            get { return _flyOut; }
            set
            {
                if (_flyOut != null)
                {
                    RemoveFlyOutNow(_flyOut, _activeContextMenu);
                    _activeContextMenu = null;
                    _activeFlyOutAnimationStyle = FlyOutAnimationStyle.Popup;
                }
                if (_dismissingFlyOut != null)
                {
                    RemoveFlyOutNow(_dismissingFlyOut, _dismissingContextMenu);
                    _dismissingFlyOut = null;
                    _dismissingContextMenu = null;
                }
                var hadFlyOut = _flyOut != null;
                if (value != null && !hadFlyOut)
                    _focusBeforeFlyOut = FocusEngine?.FocusedControl;
                _flyOut = value;
                if (_flyOut != null && !hadFlyOut)
                    ScreenEngine?.PlayFeedback(Audio.UiSound.Open, _flyOut);
                if (_flyOut != null)
                {
                    // While a popup is open only it receives pointer input, so the main tree would
                    // never see the matching MouseLeave and its hover visuals would stick.
                    VisualTreeHelper.LeaveUnreached(_mainGrid, CreateHoverSyncArgs(), reachable: false);
                    _flyOut.NotifyShowing();
                    _flyOut.Parent = this;
                    _flyOut.NotifyShown();
                    // Keyboard/gamepad users continue inside the popup (menu items, dropdown list).
                    if (_keyboardNavigationActive && FindFirstTabStop(_flyOut) is { } first)
                        first.Focus();
                }
                else if (hadFlyOut)
                {
                    ResyncMainTreeHover();
                    RestoreFocusAfterFlyOut();
                }
            }
        }

        private MouseEventArgs CreateHoverSyncArgs()
        {
            return new MouseEventArgs(LastMousePosition, new List<MouseButton>());
        }

        private bool _hoverStale;

        /// <summary>
        ///     What a stationary pointer reaches may have changed (scrolling, re-layout, recycled list rows, a control enabled,
        ///     disabled, shown, hidden or removed), or a drag or a mouse capture ended, which enter and leave nothing: re-evaluate
        ///     hover on the next update even though the mouse did not move.
        /// </summary>
        internal void MarkHoverStale() => _hoverStale = true;

        /// <summary>Hovered when they were taken out of the tree, where no walk finds them any more.</summary>
        private readonly List<Control> _detachedHover = new List<Control>();

        /// <summary>
        ///     A subtree is about to be taken out of the tree: what is hovered in it gets its MouseLeave in the next update.
        ///     Not at once: a handler could change the very children that are being changed.
        /// </summary>
        internal void RememberDetachedHover(Control subtree)
        {
            for (var i = subtree.VisualChildCount - 1; i >= 0; i--)
                RememberDetachedHover(subtree.GetVisualChild(i));
            if (!subtree.IsMouseHovering)
                return;
            _detachedHover.Add(subtree);
            MarkHoverStale();
        }

        /// <summary>
        ///     Leaves what was taken out of the tree while hovered; for a control that is back in it (it only changed its parent)
        ///     the walks decide. Handlers may take out more controls meanwhile.
        /// </summary>
        private void LeaveDetachedControls()
        {
            if (_detachedHover.Count == 0)
                return;
            var args = CreateHoverSyncArgs();
            for (var i = 0; i < _detachedHover.Count; i++)
            {
                if (!ReferenceEquals(_detachedHover[i].Screen, this))
                    _detachedHover[i].OnMouseLeave(args);
            }
            _detachedHover.Clear();
        }

        /// <summary>A control that was taken out of the tree has no screen any more to close its tooltip on.</summary>
        private void CloseDetachedToolTip()
        {
            if (_toolTipOwner is { } owner && !ReferenceEquals(owner.Screen, this))
                ClearToolTip();
        }

        /// <summary>The pointer belongs to another screen now: nothing on this one is hovered any more.</summary>
        private void LeaveAllControls()
        {
            LeaveDetachedControls();
            var args = CreateHoverSyncArgs();
            VisualTreeHelper.LeaveUnreached(_mainGrid, args, reachable: false);
            if (_flyOut is { } flyOut)
                VisualTreeHelper.LeaveUnreached(flyOut, args, reachable: false);
            if (_dismissingFlyOut is { } dismissing)
                VisualTreeHelper.LeaveUnreached(dismissing, args, reachable: false);
            LeaveAdornersExcept(null, args);
        }

        // Pointer, touch and drag arguments that come every frame are reused (no garbage per frame): an argument object is
        // valid only while its handler runs; a handler that needs a value later copies it (Position is a struct).
        private readonly List<MouseButton> _moveButtons = new List<MouseButton>(3);
        private readonly List<MouseButton> _hoverButtons = new List<MouseButton>(1);
        private readonly List<MouseButton> _capturedButtons = new List<MouseButton>(3);
        private MouseEventArgs? _moveArgs, _hoverArgs, _capturedArgs;
        private TouchEventArgs? _touchMoveArgs;
        private DragEventArgs? _dragArgs;
        private Control? _dropTarget;
        private Action<Control, DragEventArgs>? _dropTargetAction;
        private Func<Control, TouchEventArgs, bool>? _touchMovePredicate;

        private static MouseEventArgs ReusePointerArgs(ref MouseEventArgs? args, List<MouseButton> buttons, PointF position, List<MouseButton>? pressed)
        {
            buttons.Clear();
            if (pressed != null)
                for (var i = 0; i < pressed.Count; i++)
                    buttons.Add(pressed[i]);
            args ??= new MouseEventArgs(position, buttons);
            args.Position = position;
            args.Buttons = buttons;
            args.Handled = false;
            return args;
        }

        private TouchEventArgs ReuseTouchArgs(PointF position)
        {
            var args = _touchMoveArgs ??= new TouchEventArgs(position);
            args.Position = position;
            args.Handled = false;
            return args;
        }

        /// <summary>The drag's reused argument object for the per-frame probe, over and moved calls.</summary>
        private DragEventArgs ReuseDragArgs(DragOperation drag, PointF position, DragDropEffects effect)
        {
            if (_dragArgs == null || !ReferenceEquals(_dragArgs.Operation, drag))
                _dragArgs = new DragEventArgs(drag);
            _dragArgs.Position = position;
            _dragArgs.Effect = effect;
            _dragArgs.Handled = false;
            return _dragArgs;
        }

        /// <summary>Leave what is no longer under the pointer, enter what now is — by hover state, not by edge crossing.</summary>
        private void RefreshHoverInPlace(Control content, PointF position)
        {
            var args = ReusePointerArgs(ref _hoverArgs, _hoverButtons, position, null);
            LeaveAdornersExcept(content, args);
            VisualTreeHelper.RefreshHover(content, args);
        }

        /// <summary>After a popup closes, re-enter the controls under the pointer.</summary>
        private void ResyncMainTreeHover()
        {
            VisualTreeHelper.EnterReached(_mainGrid, CreateHoverSyncArgs());
        }


        private bool _layoutDirty;
        private bool _relayoutThisFrame;

        /// <summary>
        ///     Asks for another layout pass within the current frame: a control learned something in the
        ///     arrange phase that changes its measure (a wrapping label finding its arranged width).
        ///     Bounded, so a control that keeps asking cannot loop.
        /// </summary>
        internal void RequestRelayoutThisFrame() => _relayoutThisFrame = true;

        private const int MaxRelayoutsPerFrame = 2;
        private bool _themeRefreshRequested;

        /// <summary>A subtree was attached (possibly into another ThemeIsland): re-run the theme
        /// refresh on the next update so moved controls pick up their new theme.</summary>
        internal void RequestThemeRefresh()
        {
            _themeRefreshRequested = true;
        }

        /// <summary>Marks the tree dirty; the actual measure/arrange runs once per frame in
        /// <see cref="PerformLayoutIfDirty"/> (start of Update, safety flush in Draw). Every
        /// property setter bubbles here, so deferring is what coalesces N invalidations per frame
        /// into a single full-tree pass. Visual-only changes (<paramref name="boundsChanged"/> false:
        /// colors, values, hover) are read live at draw time and need no layout pass.</summary>
        public override void InvalidateLayout(bool boundsChanged)
        {
            if (boundsChanged)
                _layoutDirty = true;
            VisualDirty = true;
            // Visual-only changes are read at draw time but still need a frame (RenderMode.OnDemand).
            ScreenEngine?.RequestRedraw();
        }

        /// <summary>The tree was moved here already laid out and themed: no layout pass or theme refresh for the move.</summary>
        internal void KeepArrangement()
        {
            _layoutDirty = false;
            _themeRefreshRequested = false;
            _appliedTextMeasure = CurrentTextMeasure;
        }

        /// <summary>Runs the deferred layout pass if anything invalidated since the last one.
        /// Call this when fresh <see cref="Control.BoundingRect"/>s are needed synchronously
        /// (e.g. in tests that route input right after building a tree).</summary>
        public void PerformLayoutIfDirty()
        {
            if (!_layoutDirty)
                return;

            for (var pass = 0; pass <= MaxRelayoutsPerFrame; pass++)
            {
                // Cleared before the pass: a legitimate mid-layout invalidation re-marks the tree
                // and gets picked up on the next frame instead of being lost - unless a control asked
                // for a same-frame relayout (RequestRelayoutThisFrame).
                _layoutDirty = false;
                _relayoutThisFrame = false;
                ScreenEngine?.RecordLayoutPass();
                _hoverStale = true;
                _mainGrid?.UpdateLayout(ScreenRect);
                // Popups invalidate through this screen too (resize, rotation, theme switch).
                _flyOut?.UpdateLayout(ScreenRect);
                LayoutAdorners();
                UpdateToolTipLayout();
                if (!_relayoutThisFrame || !_layoutDirty)
                    break;
            }
            _relayoutThisFrame = false;
            ScreenEngine?.ResolveSharedElements(this);
        }

        public override IEnumerable<Control> GetDescendants()
        {
            yield return _mainGrid;
        }

        internal void Draw(SpriteBatch spriteBatch)
        {
            // Safety flush: timers/animations in Update may have invalidated after the layout pass.
            PerformLayoutIfDirty();
            ScreenEngine?.ResolveSharedElements(this);

            var device = spriteBatch.GraphicsDevice;
            var engine = ScreenEngine;
            var theme = engine?.Options.Theme;

            PrepareBackdrop(spriteBatch, engine);

            var postEffects = GetScreenPostEffects();
            // Post effects are drawn by the optional effects package; without it the UI draws flat.
            // Island post-FX switches render targets mid-frame; the backbuffer discards its
            // contents on re-bind, so when FX islands exist the whole UI must render into a
            // PreserveContents target even without screen-level effects.
            var renderer = engine?.PostEffectRenderer;
            var usePostFx = renderer != null
                && ScreenRect.Width > 0 && ScreenRect.Height > 0
                && (postEffects is { Count: > 0 } && renderer.CountEnabled(postEffects) > 0
                    || TreeHasPostFxIslands());
            RenderTargetBinding[]? previousTargets = null;
            RenderTarget2D? uiTarget = null;
            if (usePostFx)
            {
                previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref _postFxPreviousTargets);
                var uiWidth = (int)Math.Ceiling(PixelScreenRect.Width);
                var uiHeight = (int)Math.Ceiling(PixelScreenRect.Height);
                // Rented per draw from the per-device pool: surface engines drawn one after another
                // share it, the main engine gets the same target back every frame.
                uiTarget = RenderTargetPool.Rent(device, uiWidth, uiHeight);
                device.SetRenderTarget(uiTarget);
                device.Clear(Color.Transparent);
            }

            _aboveFlights.Clear();
            // Set aside controls would miss the screen's post effects.
            _drawingIntoPostFx = usePostFx;
            OnBeforeDraw(spriteBatch);

            DrawBackground(spriteBatch);
            if (ThemeTwins != null && ThemeTwinGhost?.BackgroundBrush is { } oldBackground && !ReferenceEquals(oldBackground, BackgroundBrush))
            {
                // An element fade: the old screen background fades out evenly over the new one.
                spriteBatch.Begin();
                oldBackground.Draw(spriteBatch, new BrushContext(PixelScreenRect, default, 1 - ThemeTwinProgress, device));
                spriteBatch.End();
            }

            DrawControlTree(spriteBatch, _mainGrid, _mainGrid.BoundingRect);
            // Shared-element flights belong to the content; adorners (handles, guides, a morph between pages) above them.
            if (engine != null && !_drawingAsGroup && ReferenceEquals(engine.SharedFlightHost, this))
                DrawSharedFlights(spriteBatch, engine);
            DrawAdorners(spriteBatch);

            if (FlyOut != null)
                DrawControlTree(spriteBatch, FlyOut, GetOverlayScissor(FlyOut));
            if (_dismissingFlyOut != null)
                DrawControlTree(spriteBatch, _dismissingFlyOut, GetOverlayScissor(_dismissingFlyOut));

            if (_toolTip != null)
                DrawControlTree(spriteBatch, _toolTip, GetOverlayScissor(_toolTip));
            if (_dismissingToolTip != null)
                DrawControlTree(spriteBatch, _dismissingToolTip, GetOverlayScissor(_dismissingToolTip));

            if (_activeDrag?.DragVisual is { } dragGhost)
                DrawControlTree(spriteBatch, dragGhost, GetOverlayScissor(dragGhost));

            DrawDebugOverlay(spriteBatch);
            DrawSoftwareCursor(spriteBatch, engine);

            if (usePostFx)
            {
                if (previousTargets == null || previousTargets.Length == 0)
                    device.SetRenderTarget(null);
                else
                    device.SetRenderTargets(previousTargets);
                renderer!.Compose(spriteBatch, uiTarget!, postEffects ?? Array.Empty<PostEffect>(), PixelScreenRect);
                engine!.RecordBatchFlush();
                RenderTargetPool.Return(device, uiTarget!);
            }

            _preparedBackdrop?.Clear();
            _preparedBackdrop = null;
        }

        // The renderer that prepared this draw's backdrop, cleared when the draw ends.
        private IBackdropRenderer? _preparedBackdrop;

        /// <summary>
        ///     The software pointer while this screen is on top, instead of the engine's
        ///     <see cref="ScreenEngineOptions.Cursor"/> or the theme's <see cref="PortableTheme.Cursor"/> (null = theirs).
        ///     <see cref="CursorStyle.None"/>: the screen draws its own pointer (a game framebuffer with its arrow, also
        ///     while a host captures the pointer into it), whatever the theme era would show.
        /// </summary>
        public CursorStyle? Cursor { get; set; }

        /// <summary>The pointer to draw: this screen's, else the engine's, else the theme's; null for none (<see cref="CursorStyle.None"/>).</summary>
        internal CursorStyle? ResolveSoftwareCursor()
        {
            var options = ScreenEngine?.Options;
            var cursor = Cursor ?? options?.Cursor ?? options?.Theme?.Cursor;
            return cursor is { IsNone: true } ? null : cursor;
        }

        /// <summary>
        ///     The theme's pointer, drawn last into the UI (before post effects, so a CRT barrel bends
        ///     it like the rest of the picture). The position is the UI-space pointer — already mapped
        ///     back through the barrel — so after the forward warp it sits under the physical pointer.
        /// </summary>
        private void DrawSoftwareCursor(SpriteBatch spriteBatch, ScreenEngine? engine)
        {
            if (engine is not { Options.ShowSoftwareCursor: true } || !ReferenceEquals(engine.ActiveScreen, this))
                return;
            var position = LastMousePosition;
            if (!ScreenRect.Contains(position))
                return;
            var cursor = ResolveSoftwareCursor();
            if (cursor == null)
                return;
            var scale = engine.DrawScale;
            if (cursor.IsTextCell)
            {
                DrawTextCellCursor(spriteBatch, engine, cursor, position, scale);
                return;
            }
            spriteBatch.Begin();
            cursor.Draw(spriteBatch, new Vector2(position.X * scale, position.Y * scale), scale);
            spriteBatch.End();
            engine.RecordBatchFlush();
        }

        // Destination becomes 1 - destination: the cell under the pointer inverted.
        private static readonly BlendState InvertBlend = new()
        {
            ColorSourceBlend = Blend.InverseDestinationColor,
            ColorDestinationBlend = Blend.Zero,
            ColorBlendFunction = BlendFunction.Add,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One
        };

        private void DrawTextCellCursor(SpriteBatch spriteBatch, ScreenEngine engine, CursorStyle cursor, PointF position, float scale)
        {
            // The display's grid, or else cells the size of the theme font's 'M' and line height.
            var grid = engine.Options.TextGrid ?? FontCellGrid(engine);
            var (column, row) = grid.CellAt(position, ScreenRect);
            var cell = grid.CellRect(column, row, ScreenRect);
            var pixels = new Rect(cell.Left * scale, cell.Top * scale, cell.Width * scale, cell.Height * scale);
            if (engine.Options.TextCellCursorRenderer is { } custom && custom(spriteBatch, pixels, column, row))
                return;

            var pixel = Media.Primitives.Pixel(spriteBatch);
            if (cursor.InvertsCell)
            {
                spriteBatch.Begin(SpriteSortMode.Deferred, InvertBlend);
                spriteBatch.Draw(pixel, pixels, Color.White);
            }
            else
            {
                spriteBatch.Begin();
                spriteBatch.Draw(pixel, pixels, Brush.Premultiply(cursor.Fill));
            }
            spriteBatch.End();
            engine.RecordBatchFlush();
        }

        private TextGrid FontCellGrid(ScreenEngine engine)
        {
            var cellWidth = 8f;
            var cellHeight = 16f;
            var theme = engine.Options.Theme;
            if (FontManager.GetFontOrDefault(theme?.Typography.FontName) is { } font)
            {
                var size = font.MeasureString("M");
                if (size.X > 0)
                    cellWidth = size.X;
                if (font.LineSpacing > 0)
                    cellHeight = font.LineSpacing;
            }
            return new TextGrid(Math.Max(1, (int)(ScreenRect.Width / cellWidth)), Math.Max(1, (int)(ScreenRect.Height / cellHeight)));
        }

        /// <summary>
        /// Optional external scene (e.g. the host game's frame) used as the backdrop that
        /// glass brushes blur and sample. Drawn beneath <see cref="FrameworkElement.BackgroundBrush"/>,
        /// which stays optional when an external backdrop is present. Set every frame by the
        /// host; the texture is only read during <see cref="Draw"/>.
        /// </summary>
        public Texture2D? ExternalBackdrop { get; set; }

        private void PrepareBackdrop(SpriteBatch spriteBatch, ScreenEngine? engine)
        {
            _preparedBackdrop?.Clear();
            _preparedBackdrop = null;
            var external = ExternalBackdrop ?? StackBackdrop;
            if (external != null && external.IsDisposed)
                external = null;
            // Low quality skips the blur pass; glass brushes then draw their tint fallback.
            if (engine == null || engine.EffectiveRenderQuality == RenderQuality.Low
                || (BackgroundBrush == null && external == null) || ScreenRect.Width <= 0 || ScreenRect.Height <= 0 || !TreeRequiresBackdrop())
                return;

            // Glass needs the optional effects package; without it brushes draw their tint fallback.
            if (engine.BackdropRenderer is not { } backdrop)
                return;
            backdrop.Prepare(spriteBatch, PixelScreenRect, external, BackgroundBrush);
            _preparedBackdrop = backdrop;
            engine.RecordBatchFlush();
        }

        private bool TreeHasPostFxIslands()
        {
            var engine = ScreenEngine;
            if (engine == null)
                return false;

            // Runs every frame: walk without flattening and stop at the first match.
            return VisualTreeHelper.Any(_mainGrid, engine, IsPostFxIsland)
                || (_flyOut != null && VisualTreeHelper.Any(_flyOut, engine, IsPostFxIsland));
        }

        private static readonly Func<Control, ScreenEngine, bool> IsPostFxIsland = static (control, engine) =>
            engine.EffectiveRenderQuality != RenderQuality.Low
            && engine.Options.PostEffectMode != PostEffectMode.None
            && control is ThemeIsland { IsVisibleShown: true, Theme.PostEffects: { Count: > 0 } effects }
            && LookEffects(effects) is { } look && engine.PostEffectRenderer is { } renderer && renderer.CountEnabled(look) > 0;

        /// <summary>True when something on this screen (glass) samples the backdrop.</summary>
        internal bool RequiresBackdropNow => ScreenRect.Width > 0 && ScreenRect.Height > 0 && TreeRequiresBackdrop();

        /// <summary>The picture of the screens below, handed in by the engine for overlays with glass.</summary>
        internal Texture2D? StackBackdrop { get; set; }

        private bool TreeRequiresBackdrop()
        {
            // The screen's own background brush is drawn directly (not part of _mainGrid), so it
            // must be checked explicitly — otherwise a full-screen glass background never triggers
            // the backdrop-blur pipeline.
            if (BackgroundBrush is { RequiresBackdrop: true })
                return true;

            return VisualTreeHelper.Any(_mainGrid, 0, RequiresBackdrop)
                || (_flyOut != null && VisualTreeHelper.Any(_flyOut, 0, RequiresBackdrop));
        }

        private static readonly Func<Control, int, bool> RequiresBackdrop = static (control, _) =>
            control.IsVisibleShown && control.BackgroundBrush is { RequiresBackdrop: true };

        protected internal virtual void OnBeforeDraw(SpriteBatch spriteBatch)
        {
        }

        public IInputSource InputSource { get; set; } = DeviceInputSource.Instance;

        /// <summary>Layout and animations only, no input (toast layer).</summary>
        internal bool IgnoresInput { get; set; }

        /// <summary>True when pushed with <see cref="ScreenEngine.PushOverlay(Screen, ScreenTransition)"/>: the screens below stay visible.</summary>
        public bool IsOverlay { get; internal set; }

        internal ScreenTransitionAnimation? PushTransition { get; set; }

        /// <summary>Focus to restore when this screen becomes active again after an overlay/navigation.</summary>
        internal Control? SavedFocus { get; set; }

        /// <summary>Raised after this screen became the active (top) screen.</summary>
        public event EventHandler? NavigatedTo;

        /// <summary>Raised after this screen stopped being the active screen (covered or popped).</summary>
        public event EventHandler? NavigatedFrom;

        /// <summary>Called after this screen became the active (top) screen.</summary>
        protected virtual void OnNavigatedTo()
        {
        }

        /// <summary>Called after this screen stopped being the active screen (covered or popped).</summary>
        protected virtual void OnNavigatedFrom()
        {
        }

        private bool _resyncInput;
        private bool _touchFromOtherScreen;
        private readonly List<Keys> _keysFromOtherScreen = new List<Keys>();

        // Controls the last touch-down's preview reached (reused).
        private readonly System.Collections.Generic.List<Control> _previewed = new System.Collections.Generic.List<Control>();

        // TapOutsideUnfocusesText: the text field focused when the finger went down outside it, and where.
        private TextBox? _tapOutsideText;
        private PointF _tapOutsidePoint;
        private const float TapOutsideSlop = 8;
        private InactiveWindowInputSource? _inactiveInput;
        private bool _deviceInputSuspended;

        internal void RaiseNavigatedTo()
        {
            _resyncInput = true;
            OnNavigatedTo();
            NavigatedTo?.Invoke(this, EventArgs.Empty);
        }

        internal void RaiseNavigatedFrom()
        {
            OnNavigatedFrom();
            NavigatedFrom?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Whole-screen pose for push/pop transitions, applied to the root and the background (null = none).</summary>
        internal void SetTransitionVisual(ScreenVisual? visual)
        {
            _hasTransitionVisual = visual is { IsIdentity: false };
            // Opacity applies to the screen as one picture (DrawInStack), not to each control: per control,
            // overlapping parts and the screen below would shine through each other mid-fade.
            TransitionOpacity = MathHelper.Clamp(visual?.Opacity ?? 1, 0, 1);
            // While a transition poses the screen it is in motion: whole-pixel snapping and text rasterized at every
            // in-between size made transitions jitter and Zoom miss frames.
            _mainGrid.MovedFromOutside = visual != null;
            _mainGrid.Translation = visual?.Translation ?? Vector2.Zero;
            _mainGrid.Scale = visual?.Scale ?? Vector2.One;
            _mainGrid.Rotation = visual?.Rotation ?? 0;
            _mainGrid.TransformOrigin = visual?.Origin ?? new Vector2(0.5f, 0.5f);
        }

        private bool _hasTransitionVisual;

        /// <summary>The opacity a screen transition gives this screen (1 at rest).</summary>
        internal float TransitionOpacity { get; private set; } = 1;

        private bool _drawingAsGroup;
        private RenderTargetBinding[]? _groupPreviousTargets;

        /// <summary>
        ///     Draws the screen as one layer of the stack: faded by a transition, it is rendered into a texture first
        ///     and that picture is blended at the transition's opacity. Shared-element flights it hosts stay opaque on top.
        /// </summary>
        internal void DrawInStack(SpriteBatch spriteBatch)
        {
            var opacity = TransitionOpacity;
            if (opacity >= 0.999f)
            {
                Draw(spriteBatch);
                return;
            }

            var engine = ScreenEngine;
            var device = spriteBatch.GraphicsDevice;
            var width = device.Viewport.Width;
            var height = device.Viewport.Height;
            if (opacity > 0.001f && width > 0 && height > 0)
            {
                var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref _groupPreviousTargets);
                var target = RenderTargetPool.Rent(device, width, height);
                device.SetRenderTarget(target);
                device.Clear(Color.Transparent);
                _drawingAsGroup = true;
                try
                {
                    Draw(spriteBatch);
                }
                finally
                {
                    _drawingAsGroup = false;
                    if (previousTargets.Length == 0)
                        device.SetRenderTarget(null);
                    else
                        device.SetRenderTargets(previousTargets);
                }

                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                spriteBatch.Draw(target, Vector2.Zero, Color.White * opacity);
                spriteBatch.End();
                engine?.RecordBatchFlush();
                RenderTargetPool.Return(device, target);
            }

            if (engine != null && ReferenceEquals(engine.SharedFlightHost, this))
                DrawSharedFlights(spriteBatch, engine);
        }

        /// <summary>
        ///     The screen background, moved and faded with a running screen transition like the root (a covering
        ///     screen's opaque background would otherwise hide the screen under it until the transition ends).
        /// </summary>
        private void DrawBackground(SpriteBatch spriteBatch)
        {
            if (BackgroundBrush == null)
                return;
            if (!_hasTransitionVisual)
            {
                spriteBatch.Begin();
                BackgroundBrush.Draw(spriteBatch, PixelScreenRect);
                spriteBatch.End();
                return;
            }

            // The root's transform is in layout units; the background is drawn in pixels.
            var scale = ScreenEngine?.DrawScale ?? 1f;
            var transform = Matrix.CreateScale(1 / scale, 1 / scale, 1) * _mainGrid.GetRenderTransform() * Matrix.CreateScale(scale, scale, 1);
            spriteBatch.Begin(SpriteSortMode.Deferred, transformMatrix: transform);
            BackgroundBrush.Draw(spriteBatch, PixelScreenRect);
            spriteBatch.End();
        }

        internal void OnNavigationFrom(object? sender)
        {
            CancelDrag();
            LeaveAllControls();
            FinishDismissals();
            _visualTreeScratch.Clear();
            VisualTreeHelper.AppendVisualTree(_mainGrid, _visualTreeScratch);
            foreach (var control in _visualTreeScratch)
            {
                control.ResetInputs();
            }
            _visualTreeScratch.Clear();
            _capturedMouseControl = null;
            _textSelection?.Hide();
            _pointerAdorner = null;
        }
        
        internal void CreateContextMenu(PointF position, ContextMenu content, bool optimizeForTouch, Control? owner = null)
        {
            ClearToolTip();
            content.OnOpening();
            FlyOut = new FlyOut(position, content.ContextMenuType == ContextMenuTypes.OpenAndHold)
            {
                Content = content.CreateControl(this, optimizeForTouch),
                ThemeOwner = owner
            };
            _activeFlyOutAnimationStyle = FlyOutAnimationStyle.Popup;
            _activeContextMenu = content;
            FlyOut.UpdateLayout(ScreenRect);
            AnimateFlyOutIn(FlyOut, _activeFlyOutAnimationStyle);
            content.OnOpened();
        }

        internal void ShowFlyOut(PointF position, Control content, bool removeOnRelease, Control? owner = null, FlyOutPlacement placement = FlyOutPlacement.Above)
        {
            ShowFlyOut(new Rect(position.X, position.Y, 0, 0), content, removeOnRelease, owner, placement);
        }

        /// <summary>Opens <paramref name="content"/> next to <paramref name="anchor"/>, flipping sides when needed.</summary>
        internal void ShowFlyOut(Rect anchor, Control content, bool removeOnRelease, Control? owner = null, FlyOutPlacement placement = FlyOutPlacement.Below)
        {
            ClearToolTip();
            FlyOut = new FlyOut(anchor, removeOnRelease, placement)
            {
                Content = content,
                ThemeOwner = owner
            };
            _activeFlyOutAnimationStyle = FlyOutAnimationStyle.DropDown;
            FlyOut.UpdateLayout(ScreenRect);
            AnimateFlyOutIn(FlyOut, _activeFlyOutAnimationStyle);
        }

        internal void ShowToolTip(Control owner, string text, PointF anchorPosition)
        {
            if (string.IsNullOrEmpty(text) || !owner.IsEnabled || !owner.IsVisible || owner.IsGone)
                return;

            if (_toolTipOwner != owner || _toolTipText != text)
                ClearToolTip();

            var created = _toolTip == null;
            if (created)
            {
                _toolTip = TakeToolTipPopup(owner, text);
                _toolTipOwner = owner;
                _toolTipText = text;
            }

            _toolTipAnchorPosition = anchorPosition;
            UpdateToolTipLayout();
            if (created)
            {
                var popup = _toolTip!;
                popup.Opacity = 0;
                popup.Scale = new Vector2(0.98f, 0.98f);
                popup.Translation = new Vector2(0, 4);
                (_toolTipIn ??= popup.Animate()
                    .FadeTo(1)
                    .Scale(1)
                    .TranslateTo(Vector2.Zero)
                    .Duration(TimeSpan.FromMilliseconds(100))
                    .Ease(Easings.CubicOut)).Start();
            }
        }

        private ToolTipPopup TakeToolTipPopup(Control owner, string text)
        {
            var textMeasure = CurrentTextMeasure;
            var popup = _toolTipPopup;
            if (popup == null)
            {
                popup = _toolTipPopup = new ToolTipPopup(text);
                _toolTipPopupThemeVersion = ThemeVersion.Current;
                _toolTipPopupTextMeasure = textMeasure;
            }
            else
            {
                // A popup still fading out is taken back at once; it is the only one.
                _toolTipOut?.Cancel();
                _toolTipIn?.Cancel();
                popup.Apply(text);
            }
            _dismissingToolTip = null;
            popup.ThemeOwner = owner;
            popup.Parent = this;
            // The popup missed the theme and text scale refreshes while it was hidden.
            if (_toolTipPopupThemeVersion != ThemeVersion.Current)
            {
                _toolTipPopupThemeVersion = ThemeVersion.Current;
                RefreshThemeForTree(popup);
            }
            if (_toolTipPopupTextMeasure != textMeasure)
            {
                _toolTipPopupTextMeasure = textMeasure;
                RefreshTextScaleForTree(popup);
            }
            return popup;
        }

        internal void UpdateToolTip(Control owner, PointF anchorPosition)
        {
            if (_toolTipOwner != owner || _toolTip == null)
                return;

            _toolTipAnchorPosition = anchorPosition;
            UpdateToolTipLayout();
        }

        internal void ClearToolTip(Control? owner = null)
        {
            if (owner != null && _toolTipOwner != owner)
                return;

            if (_toolTip != null)
                DismissToolTip(_toolTip);
            _toolTip = null;
            _toolTipOwner = null;
            _toolTipText = null;
        }

        private void DismissToolTip(ToolTipPopup toolTip)
        {
            toolTip.Parent = null;
            _dismissingToolTip = toolTip;
            // Cancelled rather than overridden: a starting animation strips the tweens it conflicts with for good.
            _toolTipIn?.Cancel();
            (_toolTipOut ??= toolTip.Animate()
                .FadeTo(0)
                .Scale(0.98)
                .TranslateTo(new Vector2(0, 4))
                .Duration(TimeSpan.FromMilliseconds(80))
                .Ease(Easings.CubicOut)
                .OnCompleted(() => _dismissingToolTip = null)).Start();
        }

        /// <summary>A covered screen is frozen: what is fading out would stay on it until the screen is back.</summary>
        private void FinishDismissals()
        {
            _toolTipOut?.Cancel();
            _dismissingToolTip = null;
            FinishDismissedFlyOut();
        }

        private void FinishDismissedFlyOut()
        {
            if (_dismissingFlyOut is not { } flyOut)
                return;
            var contextMenu = _dismissingContextMenu;
            _dismissingFlyOut = null;
            _dismissingContextMenu = null;
            flyOut.Parent = null;
            flyOut.Dispose();
            flyOut.NotifyDismissed();
            contextMenu?.OnClosed();
        }

        internal bool IsToolTipVisibleFor(Control owner)
        {
            return _toolTipOwner == owner && _toolTip != null;
        }

        internal Rect ToolTipRect => _toolTip?.BoundingRect ?? Rect.Empty;

        /// <summary>Whether a tooltip, menu or dropdown is on the screen, also while it fades out.</summary>
        internal bool IsPopupDrawn => (_toolTip ?? _dismissingToolTip) != null || (_flyOut ?? _dismissingFlyOut) != null;

        private void UpdateToolTipLayout()
        {
            if (_toolTip == null)
                return;

            var options = ScreenEngine?.Options ?? DefaultOptions;
            var size = _toolTip.MeasureLayout();
            var preferredRect = _toolTipOwner is { ToolTipPlacement: not ToolTipPlacement.Pointer } owner
                ? BesideOwner(owner, size, options.ToolTipGap, options.ToolTipScreenPadding)
                : new Rect(_toolTipAnchorPosition + options.ToolTipOffset, size);
            var layoutRect = ClampPopupRect(preferredRect, ScreenRect, options.ToolTipScreenPadding);
            _toolTip.UpdateLayout(layoutRect);
        }

        /// <summary>Centred above or below the owner, on the other side where the wanted one has no room.</summary>
        private Rect BesideOwner(Control owner, Size size, float gap, float padding)
        {
            var box = owner.ClippingRect + owner.GetInkOverflow();
            var above = box.Top - gap - size.Height;
            var below = box.Bottom + gap;
            var top = owner.ToolTipPlacement == ToolTipPlacement.Above
                ? above >= padding ? above : below
                : below + size.Height <= ScreenRect.Height - padding ? below : above;
            return new Rect(box.Left + (box.Width - size.Width) / 2, top, size.Width, size.Height);
        }

        private bool _drawingSharedFlights;

        /// <summary>
        ///     Shared elements in flight, above every screen and its transition: drawn from the screen root with only
        ///     their own transform (no ancestor's clip, opacity or screen slide), so they fly out of lists and over the
        ///     incoming screen.
        /// </summary>
        private void DrawSharedFlights(SpriteBatch spriteBatch, ScreenEngine engine)
        {
            // Flights and set-aside controls in one order: by SharedFlightLayer, at equal layers the flights first.
            var aside = engine.AboveFlightScreens;
            var order = _flightOrder;
            order.Clear();
            var flights = engine.SharedFlights;
            for (var i = 0; i < flights.Count; i++)
            {
                var target = flights[i].Target;
                order.Add(new FlightItem(target.SharedFlightLayer ?? 0, 0, order.Count, null, i, DrawnBlurAround(target, engine)));
            }
            for (var s = 0; s < aside.Count; s++)
            {
                var entries = aside[s]._aboveFlights;
                for (var i = 0; i < entries.Count; i++)
                {
                    var control = entries[i].Control;
                    order.Add(new FlightItem(control.SharedFlightLayer ?? 0, 1, order.Count, aside[s], i, DrawnBlurAround(control, engine)));
                }
            }
            order.Sort(FlightItemOrder);

            try
            {
                var root = RenderContext.Root(ScreenRect, engine.DrawScale);
                for (var i = 0; i < order.Count;)
                {
                    var blur = order[i].Blur;
                    if (blur == null)
                    {
                        DrawFlightItem(spriteBatch, engine, root, order[i++]);
                        continue;
                    }

                    // Consecutive items out of the same ProgressiveBlur: drawn together into one picture that gets the
                    // blur's bands, so nothing changes where they land.
                    var device = spriteBatch.GraphicsDevice;
                    var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref _flightGroupTargets);
                    var bands = blur.DrawnBands!.Value;
                    var group = RentFrameTarget(device, bands.Rect);
                    if (group == null || engine.ProgressiveBlurRenderer == null)
                    {
                        while (i < order.Count && ReferenceEquals(order[i].Blur, blur))
                            DrawFlightItem(spriteBatch, engine, root, order[i++]);
                        continue;
                    }

                    device.SetRenderTarget(group);
                    device.Clear(Color.Transparent);
                    while (i < order.Count && ReferenceEquals(order[i].Blur, blur))
                        DrawFlightItem(spriteBatch, engine, root, order[i++]);
                    ComposeBlurred(spriteBatch, engine, group, bands, previousTargets, root.ScissorRect, tintByCoverage: true);
                    RenderTargetPool.Return(device, group);
                }
            }
            finally
            {
                for (var s = 0; s < aside.Count; s++)
                    aside[s]._aboveFlights.Clear();
                aside.Clear();
                order.Clear();
            }
        }

        private RenderTargetBinding[]? _flightGroupTargets;

        private void DrawFlightItem(SpriteBatch spriteBatch, ScreenEngine engine, RenderContext root, FlightItem item)
        {
            if (item.Screen != null)
            {
                item.Screen.DrawAboveFlights(spriteBatch, item.Index);
                return;
            }

            var flight = engine.SharedFlights[item.Index];
            _drawingSharedFlights = true;
            try
            {
                DrawSharedFlight(spriteBatch, engine, root, flight.Target, flight.Source);
                FlushLayerComposites(spriteBatch);
            }
            finally
            {
                _drawingSharedFlights = false;
            }
        }

        /// <summary>A flight (<see cref="Screen"/> null, <see cref="Index"/> into the engine's flights) or a control set
        /// aside by <see cref="Screen"/> (<see cref="Index"/> into its list), in drawing order, with the ProgressiveBlur
        /// it lands in (drawn this frame) if any.</summary>
        private readonly struct FlightItem
        {
            public FlightItem(int layer, int kind, int sequence, Screen? screen, int index, ProgressiveBlur? blur)
            {
                Layer = layer;
                Kind = kind;
                Sequence = sequence;
                Screen = screen;
                Index = index;
                Blur = blur;
            }

            public int Layer { get; }
            public int Kind { get; }
            public int Sequence { get; }
            public Screen? Screen { get; }
            public int Index { get; }
            public ProgressiveBlur? Blur { get; }
        }

        private static readonly Comparison<FlightItem> FlightItemOrder = static (a, b) =>
            a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer)
            : a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind)
            : a.Sequence.CompareTo(b.Sequence);

        private readonly List<FlightItem> _flightOrder = new List<FlightItem>();

        // Controls set aside while drawing the tree (a SharedFlightLayer without a SharedElementKey), with the context
        // they would have been drawn in and the fade of a screen drawn as one faded picture.
        private readonly List<(Control Control, RenderContext Parent, float Fade)> _aboveFlights = new List<(Control, RenderContext, float)>();
        private bool _drawingAboveFlights;
        private bool _drawingIntoPostFx;

        /// <summary>Whether a control with a flight layer is set aside now: flights are drawn this frame and the tree is
        /// drawn in frame coordinates (into the frame or a ProgressiveBlur's full-frame picture, whose bands it then gets
        /// above the flights - not into a layer, clip, island or warm-up picture).</summary>
        private bool SetsAsideForFlights()
            => !_drawingAboveFlights && !_drawingSharedFlights && !_drawingIntoPostFx
                && ScreenEngine is { HasSharedFlights: true, SharedFlightHost: not null, IsWarmingUp: false }
                && _layerInProgress == null && _clipDepth == 0 && _clipInProgress == null
                && !_inIslandPostFx && _deformInProgress == null;

        private void DrawAboveFlights(SpriteBatch spriteBatch, int index)
        {
            _drawingAboveFlights = true;
            try
            {
                var (control, parent, fade) = _aboveFlights[index];
                DrawControlBatched(spriteBatch, control, fade < 0.999f ? parent.Faded(fade) : parent);
                FlushLayerComposites(spriteBatch);
            }
            finally
            {
                _drawingAboveFlights = false;
            }
        }

        /// <summary>
        ///     Cross-fade of one flight: the twin left behind, stretched onto the flying rect, under the flying control.
        ///     Whichever of the two is closer to its own size shows (a scaled control alone shows shrunken text and
        ///     corners at one end of the flight, a stretched twin distorted text at the other); the twin stays opaque
        ///     until the flying control covers it, so the card never turns see-through.
        /// </summary>
        private void DrawSharedFlight(SpriteBatch spriteBatch, ScreenEngine engine, RenderContext root, Control target, Control source)
        {
            var flying = RenderContext.TransformRect(target.ClippingRect, target.GetRenderTransform());
            var box = source.ClippingRect;
            var targetOpacity = 1f;
            if (box.Width > 0 && box.Height > 0 && flying.Width > 0 && flying.Height > 0)
            {
                var stretch = new Vector2(flying.Width / box.Width, flying.Height / box.Height);
                var sourceDistortion = Distortion(stretch);
                var targetDistortion = Distortion(target.SharedScale);
                // 0: the twin is undistorted, 1: the flying control is.
                var mix = sourceDistortion + targetDistortion < 0.001f ? 1 : sourceDistortion / (sourceDistortion + targetDistortion);
                targetOpacity = MathHelper.SmoothStep(0, 1, MathHelper.Clamp((mix - 0.3f) / 0.3f, 0, 1));
                var sourceOpacity = 1 - MathHelper.SmoothStep(0, 1, MathHelper.Clamp((mix - 0.55f) / 0.25f, 0, 1));
                if (sourceOpacity > 0)
                {
                    var place = Matrix.CreateTranslation(-box.Left, -box.Top, 0) * Matrix.CreateScale(stretch.X, stretch.Y, 1)
                        * Matrix.CreateTranslation(flying.Left, flying.Top, 0);
                    if (!DrawFlightSnapshot(spriteBatch, engine, root, source, place, sourceOpacity, live: false))
                        DrawSourceTwinLive(spriteBatch, root, source, place, stretch, sourceOpacity);
                }
            }

            if (!DrawFlightSnapshot(spriteBatch, engine, root, target, target.GetRenderTransform(), targetOpacity, live: true))
                DrawControlBatched(spriteBatch, target, root.Placed(Matrix.Identity, Vector2.One, targetOpacity));
        }

        // The twin left behind, stretched onto the flying rect (fallback when it cannot be snapshotted).
        private void DrawSourceTwinLive(SpriteBatch spriteBatch, RenderContext root, Control source, Matrix place, Vector2 stretch, float sourceOpacity)
        {
            var role = source.SharedFlight;
            source.SharedFlight = SharedFlightRole.None;
            source.RenderTransformSuppressed = true;
            try
            {
                DrawControlBatched(spriteBatch, source, root.Placed(place, stretch, sourceOpacity));
            }
            finally
            {
                source.RenderTransformSuppressed = false;
                source.SharedFlight = role;
            }
        }

        // How far a scale is from 1 in either direction (log scale: x2 and x0.5 distort alike).
        private static float Distortion(Vector2 scale)
            => Math.Max(Math.Abs(MathF.Log(Math.Max(scale.X, 0.001f))), Math.Abs(MathF.Log(Math.Max(scale.Y, 0.001f))));

        /// <summary>A layout rect's bounds under <paramref name="transform"/> (where a shared element is drawn).</summary>
        internal static Rect TransformRectForSharedElement(Rect rect, Matrix transform) => RenderContext.TransformRect(rect, transform);

        private void DrawControlTree(SpriteBatch spriteBatch, Control control, Rect scissorRect)
        {
            if (scissorRect.Width <= 0 || scissorRect.Height <= 0)
                scissorRect = GetOverlayScissor(control);

            var root = RenderContext.Root(scissorRect, ScreenEngine?.DrawScale ?? 1f);
            spriteBatch.GraphicsDevice.ScissorRectangle = ToScissorRectangle(root.ScissorRect);
            DrawControlBatched(spriteBatch, control, root);
            FlushLayerComposites(spriteBatch);
        }

        private static void RefreshLocalizationForTree(Control control)
        {
            var binding = control.LocalizationBinding;
            if (binding != null && binding.AppliedVersion != binding.Localizer.Version)
            {
                binding.AppliedVersion = binding.Localizer.Version;
                binding.Refresh();
            }
            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                if (control.GetVisualChild(i) is Control child)
                    RefreshLocalizationForTree(child);
            }
        }

        private static void RefreshTextScaleForTree(Control control)
        {
            if (control is TextBlock textBlock)
                textBlock.OnTextScaleChanged();
            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                if (control.GetVisualChild(i) is Control child)
                    RefreshTextScaleForTree(child);
            }
        }

        private void DrawDebugOverlay(SpriteBatch spriteBatch)
        {
            var engine = ScreenEngine;
            if (engine == null || !engine.DebugOverlayEnabled || FontManager.DefaultFont == null)
                return;

            var text = $"FPS {engine.FramesPerSecond:0}  Batches {engine.BatchFlushesThisFrame}  Layout {engine.LayoutPassesThisFrame}";
            var size = FontManager.DefaultFont.MeasureString(text);
            var x = Math.Max(0, ScreenRect.Right - size.X - 8);
            var y = Math.Max(0, ScreenRect.Top + 8);

            spriteBatch.Begin();
            spriteBatch.DrawString(FontManager.DefaultFont, text, new Vector2(x, y), Color.White);
            spriteBatch.End();
            engine.RecordBatchFlush();
        }

        private Rect GetOverlayScissor(Control control)
        {
            if (ScreenRect.Width > 0 && ScreenRect.Height > 0)
                return ScreenRect;

            if (control.ClippingRect.Width > 0 && control.ClippingRect.Height > 0)
                return control.ClippingRect;

            return control.BoundingRect;
        }

        private void DrawControlBatched(SpriteBatch spriteBatch, Control control, RenderContext parentContext)
        {
            if (!control.IsVisibleShown || control.IsGoneShown)
                return;
            // A shared-element flight draws its control above every screen, and hides the twin it flies from.
            if (control.SharedFlight != SharedFlightRole.None && (control.SharedFlight == SharedFlightRole.Hidden || !_drawingSharedFlights))
                return;
            if (SkipsInSnapshot(control))
                return;
            if (control.SharedFlightLayer.HasValue && control.SharedElementKey == null && SetsAsideForFlights())
            {
                _aboveFlights.Add((control, parentContext, _drawingAsGroup ? TransitionOpacity : 1f));
                var aside = ScreenEngine!.AboveFlightScreens;
                if (!aside.Contains(this))
                    aside.Add(this);
                return;
            }

            var context = parentContext.ForControl(control);
            if (context.ScissorRect.Width <= 0 || context.ScissorRect.Height <= 0)
                return;

            var cached = control.CacheMode == CacheMode.Bitmap && !ReferenceEquals(control, _layerInProgress)
                && control.OverscrollScale == Vector2.One && control is not ThemeIsland && ThemeTwins == null;
            // Anything but a layer composite draws with its own state: close a pending composite batch.
            if (!cached)
                FlushLayerComposites(spriteBatch);

            if (control is ThemeIsland island && TryComposeIslandPostFx(spriteBatch, island, parentContext, context))
                return;

            if (control is ProgressiveBlur blur && TryDrawProgressiveBlur(spriteBatch, blur, parentContext, context))
                return;

            if (control.OverscrollScale != Vector2.One && TryDrawStretched(spriteBatch, control, parentContext))
                return;

            // Rotation and skew turn the box off the axes, which the controls' own drawing cannot: their rest
            // pose goes through the deformation mesh (one quad without a deformation), at every quality.
            var deforms = control.Deformation is { IsActive: true } && ScreenEngine.DrawingQuality != RenderQuality.Low;
            if ((deforms || control.HasOffAxisTransform) && !ReferenceEquals(control, _deformInProgress))
            {
                if (TryDrawDeformed(spriteBatch, control, parentContext, deforms))
                    return;
                if (control.HasOffAxisTransform)
                {
                    // No texture (glass inside, too large): unrotated rather than stretched to the rotated bounds.
                    control.OffAxisSuppressed = true;
                    try
                    {
                        DrawControlBatched(spriteBatch, control, parentContext);
                    }
                    finally
                    {
                        control.OffAxisSuppressed = false;
                    }
                    return;
                }
            }

            // Before the clip shape: a cached layer bakes its clip in once instead of composing the
            // clip passes every frame.
            if (cached && TryDrawLayer(spriteBatch, control, parentContext, context))
                return;

            if (!ReferenceEquals(control, _clipInProgress) && control.EffectiveClip is { } clip
                && TryDrawClipped(spriteBatch, control, clip, parentContext, context))
                return;

            var oldRect = new Rect(spriteBatch.GraphicsDevice.ScissorRectangle);
            // An element fade: the element and its old twin, each at its share of the change.
            Control? twin = null;
            var newShare = 1f;
            var oldShare = 0f;
            if (ThemeTwins != null && ThemeTwins.TryGetValue(control, out var pair))
            {
                var mix = pair.Mix(ThemeTwinProgress, ThemeTwinDuration);
                newShare = pair.Surface ? 1 : mix;
                twin = pair.Old;
                oldShare = twin != null ? 1 - mix : 0;
                if (oldShare < 0.004f)
                    twin = null;
            }
            control.SetRenderState(context.Opacity * newShare, context.Scale, context.Moving, context.RestScale);
            spriteBatch.GraphicsDevice.ScissorRectangle = ToScissorRectangle(context.ScissorRect);
            if (control.NeedsDrawPass || twin is { NeedsDrawPass: true })
            {
                RoundedRectRenderer.Subpixel = control.DrawsSubpixel;
                _controlBatchEffect = ScreenEngine?.Options.Effect;
                spriteBatch.Begin(SpriteSortMode.Deferred, samplerState: SamplerStateFor(control), rasterizerState: ScissorRasterizer, effect: ScreenEngine?.Options.Effect);
                if (control.NeedsDrawPass && newShare > 0.004f)
                    control.OnDraw(spriteBatch, context.RenderRect);
                if (twin is { NeedsDrawPass: true })
                {
                    twin.SetRenderState(context.Opacity * oldShare, context.Scale, context.Moving, context.RestScale);
                    twin.OnDraw(spriteBatch, context.RenderRect);
                }
                RoundedRectRenderer.Subpixel = false;
                spriteBatch.End();
                ScreenEngine?.RecordBatchFlush();
            }

            var childCount = control.VisualChildCount;
            for (var i = 0; i < childCount; i++)
                DrawControlBatched(spriteBatch, control.GetVisualChild(i), context);
            FlushLayerComposites(spriteBatch);

            if (control.NeedsOverlayPass)
            {
                RoundedRectRenderer.Subpixel = control.DrawsSubpixel;
                spriteBatch.GraphicsDevice.ScissorRectangle = ToScissorRectangle(context.ScissorRect);
                spriteBatch.Begin(SpriteSortMode.Deferred, samplerState: SamplerStateFor(control), rasterizerState: ScissorRasterizer, effect: ScreenEngine?.Options.Effect);
                control.OnDrawOverlay(spriteBatch, context.RenderRect);
                RoundedRectRenderer.Subpixel = false;
                spriteBatch.End();
                ScreenEngine?.RecordBatchFlush();
            }

            spriteBatch.GraphicsDevice.ScissorRectangle = oldRect;
        }

        private static SamplerState? SamplerStateFor(Control control)
        {
            if (control is Image image)
                return image.SamplerState;

            return control.BackgroundBrush is ImageBrush ? SamplerState.LinearClamp : null;
        }

        /// <summary>
        ///     A ThemeIsland whose theme carries enabled post effects renders its subtree into an
        ///     offscreen target and composes the chain (barrel, scanlines, bloom, ...) into the
        ///     island's own rect — e.g. a themed CRT monitor inside another screen. The outermost
        ///     island wins; nested effect islands render flat inside it.
        /// </summary>
        private bool TryComposeIslandPostFx(SpriteBatch spriteBatch, ThemeIsland island, RenderContext parentContext, RenderContext context)
        {
            if (_inIslandPostFx)
                return false;

            var engine = ScreenEngine;
            var effects = LookEffects(island.Theme?.PostEffects);
            if (engine == null || engine.EffectiveRenderQuality == RenderQuality.Low
                || engine.Options.PostEffectMode == PostEffectMode.None
                || effects is not { Count: > 0 } || engine.PostEffectRenderer is not { } renderer || renderer.CountEnabled(effects) == 0)
                return false;

            var islandRect = context.RenderRect;
            if (islandRect.Width <= 0 || islandRect.Height <= 0)
                return false;

            var device = spriteBatch.GraphicsDevice;
            var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref _islandPreviousTargets);
            // Full-frame target so the subtree can keep drawing at absolute screen coordinates.
            var targetWidth = (int)Math.Ceiling(Math.Max(PixelScreenRect.Right, islandRect.Right));
            var targetHeight = (int)Math.Ceiling(Math.Max(PixelScreenRect.Bottom, islandRect.Bottom));
            var target = RenderTargetPool.Rent(device, targetWidth, targetHeight);
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);

            _inIslandPostFx = true;
            try
            {
                DrawControlBatched(spriteBatch, island, parentContext);
            }
            finally
            {
                _inIslandPostFx = false;
            }

            if (previousTargets.Length == 0)
                device.SetRenderTarget(null);
            else
                device.SetRenderTargets(previousTargets);

            renderer.Compose(spriteBatch, target, effects, islandRect, islandRect);
            engine.RecordBatchFlush();
            RenderTargetPool.Return(device, target);
            return true;
        }

        private Control? _clipInProgress;
        private int _clipDepth;

        // dest *= mask alpha (keep inside) / dest *= 1 - mask alpha (keep outside). Premultiplied
        // content scales correctly in all four channels.
        private static readonly BlendState ClipInsideBlend = new BlendState
        {
            ColorSourceBlend = Blend.Zero,
            AlphaSourceBlend = Blend.Zero,
            ColorDestinationBlend = Blend.SourceAlpha,
            AlphaDestinationBlend = Blend.SourceAlpha
        };

        private static readonly BlendState ClipOutsideBlend = new BlendState
        {
            ColorSourceBlend = Blend.Zero,
            AlphaSourceBlend = Blend.Zero,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaDestinationBlend = Blend.InverseSourceAlpha
        };

        /// <summary>
        ///     Draws a control with a non-rectangular <see cref="Control.Clip"/>: the subtree goes into
        ///     an offscreen layer, the shape into a mask, the mask multiplies the layer's alpha, and the
        ///     result is composited back. Each nesting depth has its own layer pair, so an inner clip is
        ///     composited into the outer layer and both apply (intersection). Render targets and the
        ///     scissor are restored before returning.
        /// </summary>
        /// <summary>
        ///     Overscroll stretch: the control's subtree is drawn as usual into an offscreen layer and
        ///     the finished image is stretched away from the pulled edge (like Android), so text, knobs
        ///     and radii keep their shape instead of being laid out stretched.
        /// </summary>
        private bool TryDrawStretched(SpriteBatch spriteBatch, Control control, RenderContext parentContext)
        {
            var engine = ScreenEngine;
            if (engine == null)
                return false;

            var device = spriteBatch.GraphicsDevice;
            var bounds = parentContext.ChildClipRect;
            // Layer in render (pixel) space: the screen in pixels, or more if the viewport reaches past it.
            var pixelScale = engine.DrawScale;
            var width = (int)Math.Ceiling(Math.Max(ScreenRect.Right * pixelScale, bounds.Right));
            var height = (int)Math.Ceiling(Math.Max(ScreenRect.Bottom * pixelScale, bounds.Bottom));
            if (width <= 0 || height <= 0)
                return false;

            var layer = engine.GetClipLayers(device).Get(_clipDepth, width, height);
            var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref layer.PreviousTargets);
            var previousScissor = device.ScissorRectangle;

            var scale = control.OverscrollScale;
            device.SetRenderTarget(layer.Content);
            device.Clear(Color.Transparent);
            control.OverscrollScale = Vector2.One;
            _clipDepth++;
            try
            {
                DrawControlBatched(spriteBatch, control, parentContext);
            }
            finally
            {
                _clipDepth--;
                control.OverscrollScale = scale;
            }

            if (previousTargets.Length == 0)
                device.SetRenderTarget(null);
            else
                device.SetRenderTargets(previousTargets);

            // Stretch about the pulled edge, in render space, clipped to the viewport.
            var origin = Vector2.Transform(control.OverscrollOrigin, parentContext.Transform);
            var stretch = Matrix.CreateTranslation(-origin.X, -origin.Y, 0)
                * Matrix.CreateScale(scale.X, scale.Y, 1)
                * Matrix.CreateTranslation(origin.X, origin.Y, 0);
            device.ScissorRectangle = ToScissorRectangle(bounds);
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, rasterizerState: ScissorRasterizer, transformMatrix: stretch);
            spriteBatch.Draw(layer.Content!, Vector2.Zero, Color.White);
            spriteBatch.End();
            device.ScissorRectangle = previousScissor;
            engine.RecordBatchFlush();
            return true;
        }

        private bool TryDrawClipped(SpriteBatch spriteBatch, Control control, ClipShape clip, RenderContext parentContext, RenderContext context)
        {
            var engine = ScreenEngine;
            if (engine == null || context.RenderRect.Width <= 0 || context.RenderRect.Height <= 0)
                return false;

            var device = spriteBatch.GraphicsDevice;
            ClipLayerPool.Layer layer;
            RenderContext drawContext;
            Rect maskRect;
            int left = 0, top = 0, width, height;
            if (clip.Mode == ClipMode.Inside)
            {
                // Nothing outside the control survives an inside clip: a layer the size of the control,
                // drawn into with a whole-pixel offset, gives the same pixels as a full-frame layer at a
                // fraction of the fill (three full-screen passes per frame for a rounded list before).
                var rect = context.RenderRect;
                left = (int)Math.Floor(rect.Left);
                top = (int)Math.Floor(rect.Top);
                width = Math.Max(1, (int)Math.Ceiling(rect.Right) - left);
                height = Math.Max(1, (int)Math.Ceiling(rect.Bottom) - top);
                layer = engine.GetClipLayers(device).GetAtLeast(_clipDepth, width, height);
                drawContext = parentContext.Translated(-left, -top, width, height);
                maskRect = new Rect(rect.Left - left, rect.Top - top, rect.Width, rect.Height);
            }
            else
            {
                // An outside clip keeps everything around the shape: full-frame layer at screen coordinates.
                width = (int)Math.Ceiling(Math.Max(PixelScreenRect.Right, context.RenderRect.Right));
                height = (int)Math.Ceiling(Math.Max(PixelScreenRect.Bottom, context.RenderRect.Bottom));
                layer = engine.GetClipLayers(device).Get(_clipDepth, width, height);
                drawContext = parentContext;
                maskRect = context.RenderRect;
            }
            var previousTargets = RenderTargetHelper.SnapshotRenderTargets(device, ref layer.PreviousTargets);
            var previousScissor = device.ScissorRectangle;

            device.SetRenderTarget(layer.Content);
            device.Clear(Color.Transparent);
            var previousClip = _clipInProgress;
            _clipInProgress = control;
            _clipDepth++;
            try
            {
                DrawControlBatched(spriteBatch, control, drawContext);
            }
            finally
            {
                _clipDepth--;
                _clipInProgress = previousClip;
            }

            var used = new Rectangle(0, 0, width, height);
            device.SetRenderTarget(layer.Mask);
            device.Clear(Color.Transparent);
            device.ScissorRectangle = used;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            clip.DrawMask(spriteBatch, maskRect, Math.Min(context.Scale.X, context.Scale.Y));
            spriteBatch.End();

            device.SetRenderTarget(layer.Content);
            spriteBatch.Begin(SpriteSortMode.Deferred, clip.Mode == ClipMode.Inside ? ClipInsideBlend : ClipOutsideBlend, SamplerState.PointClamp);
            spriteBatch.Draw(layer.Mask!, Vector2.Zero, used, Color.White);
            spriteBatch.End();

            if (previousTargets.Length == 0)
                device.SetRenderTarget(null);
            else
                device.SetRenderTargets(previousTargets);

            device.ScissorRectangle = ToScissorRectangle(parentContext.ScissorRect);
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, rasterizerState: ScissorRasterizer);
            spriteBatch.Draw(layer.Content!, new Vector2(left, top), used, Color.White);
            spriteBatch.End();
            device.ScissorRectangle = previousScissor;
            engine.RecordBatchFlush();
            return true;
        }

        private IReadOnlyList<PostEffect>? _combinedEffectsTheme;
        private IReadOnlyList<PostEffect>? _combinedEffectsDisplay;
        private IReadOnlyList<PostEffect>? _combinedEffects;

        /// <summary>
        ///     Theme effects followed by the engine's display effects (monitor curvature etc.); the
        ///     combined list is cached until either list is replaced, so this does not allocate per frame.
        /// </summary>
        internal IReadOnlyList<PostEffect>? GetScreenPostEffects()
        {
            var options = ScreenEngine?.Options;
            // The host's switch wins: None draws (and maps the pointer) flat, ThemeOnly drops the display.
            var mode = options?.PostEffectMode ?? PostEffectMode.All;
            if (mode == PostEffectMode.None)
                return null;
            // Low quality drops the theme's look effects; display effects (an in-world monitor's
            // curvature, which input mapping follows) belong to the screen and stay.
            var themeEffects = ScreenEngine?.EffectiveRenderQuality == RenderQuality.Low ? null : LookEffects(options?.Theme?.PostEffects);
            var displayEffects = mode == PostEffectMode.ThemeOnly ? null : options?.PostEffects;
            if (displayEffects is not { Count: > 0 })
                return themeEffects;
            if (themeEffects is not { Count: > 0 })
                return displayEffects;
            if (!ReferenceEquals(themeEffects, _combinedEffectsTheme) || !ReferenceEquals(displayEffects, _combinedEffectsDisplay))
            {
                var combined = new List<PostEffect>(themeEffects.Count + displayEffects.Count);
                combined.AddRange(themeEffects);
                combined.AddRange(displayEffects);
                _combinedEffects = combined;
                _combinedEffectsTheme = themeEffects;
                _combinedEffectsDisplay = displayEffects;
            }
            return _combinedEffects;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<PostEffect>, IReadOnlyList<PostEffect>> LookEffectsCache = new();

        /// <summary>
        ///     A theme's effects without screen curvature. A theme is the look of the UI; curvature
        ///     belongs to the display it is shown on (<see cref="ScreenEngineOptions.PostEffects"/>,
        ///     <see cref="UISurface.PostEffects"/>), so a display-only effect (<see cref="PostEffect.IsDisplayOnly"/>,
        ///     the CRT curvature) in a theme is ignored. One place owns the curve, so input mapping can
        ///     never disagree with it.
        /// </summary>
        internal static IReadOnlyList<PostEffect>? LookEffects(IReadOnlyList<PostEffect>? effects)
        {
            if (effects is not { Count: > 0 } || !ContainsDisplayOnly(effects))
                return effects;
            return LookEffectsCache.GetValue(effects, static list =>
            {
                var filtered = new List<PostEffect>(list.Count);
                for (var i = 0; i < list.Count; i++)
                {
                    if (!list[i].IsDisplayOnly)
                        filtered.Add(list[i]);
                }
                return filtered;
            });
        }

        private static bool ContainsDisplayOnly(IReadOnlyList<PostEffect> effects)
        {
            for (var i = 0; i < effects.Count; i++)
            {
                if (effects[i].IsDisplayOnly)
                    return true;
            }
            return false;
        }

        private static Rectangle ToScissorRectangle(Rect rect)
        {
            var left = (int)Math.Floor(rect.Left);
            var top = (int)Math.Floor(rect.Top);
            var right = (int)Math.Ceiling(rect.Right);
            var bottom = (int)Math.Ceiling(rect.Bottom);
            return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private readonly struct RenderContext
        {
            private readonly Matrix _transform;

            private RenderContext(Matrix transform, Vector2 scale, float opacity, Rect scissorRect, Rect childClipRect, Rect renderRect, bool moving = false, Vector2? restScale = null)
            {
                Moving = moving;
                RestScale = restScale ?? scale;
                _transform = transform;
                Scale = scale;
                Opacity = opacity;
                ScissorRect = scissorRect;
                ChildClipRect = childClipRect;
                RenderRect = renderRect;
            }

            public Vector2 Scale { get; }
            public float Opacity { get; }
            /// <summary>This control or an ancestor is in motion (animation, transition, squash, breathing).</summary>
            public bool Moving { get; }
            /// <summary>The scale without the controls' own Scale and squash (layout scale, popup zoom).</summary>
            public Vector2 RestScale { get; }
            public Matrix Transform => _transform;
            public Rect ScissorRect { get; }
            public Rect ChildClipRect { get; }
            public Rect RenderRect { get; }

            public static RenderContext Root(Rect scissorRect, float scale = 1f)
            {
                if (Math.Abs(scale - 1f) < 0.0001f)
                    return new RenderContext(Matrix.Identity, Vector2.One, 1, scissorRect, scissorRect, scissorRect);
                // LayoutScale: layout space -> pixels, applied to every control's render rect and scale.
                var pixels = new Rect(scissorRect.Left * scale, scissorRect.Top * scale, scissorRect.Width * scale, scissorRect.Height * scale);
                return new RenderContext(Matrix.CreateScale(scale, scale, 1), new Vector2(scale, scale), 1, pixels, pixels, pixels);
            }

            public RenderContext ForControl(Control control)
            {
                var transform = control.GetRenderTransform() * _transform;
                // The rest pose of a deformed control renders still; the mesh carries the motion.
                var moving = Moving || (control.IsInMotion && !control.RenderTransformSuppressed);
                var layoutRect = control.ClippingRect;
                var renderRect = TransformRect(layoutRect, transform);
                renderRect = moving
                    ? DevicePixels.KeepVisible(renderRect, layoutRect.Width * RestScale.X, layoutRect.Height * RestScale.Y)
                    : DevicePixels.KeepVisible(renderRect, renderRect.Width, renderRect.Height);
                // Drop shadows, the focus ring and ink (text outlines, glows) render outside the
                // control's bounds; widen the scissor so they survive.
                var overflow = VisualOverflow(control);
                // Overflow is in layout lengths; the render rect is already scaled.
                var overflowScale = Math.Max(Scale.X * control.DrawnScale.X, Scale.Y * control.DrawnScale.Y);
                var scissorSource = HasOverflow(overflow)
                    ? renderRect + new Thickness(overflow.Left * overflowScale, overflow.Top * overflowScale, overflow.Right * overflowScale, overflow.Bottom * overflowScale)
                    : renderRect;
                // In motion, edges are drawn anti-aliased at fractional positions: their soft last pixel
                // reaches up to one pixel past the box and must not be cut off (it would pop in and out).
                if (moving)
                    scissorSource += new Thickness(1);
                var scissorRect = ChildClipRect ^ scissorSource;
                // Only controls that clip their content (e.g. ScrollViewer) shrink the clip for
                // descendants; everything else inherits it so overflowing shadows survive.
                var childClipRect = control.ClipsDescendants ? ChildClipRect ^ renderRect : ChildClipRect;
                var stretch = control.RenderTransformSuppressed ? Vector2.One : control.StretchDiagonal;
                var ownScale = control.RenderTransformSuppressed ? Vector2.One : control.DrawnScale;
                var scale = new Vector2(Scale.X * ownScale.X * stretch.X, Scale.Y * ownScale.Y * stretch.Y);
                var opacity = Opacity * MathHelper.Clamp((float)control.ShownOpacity * control.PresenceOpacity, 0, 1);
                return new RenderContext(transform, scale, opacity, scissorRect, childClipRect, renderRect, moving, RestScale);
            }

            /// <summary>How far a control draws past its own rect, in layout units: drop shadows, the
            /// focus ring (offset ring, glow) and its ink overflow (<see cref="Control.GetInkOverflow"/>).</summary>
            public static Thickness VisualOverflow(Control control)
            {
                var extent = 0f;
                for (var shadow = control.Shadow; shadow != null; shadow = shadow.Also)
                {
                    if (!shadow.Inset)
                        extent = Math.Max(extent, shadow.Blur + shadow.Spread + Math.Max(Math.Abs(shadow.Offset.X), Math.Abs(shadow.Offset.Y)));
                }
                if (control.IsFocusVisualShown)
                    extent = Math.Max(extent, 2 + control.FocusBorderWidth * 4);
                var ink = control.GetInkOverflow();
                return new Thickness(
                    Math.Max(extent, ink.Left), Math.Max(extent, ink.Top),
                    Math.Max(extent, ink.Right), Math.Max(extent, ink.Bottom));
            }

            /// <summary>
            ///     This context moved by a layout-space <paramref name="placement"/> that scales by <paramref name="scale"/>,
            ///     at <paramref name="opacity"/>; drawn as motion (subpixel). For shared-element flights.
            /// </summary>
            public RenderContext Placed(Matrix placement, Vector2 scale, float opacity)
                => new RenderContext(placement * _transform, Scale * scale, Opacity * opacity, ScissorRect, ChildClipRect, RenderRect, true, RestScale);

            /// <summary>This context at <paramref name="factor"/> of its opacity.</summary>
            public RenderContext Faded(float factor)
                => new RenderContext(_transform, Scale, Opacity * factor, ScissorRect, ChildClipRect, RenderRect, Moving, RestScale);

            public static bool HasOverflow(Thickness overflow)
                => overflow.Left > 0 || overflow.Top > 0 || overflow.Right > 0 || overflow.Bottom > 0;

            /// <summary>A layout rect in this context's render space.</summary>
            public Rect ToRender(Rect layoutRect) => TransformRect(layoutRect, _transform);

            /// <summary>
            ///     The same context drawn into an offscreen layer whose origin sits at (-offsetX, -offsetY)
            ///     on screen: transform, render rect and clips shift with it, the clips are limited to the
            ///     layer, opacity stays.
            /// </summary>
            public RenderContext Translated(float offsetX, float offsetY, int width, int height)
            {
                var layer = new Rect(0, 0, width, height);
                return new RenderContext(_transform * Matrix.CreateTranslation(offsetX, offsetY, 0), Scale, Opacity,
                    Shift(ScissorRect, offsetX, offsetY) ^ layer, Shift(ChildClipRect, offsetX, offsetY) ^ layer, Shift(RenderRect, offsetX, offsetY), Moving, RestScale);
            }

            private static Rect Shift(Rect rect, float x, float y) => new Rect(rect.Left + x, rect.Top + y, rect.Width, rect.Height);

            /// <summary>
            ///     Root context of a cached layer: the same transform shifted by the texture origin, full
            ///     opacity (ancestor opacity is applied when compositing) and the texture as clip.
            /// </summary>
            public RenderContext ForLayer(float offsetX, float offsetY, int width, int height)
            {
                var layer = new Rect(0, 0, width, height);
                return new RenderContext(_transform * Matrix.CreateTranslation(offsetX, offsetY, 0), Scale, 1, layer, layer, layer, Moving, RestScale);
            }

            internal static Rect TransformRect(Rect rect, Matrix transform)
            {
                var topLeft = Vector2.Transform(new Vector2(rect.Left, rect.Top), transform);
                var topRight = Vector2.Transform(new Vector2(rect.Right, rect.Top), transform);
                var bottomLeft = Vector2.Transform(new Vector2(rect.Left, rect.Bottom), transform);
                var bottomRight = Vector2.Transform(new Vector2(rect.Right, rect.Bottom), transform);

                var left = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
                var top = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
                var right = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
                var bottom = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));
                return new Rect(left, top, right - left, bottom - top);
            }
        }

        /// <summary>What text was measured with. A runtime font measures in the pixels it is drawn with, so another scale
        /// (a resized window with a <see cref="ScreenEngineOptions.LayoutScale"/>) counts like another font or text scale.</summary>
        private readonly record struct TextMeasure(long Version, float PixelsPerUnit);

        private TextMeasure CurrentTextMeasure
            => new TextMeasure(MonoGame.PortableUI.Text.TextScaling.Version + FontManager.DynamicFontVersion, ScreenEngine?.DrawScale ?? 1);

        /// <summary>
        ///     Takes over what changed for the whole app: theme, text measures, language. Part of every update; a screen that
        ///     is drawn without being updated gets it from <see cref="ScreenEngine.Update"/>.
        /// </summary>
        internal void ApplyGlobalChanges()
        {
            var themeVersion = ThemeVersion.Current;
            // A screen showing an old look keeps it whatever the current theme becomes.
            if ((_appliedThemeVersion != themeVersion && ThemeOverride == null) || _themeRefreshRequested)
            {
                _appliedThemeVersion = themeVersion;
                ScreenEngine?.InvalidateLayerCaches();
                _themeRefreshRequested = false;
                RefreshThemeForTree(_mainGrid);
                if (_flyOut != null)
                    RefreshThemeForTree(_flyOut);
                if (_toolTip != null)
                    RefreshThemeForTree(_toolTip);
                RefreshAdorners(theme: true);
                InvalidateLayout(true);
            }

            var textMeasure = CurrentTextMeasure;
            if (_appliedTextMeasure != textMeasure)
            {
                _appliedTextMeasure = textMeasure;
                ScreenEngine?.InvalidateLayerCaches();
                RefreshTextScaleForTree(_mainGrid);
                if (_flyOut != null)
                    RefreshTextScaleForTree(_flyOut);
                if (_toolTip != null)
                    RefreshTextScaleForTree(_toolTip);
                RefreshAdorners(theme: false);
                InvalidateLayout(true);
            }

            var localizationVersion = MonoGame.PortableUI.Localization.Localizer.GlobalVersion;
            if (_appliedLocalizationVersion != localizationVersion)
            {
                _appliedLocalizationVersion = localizationVersion;
                ScreenEngine?.InvalidateLayerCaches();
                RefreshLocalizationForTree(_mainGrid);
                if (_flyOut != null)
                    RefreshLocalizationForTree(_flyOut);
            }
        }

        internal void Update()
        {
            if (!Initialized)
            {
                InvalidateLayout(true);
                Initialized = true;
            }

            var inputSource = InputSource ?? DeviceInputSource.Instance;
            if (ReferenceEquals(inputSource, DeviceInputSource.Instance) && ScreenEngine is { ReadsDeviceInput: false })
            {
                // Window in the background: the real devices are someone else's (see InputWhenInactive).
                _inactiveInput ??= new InactiveWindowInputSource();
                DeviceInputSource.Instance.DiscardClicks();
                if (!_deviceInputSuspended)
                {
                    _deviceInputSuspended = true;
                    _inactiveInput.ScrollWheelValue = LastScrollWheelValue;
                    _inactiveInput.HorizontalScrollWheelValue = LastHorizontalScrollWheelValue;
                }
                inputSource = _inactiveInput;
            }
            else if (_deviceInputSuspended)
            {
                // Back in front: wheel turns made over the inactive window are not a scroll now.
                _deviceInputSuspended = false;
                LastScrollWheelValue = inputSource.ScrollWheelValue;
                LastHorizontalScrollWheelValue = inputSource.HorizontalScrollWheelValue;
            }
            // All downstream consumers work in UI space: undo the CRT barrel displacement here.
            var mousePosition = TransformPointerPosition(inputSource.MousePosition);
            var pressedMouseButtons = SnapshotPressedMouseButtons(inputSource.PressedMouseButtons);
            var resyncing = _resyncInput;
            if (resyncing)
            {
                // Just became the active screen: a button still held from the press that changed
                // screens (e.g. the scrim tap closing a modal) is not a new press here, so its
                // release cannot click whatever lies under the pointer.
                _resyncInput = false;
                MouseButtonStates[MouseButton.Left] = GetButtonState(pressedMouseButtons, MouseButton.Left);
                MouseButtonStates[MouseButton.Right] = GetButtonState(pressedMouseButtons, MouseButton.Right);
                MouseButtonStates[MouseButton.Middle] = GetButtonState(pressedMouseButtons, MouseButton.Middle);
                TakePointerAsItIs(inputSource, mousePosition);
            }
            // Read touches once per update: TouchPanel.GetState() consumes the press, so a second
            // read in the same frame would only ever see Moved/Released and taps would be lost.
            var touchCollection = inputSource.Touches;
            if (pressedMouseButtons.Count > 0 || touchCollection.Count > 0)
                _keyboardNavigationActive = false;
            TouchLocation touchState = default(TouchLocation);
            var hasTouch = touchCollection.Count > 0;
            if (hasTouch)
            {
                touchState = touchCollection[0];
            }
            // A finger that went down on another screen (the scrim tap that closed a modal) is not this screen's
            // gesture: none of it - moves, release - reaches it until the finger lifts.
            if (resyncing && hasTouch && touchState.State != TouchLocationState.Pressed)
                _touchFromOtherScreen = true;
            if (_touchFromOtherScreen)
            {
                if (hasTouch && touchState.State == TouchLocationState.Pressed)
                {
                    _touchFromOtherScreen = false;
                }
                else
                {
                    if (!hasTouch || touchState.State is TouchLocationState.Released or TouchLocationState.Invalid)
                        _touchFromOtherScreen = false;
                    hasTouch = false;
                    touchState = default;
                }
            }
            var touchPosition = hasTouch ? TransformPointerPosition((PointF)touchState.Position.ToPoint()) : LastTouchPosition;
            TrackInputActivity(inputSource, mousePosition, pressedMouseButtons.Count, hasTouch, touchState.State);

            Control content;

            if (FlyOut != null)
            {
                content = FlyOut;
                _pointerAdorner = null;
            }
            else
                content = RouteAdornerPress(hasTouch, touchState.State, touchPosition, mousePosition, pressedMouseButtons) ?? (Control)_mainGrid;

            ApplyGlobalChanges();

            // One coalesced layout pass per frame, before timers/input read control rects.
            PerformLayoutIfDirty();

            if (_bringFocusIntoView)
            {
                _bringFocusIntoView = false;
                if (FocusEngine?.FocusedControl is { } focused && ReferenceEquals(focused.Screen, this))
                {
                    BringIntoView(focused);
                    PerformLayoutIfDirty();
                }
            }

            // Timers/animations tick for the whole screen even while a flyout is open — only input
            // routing is restricted to the flyout (`content`), otherwise background tweens freeze.
            UpdateTimersForTree(_mainGrid);
            if (_flyOut != null)
                UpdateTimersForTree(_flyOut);
            if (_toolTip != null)
                UpdateTimersForTree(_toolTip);
            if (_dismissingFlyOut != null)
                UpdateTimersForTree(_dismissingFlyOut);
            if (_dismissingToolTip != null)
                UpdateTimersForTree(_dismissingToolTip);
            UpdateAdorners();
            LeaveDetachedControls();
            CloseDetachedToolTip();

            if (IgnoresInput)
                return;

            HandleKeyboardInput(inputSource, resyncing);
            HandleGamePadInput(inputSource, resyncing);

            if (RoutePinch(touchCollection, content))
            {
                LastTouchPosition = touchPosition;
                return;
            }

            if (_activeDrag is { } drag)
            {
                var dragPosition = drag.IsTouchDrag ? touchPosition : mousePosition;
                var pointerReleased = drag.IsTouchDrag
                    ? !hasTouch || touchState.State == TouchLocationState.Released
                    : GetButtonState(pressedMouseButtons, MouseButton.Left) == ButtonState.Released;

                if (inputSource.KeyboardState.IsKeyDown(Keys.Escape)
                    || (!drag.IsTouchDrag && GetButtonState(pressedMouseButtons, MouseButton.Right) == ButtonState.Pressed))
                    CancelDrag();
                else if (pointerReleased)
                    CompleteDrag(drag, dragPosition);
                else
                    UpdateDrag(drag, dragPosition, content);

                // Keep bookkeeping in sync while normal routing is suspended.
                MouseButtonStates[MouseButton.Left] = GetButtonState(pressedMouseButtons, MouseButton.Left);
                MouseButtonStates[MouseButton.Right] = GetButtonState(pressedMouseButtons, MouseButton.Right);
                MouseButtonStates[MouseButton.Middle] = GetButtonState(pressedMouseButtons, MouseButton.Middle);
                LastMousePosition = mousePosition;
                if (hasTouch)
                    LastTouchPosition = touchPosition;
                LastScrollWheelValue = inputSource.ScrollWheelValue;
                return;
            }

            if (touchCollection.Count > 0)
            {
                _lastTouchTime = ScreenSystem.TotalTime;
                _mouseAtLastTouch = mousePosition;
            }
            // Touch platforms move the mouse to the finger; that pointer must not hover controls
            // (a tapped button would stay highlighted, a list row under a lifted finger light up after
            // a scroll). A real mouse, used apart from touch, hovers as soon as it moves.
            var pointerIsTouch = !(ScreenEngine?.Options.HoverOnTouch ?? false)
                && (touchCollection.Count > 0
                    || (_lastTouchTime is { } touchedAt && (ScreenSystem.TotalTime - touchedAt).TotalMilliseconds < 600)
                    || _mouseAtLastTouch == mousePosition);
            if (pointerIsTouch)
                VisualTreeHelper.LeaveUnreached(content, ReusePointerArgs(ref _hoverArgs, _hoverButtons, new PointF(-1, -1), null), reachable: false);

            if (mousePosition != LastMousePosition)
            {
                if (!RouteCapturedMouseMove(mousePosition, pressedMouseButtons))
                {
                    var args = ReusePointerArgs(ref _moveArgs, _moveButtons, mousePosition, pressedMouseButtons);
                    if (!pointerIsTouch)
                        VisualTreeHelper.EnterReached(content, args);
                    VisualTreeHelper.IterateVisualTree(content, args, _mouseMovePredicate, MouseMoveAction, null);
                    VisualTreeHelper.LeaveUnreached(content, args);
                    LeaveAdornersExcept(content, args);
                }
                LastMousePosition = mousePosition;
                _hoverStale = false;
            }
            else if (_hoverStale && !pointerIsTouch && _capturedMouseControl == null && pressedMouseButtons.Count == 0)
            {
                _hoverStale = false;
                RefreshHoverInPlace(content, mousePosition);
            }

            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Left), ButtonState.Pressed, MouseButton.Left, mousePosition, content, (c, a) => c.OnMouseDown(a));
            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Left), ButtonState.Released, MouseButton.Left, mousePosition, content, (c, a) => c.OnMouseUp(a));
            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Right), ButtonState.Pressed, MouseButton.Right, mousePosition, content, (c, a) => c.OnMouseDown(a));
            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Right), ButtonState.Released, MouseButton.Right, mousePosition, content, (c, a) => c.OnMouseUp(a));
            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Middle), ButtonState.Pressed, MouseButton.Middle, mousePosition, content, (c, a) => c.OnMouseDown(a));
            HandleMouseButton(GetButtonState(pressedMouseButtons, MouseButton.Middle), ButtonState.Released, MouseButton.Middle, mousePosition, content, (c, a) => c.OnMouseUp(a));
            if (inputSource.ScrollWheelValue != LastScrollWheelValue)
            {
                var args = new ScrollWheelChangedEventArgs(mousePosition, inputSource.ScrollWheelValue - LastScrollWheelValue)
                {
                    // Shift + wheel scrolls sideways, as in browsers and editors.
                    IsHorizontal = inputSource.KeyboardState.IsKeyDown(Keys.LeftShift) || inputSource.KeyboardState.IsKeyDown(Keys.RightShift)
                };

                VisualTreeHelper.IterateVisualTree(content, args, (c, a) => c.ClippingRect.Contains(a.Position), (c, a) => { c.OnScrollWheelChanged(a); }, null);

                LastScrollWheelValue = inputSource.ScrollWheelValue;
            }
            if (inputSource.HorizontalScrollWheelValue != LastHorizontalScrollWheelValue)
            {
                // Tilt right is positive; the scroll handler treats positive Delta as "towards start".
                var args = new ScrollWheelChangedEventArgs(mousePosition, LastHorizontalScrollWheelValue - inputSource.HorizontalScrollWheelValue) { IsHorizontal = true };
                VisualTreeHelper.IterateVisualTree(content, args, (c, a) => c.ClippingRect.Contains(a.Position), (c, a) => { c.OnScrollWheelChanged(a); }, null);
                LastHorizontalScrollWheelValue = inputSource.HorizontalScrollWheelValue;
            }


            if (hasTouch && touchState.State == TouchLocationState.Pressed)
            {
                // A tap outside the focused text field may unfocus it once the finger lifts (see TapOutsideUnfocusesText).
                _tapOutsideText = ReferenceEquals(content, _mainGrid) && ScreenEngine?.Options.TapOutsideUnfocusesText != false
                    && FocusEngine?.FocusedControl is TextBox { Screen: var owner } focusedText && ReferenceEquals(owner, this)
                    && !focusedText.ClippingRect.Contains(touchPosition) ? focusedText : null;
                _tapOutsidePoint = touchPosition;
                var args = new TouchEventArgs(touchPosition);
                _previewed.Clear();
                VisualTreeHelper.PreviewTouchDown(content, args, _previewed);
                Control? takenBy = null;
                if (args.CaughtBy is { } catcher)
                {
                    // A finger on moving content only stops it (Android's catch): nothing below is pressed.
                    foreach (var previewed in _previewed)
                    {
                        if (!ReferenceEquals(previewed, catcher))
                            previewed.OnPreviewWithdrawn();
                    }
                    TouchScrollOwner = catcher;
                }
                else
                {
                    VisualTreeHelper.IterateVisualTree(content, args,
                        (c, a) => c.ClippingRect.Contains(a.Position),
                        (c, a) =>
                        {
                            c.OnTouchDown(a);
                            if (a.Handled)
                                takenBy ??= c;
                        },
                        null
                        );
                }
                // The preview reached every scroll viewer under the finger, also one lying under the control that took
                // the touch (a tab bar over a list): only those it lies in keep following the finger.
                if (takenBy != null)
                {
                    foreach (var previewed in _previewed)
                    {
                        if (!previewed.ContainsInTree(takenBy))
                            previewed.OnPreviewWithdrawn();
                    }
                }
                LastTouchPosition = touchPosition;
            }
            if (hasTouch && touchState.State == TouchLocationState.Released && _tapOutsideText is { } tapped)
            {
                _tapOutsideText = null;
                // Only a tap: no scroll took the finger, it stayed put, and nothing it touched took focus.
                if (TouchScrollOwner == null && ReferenceEquals(FocusEngine?.FocusedControl, tapped)
                    && Math.Abs(touchPosition.X - _tapOutsidePoint.X) <= TapOutsideSlop && Math.Abs(touchPosition.Y - _tapOutsidePoint.Y) <= TapOutsideSlop)
                    FocusEngine!.FocusedControl = null;
            }
            // Touch capture: the scroll viewer that took the drag gets every move and the release,
            // wherever the finger is, as if the whole screen belonged to it until the finger lifts.
            if (hasTouch && TouchScrollOwner is { } scrollOwner
                && (touchState.State == TouchLocationState.Moved || touchState.State == TouchLocationState.Released))
            {
                if (!ReferenceEquals(scrollOwner.Screen, this) || !scrollOwner.IsEffectivelyInteractive)
                {
                    TouchScrollOwner = null;
                }
                else
                {
                    var capturedArgs = ReuseTouchArgs(touchPosition);
                    if (touchState.State == TouchLocationState.Released)
                    {
                        scrollOwner.OnTouchUp(capturedArgs);
                        TouchScrollOwner = null;
                    }
                    else if (touchPosition != LastTouchPosition)
                    {
                        scrollOwner.OnTouchMove(capturedArgs);
                    }
                    LastTouchPosition = touchPosition;
                    return;
                }
            }

            if (hasTouch && touchState.State == TouchLocationState.Released)
            {
                var args = new TouchEventArgs(touchPosition);
                VisualTreeHelper.IterateVisualTree(content, args,
                    (c, a) => c.ClippingRect.Contains(a.Position),
                    (c, a) => { c.OnTouchUp(a); },
                    null
                    );
            }
            if (hasTouch && touchState.State == TouchLocationState.Moved && touchPosition != LastTouchPosition)
            {
                var args = ReuseTouchArgs(touchPosition);
                // Made once: it reads LastTouchPosition through this screen, so an inline lambda was a new delegate per move.
                _touchMovePredicate ??= (c, a) => c.ClippingRect.Contains(a.Position) || c.ClippingRect.Contains(LastTouchPosition);
                VisualTreeHelper.IterateVisualTree(content, args,
                    _touchMovePredicate,
                    (c, a) =>
                    {
                        if (c.ClippingRect.Contains(a.Position))
                            c.OnTouchMove(a);
                        else
                            c.OnTouchCancel(a);
                    },
                    null
                    );
                LastTouchPosition = touchPosition;
            }
        }

        /// <summary>
        ///     Maps a raw pointer position to UI space: undoes window scaling, then the display's
        ///     curvature (the only barrel there is — themes cannot curve the picture).
        /// </summary>
        /// <summary>
        ///     The topmost control at a place in the layout that takes the pointer: a button, or anything with a background.
        ///     Panels and labels without one let it through, as does everything hidden, disabled or not hit-test visible.
        ///     Tells a game whether a click belongs to the interface or to the world behind it.
        /// </summary>
        public Control? GetControlAt(PointF position)
        {
            return Find(FlyOut ?? (Control)_mainGrid, position);

            static Control? Find(Control control, PointF position)
            {
                if (control.IsGone || !control.IsVisible || !control.IsEnabled || !control.IsHitTestVisible)
                    return null;
                var inside = control.ClippingRect.Contains(position);
                if (!inside && control.ClipsDescendants)
                    return null;
                for (var i = control.VisualChildCount - 1; i >= 0; i--)
                {
                    if (Find(control.GetVisualChild(i), position) is { } child)
                        return child;
                }
                return inside && (control is Button || control.BackgroundBrush != null) ? control : null;
            }
        }

        private PointF TransformPointerPosition(PointF position)
        {
            // Pointer devices report window pixels; the UI lives in logical space when the frame is
            // scaled (and possibly letter-boxed) to fit the window, so undo the centring offset and
            // the scale before any further UI-space mapping.
            var engine = ScreenEngine;
            if (engine != null)
            {
                var renderScale = engine.RenderScale;
                var offset = engine.RenderOffset;
                if (renderScale > 0 && (renderScale != 1 || offset.X != 0 || offset.Y != 0))
                    position = new PointF((position.X - offset.X) / renderScale, (position.Y - offset.Y) / renderScale);
            }

            // Undo the display's geometry (CRT curvature) so the pointer hits what is visibly there.
            var effects = GetScreenPostEffects();
            if (PostEffectGeometry.MovesPixels(effects) && ScreenRect.Width > 0 && ScreenRect.Height > 0)
                position = PostEffectGeometry.DisplayToUi(effects, position, ScreenRect);

            // Text mode: the pointer exists per character cell. Snapped after the curvature is
            // undone, so a click near the curved edge lands in the cell that is visibly there.
            if (engine?.Options.TextGrid is { } grid && ScreenRect.Width > 0 && ScreenRect.Height > 0 && ScreenRect.Contains(position))
                position = grid.Snap(position, ScreenRect);

            return position;
        }

        private PointF _activityMousePosition;

        /// <summary>The mouse moved in this update (hover sounds only for real pointer moves, not for
        /// content scrolling under a resting pointer).</summary>
        internal bool PointerMovedThisUpdate { get; private set; }
        private int _activityPressedButtons;
        private int _activityPressedKeys;
        private int _activityScrollWheel;
        private int _activityHorizontalScrollWheel;
        private GamePadState _activityGamePad;

        /// <summary>
        ///     Just became the active screen: the wheel and the pointer start from where they are now. Compared with this
        ///     screen's own last update (zero for a new one), every turn made on other screens would scroll here, and a
        ///     resting pointer would count as moved - it would take the focus and make the mouse the last used device.
        ///     After a touch the pointer is where the finger was and hovers nothing until it moves.
        /// </summary>
        private void TakePointerAsItIs(IInputSource inputSource, PointF mousePosition)
        {
            LastScrollWheelValue = _activityScrollWheel = inputSource.ScrollWheelValue;
            LastHorizontalScrollWheelValue = _activityHorizontalScrollWheel = inputSource.HorizontalScrollWheelValue;
            _activityMousePosition = mousePosition;
            if (ScreenEngine?.LastInputDevice == Haptics.UiInputDevice.Touch)
                _mouseAtLastTouch = mousePosition;
        }

        /// <summary>Any pointer, wheel, key or gamepad activity asks the engine to draw (OnDemand).</summary>
        private void TrackInputActivity(IInputSource inputSource, PointF mousePosition, int pressedMouseButtonCount, bool hasTouch, TouchLocationState touchState)
        {
            var scrollWheel = inputSource.ScrollWheelValue;
            var horizontalScrollWheel = inputSource.HorizontalScrollWheelValue;
            var gamePad = inputSource.GamePad;
            PointerMovedThisUpdate = mousePosition != _activityMousePosition;
            if (ScreenEngine is { } engine)
            {
                if (hasTouch)
                    engine.LastInputDevice = Haptics.UiInputDevice.Touch;
                else if (pressedMouseButtonCount > 0 || PointerMovedThisUpdate || scrollWheel != _activityScrollWheel || horizontalScrollWheel != _activityHorizontalScrollWheel)
                    engine.LastInputDevice = Haptics.UiInputDevice.Mouse;
                else if (inputSource.KeyboardState.GetPressedKeyCount() > 0)
                    engine.LastInputDevice = Haptics.UiInputDevice.Keyboard;
                else if (gamePad.Buttons != _activityGamePad.Buttons || gamePad.DPad != _activityGamePad.DPad
                         || gamePad.ThumbSticks.Left.LengthSquared() > 0.25f || gamePad.ThumbSticks.Right.LengthSquared() > 0.25f)
                    engine.LastInputDevice = Haptics.UiInputDevice.GamePad;
            }
            var active = hasTouch || pressedMouseButtonCount > 0
                || mousePosition != _activityMousePosition
                || scrollWheel != _activityScrollWheel
                || horizontalScrollWheel != _activityHorizontalScrollWheel
                || inputSource.KeyboardState.GetPressedKeyCount() > 0
                || gamePad != _activityGamePad;
            // Presses and releases (not moves) may run handlers that change properties.
            var pressedKeys = inputSource.KeyboardState.GetPressedKeyCount();
            var touchEdge = hasTouch && touchState is TouchLocationState.Pressed or TouchLocationState.Released;
            if (touchEdge || pressedMouseButtonCount != _activityPressedButtons || pressedKeys != _activityPressedKeys
                || gamePad.Buttons != _activityGamePad.Buttons)
                ScreenEngine?.NoteDiscreteInput();
            _activityPressedButtons = pressedMouseButtonCount;
            _activityPressedKeys = pressedKeys;
            _activityMousePosition = mousePosition;
            _activityScrollWheel = scrollWheel;
            _activityHorizontalScrollWheel = horizontalScrollWheel;
            _activityGamePad = gamePad;
            if (active)
                ScreenEngine?.NoteInputActivity();
        }

        private void UpdateTimersForTree(Control control)
        {
            // Its own list: timer callbacks (animation completions, long press, tooltips) may reach code
            // that walks the tree with the shared scratch list (focus, navigation, theme refresh) and
            // would clear it under this loop. A nested call (a callback updating another tree) takes
            // a fresh list.
            var list = _updatingTimers ? new List<Control>() : _timerTreeScratch;
            var nested = _updatingTimers;
            _updatingTimers = true;
            try
            {
                list.Clear();
                VisualTreeHelper.AppendVisualTree(control, list, false);
                for (var i = 0; i < list.Count; i++)
                    list[i].UpdateTimers();
            }
            finally
            {
                list.Clear();
                _updatingTimers = nested;
            }
        }

        private readonly List<Control> _timerTreeScratch = new List<Control>();
        private bool _updatingTimers;

        private void RefreshThemeForTree(Control control)
        {
            _visualTreeScratch.Clear();
            VisualTreeHelper.AppendVisualTree(control, _visualTreeScratch);
            foreach (var visual in _visualTreeScratch)
            {
                visual.RefreshThemeResources();
                (visual as TextBlock)?.MeasureForThisScreen();
            }
            _visualTreeScratch.Clear();
        }

        private List<MouseButton> SnapshotPressedMouseButtons(IReadOnlyCollection<MouseButton> pressedMouseButtons)
        {
            _pressedMouseButtonsScratch.Clear();
            if (pressedMouseButtons is List<MouseButton> list)
            {
                for (var i = 0; i < list.Count; i++)
                    _pressedMouseButtonsScratch.Add(list[i]);
            }
            else
            {
                foreach (var button in pressedMouseButtons)
                    _pressedMouseButtonsScratch.Add(button);
            }
            return _pressedMouseButtonsScratch;
        }

        private static ButtonState GetButtonState(IReadOnlyCollection<MouseButton> pressedMouseButtons, MouseButton button)
        {
            return pressedMouseButtons.Contains(button) ? ButtonState.Pressed : ButtonState.Released;
        }

        private Keys _repeatKey = Keys.None;
        private TimeSpan _nextKeyRepeatTime;
        private static readonly TimeSpan KeyRepeatInitialDelay = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan KeyRepeatInterval = TimeSpan.FromMilliseconds(45);

        private void HandleKeyboardInput(IInputSource inputSource, bool resyncing)
        {
            var keyboardState = inputSource.KeyboardState;
            var pressedKeyCount = keyboardState.GetPressedKeyCount();
            if (_pressedKeysBuffer.Length < pressedKeyCount)
                _pressedKeysBuffer = new Keys[Math.Max(8, pressedKeyCount)];
            keyboardState.GetPressedKeys(_pressedKeysBuffer);
            if (resyncing)
                TakeKeysFromOtherScreen(pressedKeyCount);
            pressedKeyCount = LeaveOutKeysFromOtherScreen(pressedKeyCount);
            var modifiers = GetKeyboardModifiers(keyboardState);

            var focusedControl = DropFocusIfNotInteractive();

            // Focus is per engine while several screens can update per frame (UISurfaces, overlays):
            // only the screen that owns the focused control - or any screen while nothing is focused -
            // processes keys, or every screen would apply the same backspace or arrow once each.
            // Unattached controls keep the legacy routing.
            if (focusedControl != null && focusedControl.Screen != null && focusedControl.Screen != this)
            {
                SwapPressedKeyBuffers(pressedKeyCount);
                _repeatKey = Keys.None;
                return;
            }

            // Released keys first, so a key released and pressed again within one poll still pairs.
            for (var i = 0; i < _lastPressedKeyCount; i++)
            {
                var key = _lastPressedKeysBuffer[i];
                if (Array.IndexOf(_pressedKeysBuffer, key, 0, pressedKeyCount) < 0)
                    RaiseKeyUp(focusedControl, key, modifiers);
            }

            for (var i = 0; i < pressedKeyCount; i++)
            {
                var key = _pressedKeysBuffer[i];
                if (Array.IndexOf(_lastPressedKeysBuffer, key, 0, _lastPressedKeyCount) >= 0)
                    continue;

                // Typematic: one long pause after the first hit, then fast repeats while held.
                if (!IsModifierKey(key))
                {
                    _repeatKey = key;
                    _nextKeyRepeatTime = ScreenSystem.TotalTime + KeyRepeatInitialDelay;
                }

                // Every key goes to the focused control and bubbles up to the screen first; only keys
                // nobody claimed get the screen's own meaning.
                if (RaiseKeyDown(focusedControl, key, modifiers, isRepeat: false))
                    continue;
                if (HandleUnclaimedKey(focusedControl, key, modifiers))
                {
                    // Tab and Escape moved focus or closed a popup: the rest of this frame's keys
                    // belong to the new state.
                    SwapPressedKeyBuffers(pressedKeyCount);
                    _repeatKey = Keys.None;
                    return;
                }
                focusedControl = FocusEngine?.FocusedControl ?? focusedControl;
            }

            if (_repeatKey != Keys.None)
            {
                if (!keyboardState.IsKeyDown(_repeatKey))
                {
                    _repeatKey = Keys.None;
                }
                else if (ScreenSystem.TotalTime >= _nextKeyRepeatTime)
                {
                    var target = FocusEngine?.FocusedControl ?? focusedControl;
                    if (target == null || target.Screen == null || target.Screen == this)
                    {
                        if (!RaiseKeyDown(target, _repeatKey, modifiers, isRepeat: true) && target != null
                            && TryGetKeyboardCommand(_repeatKey, modifiers) is { } command)
                            DispatchCommand(target, command, modifiers);
                    }
                    _nextKeyRepeatTime = ScreenSystem.TotalTime + KeyRepeatInterval;
                }
            }

            SwapPressedKeyBuffers(pressedKeyCount);
        }

        /// <summary>
        ///     Just became the active screen: keys that are held but did not go down here (the Escape that closed the page
        ///     above, the Enter that opened this one) stay with the screen they were pressed on. Keys that went down here
        ///     before the screen was covered remain its own, they only stop repeating.
        /// </summary>
        private void TakeKeysFromOtherScreen(int pressedKeyCount)
        {
            _repeatKey = Keys.None;
            for (var i = 0; i < pressedKeyCount; i++)
            {
                var key = _pressedKeysBuffer[i];
                if (Array.IndexOf(_lastPressedKeysBuffer, key, 0, _lastPressedKeyCount) < 0 && !_keysFromOtherScreen.Contains(key))
                    _keysFromOtherScreen.Add(key);
            }
        }

        /// <summary>
        ///     Takes the keys of another screen out of this update's pressed keys and returns how many are left, so nothing of
        ///     them - press, repeat, release - happens here. Once let go, a key is an ordinary one again.
        /// </summary>
        private int LeaveOutKeysFromOtherScreen(int pressedKeyCount)
        {
            for (var i = _keysFromOtherScreen.Count - 1; i >= 0; i--)
            {
                var at = Array.IndexOf(_pressedKeysBuffer, _keysFromOtherScreen[i], 0, pressedKeyCount);
                if (at < 0)
                {
                    _keysFromOtherScreen.RemoveAt(i);
                    continue;
                }
                pressedKeyCount--;
                Array.Copy(_pressedKeysBuffer, at + 1, _pressedKeysBuffer, at, pressedKeyCount - at);
            }
            return pressedKeyCount;
        }

        /// <summary>
        ///     Raised for keys that go down while nothing on this screen claimed them on the way up
        ///     (the focused control and its parents, see <see cref="Control.KeyDown"/>), and for every key
        ///     while nothing is focused: the place for screen-wide shortcuts such as a menu bar's Alt+F
        ///     or F10. Set <see cref="KeyEventArgs.Handled"/> to keep the screen's own meaning (Tab,
        ///     Escape, arrows, editing commands) from running.
        /// </summary>
        public event KeyEventHandler? KeyDown;

        /// <summary>Raised for keys that go up, after the focused control and its parents.</summary>
        public event KeyEventHandler? KeyUp;

        private bool RaiseKeyDown(Control? focusedControl, Keys key, KeyboardModifiers modifiers, bool isRepeat)
        {
            var args = new KeyEventArgs(key, modifiers, isRepeat);
            for (var control = focusedControl; control != null && !args.Handled; control = control.Parent as Control)
                control.RaiseKeyDown(args);
            if (!args.Handled)
                KeyDown?.Invoke(this, args);
            if (args.Handled)
                _keyboardNavigationActive = true;
            return args.Handled;
        }

        private void RaiseKeyUp(Control? focusedControl, Keys key, KeyboardModifiers modifiers)
        {
            var args = new KeyEventArgs(key, modifiers);
            for (var control = focusedControl; control != null && !args.Handled; control = control.Parent as Control)
                control.RaiseKeyUp(args);
            if (!args.Handled)
                KeyUp?.Invoke(this, args);
        }

        /// <summary>The screen's own meaning of a key nobody claimed. Returns true when it moved focus or
        /// closed something (Tab, Escape), which ends this frame's key processing.</summary>
        private bool HandleUnclaimedKey(Control? focusedControl, Keys key, KeyboardModifiers modifiers)
        {
            if (ScreenEngine?.Options.DebugOverlayKey is { } debugKey && key == debugKey)
            {
                ScreenEngine.ToggleDebugOverlay();
                return false;
            }

            if (key == Keys.Tab)
            {
                _keyboardNavigationActive = true;
                FocusNextTabStop((modifiers & KeyboardModifiers.Shift) != KeyboardModifiers.None);
                return true;
            }

            // Escape closes the open popup, otherwise requests "back".
            if (key == Keys.Escape)
            {
                _keyboardNavigationActive = true;
                RequestBack();
                return true;
            }

            if (focusedControl == null)
            {
                // With nothing focused an arrow key enters spatial navigation at the first stop.
                if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
                    FocusNextTabStop();
                return false;
            }

            if (TryGetKeyboardCommand(key, modifiers) is { } command)
                DispatchCommand(focusedControl, command, modifiers);
            return false;
        }

        private static bool IsModifierKey(Keys key) => key is Keys.LeftShift or Keys.RightShift or Keys.LeftControl
            or Keys.RightControl or Keys.LeftAlt or Keys.RightAlt or Keys.LeftWindows or Keys.RightWindows;

        /// <summary>Arrow commands the focused control does not use itself move focus spatially.</summary>
        private void DispatchCommand(Control focusedControl, KeyboardCommand command, KeyboardModifiers modifiers)
        {
            _keyboardNavigationActive = true;
            if (command == KeyboardCommand.ContextMenu)
            {
                if (focusedControl.ContextMenu != null)
                    focusedControl.OpenContextMenu();
                return;
            }

            if (DirectionOf(command) is { } direction && modifiers == KeyboardModifiers.None
                && !focusedControl.HandlesDirection(direction))
            {
                MoveFocus(direction);
                return;
            }

            focusedControl.OnKeyPressed(command, modifiers);
        }

        private static FocusDirection? DirectionOf(KeyboardCommand command)
        {
            return command switch
            {
                KeyboardCommand.CursorLeft => FocusDirection.Left,
                KeyboardCommand.CursorRight => FocusDirection.Right,
                KeyboardCommand.CursorUp => FocusDirection.Up,
                KeyboardCommand.CursorDown => FocusDirection.Down,
                _ => null
            };
        }

        private static KeyboardCommand ToCursorCommand(FocusDirection direction)
        {
            return direction switch
            {
                FocusDirection.Left => KeyboardCommand.CursorLeft,
                FocusDirection.Right => KeyboardCommand.CursorRight,
                FocusDirection.Up => KeyboardCommand.CursorUp,
                _ => KeyboardCommand.CursorDown
            };
        }

        private readonly List<Control> _focusCandidates = new List<Control>();

        /// <summary>
        ///     Moves focus to the nearest focusable control in <paramref name="direction"/> (arrow
        ///     keys, D-pad). Candidates must lie beyond the current control in that direction; the
        ///     score favours small distance along the direction and penalises sideways offset, so
        ///     focus follows rows and columns. Inside an open popup only its controls are candidates.
        ///     With nothing focused, the first tab stop is focused. Returns false when nothing moved.
        /// </summary>
        public bool MoveFocus(FocusDirection direction)
        {
            var current = FocusEngine?.FocusedControl;
            if (current == null || current.Screen != this)
            {
                FocusNextTabStop();
                return FocusEngine?.FocusedControl != null;
            }

            _focusCandidates.Clear();
            VisualTreeHelper.AppendVisualTree(_flyOut ?? (Control)_mainGrid, _focusCandidates, false);

            var from = current.ClippingRect;
            Control? best = null;
            var bestScore = float.MaxValue;
            foreach (var candidate in _focusCandidates)
            {
                if (ReferenceEquals(candidate, current) || !candidate.IsEffectiveTabStop || !candidate.IsEffectivelyInteractive)
                    continue;

                var to = candidate.ClippingRect;
                if (to.Width <= 0 || to.Height <= 0)
                    continue;

                if (!TryScoreFocusCandidate(from, to, direction, out var score) || score >= bestScore)
                    continue;
                best = candidate;
                bestScore = score;
            }

            if (best == null && WrapFocusNavigation)
                best = FindWrapTarget(current, from, direction);

            _focusCandidates.Clear();
            if (best == null)
                return false;

            best.Focus();
            BringIntoView(best);
            ScreenEngine?.PlayFeedback(Audio.UiSound.FocusMove, best);
            return true;
        }

        // Nothing beyond the current control: the candidate furthest the other way, preferring the
        // ones in the same row/column (the first entry of a menu after its last).
        private Control? FindWrapTarget(Control current, Rect from, FocusDirection direction)
        {
            const float sidewaysWeight = 2f;
            Control? best = null;
            var bestScore = float.MaxValue;
            foreach (var candidate in _focusCandidates)
            {
                if (ReferenceEquals(candidate, current) || !candidate.IsEffectiveTabStop || !candidate.IsEffectivelyInteractive)
                    continue;
                var to = candidate.ClippingRect;
                if (to.Width <= 0 || to.Height <= 0)
                    continue;
                float position, sideways;
                switch (direction)
                {
                    case FocusDirection.Down:
                        position = to.Top;
                        sideways = Gap(from.Left, from.Right, to.Left, to.Right);
                        break;
                    case FocusDirection.Up:
                        position = -to.Bottom;
                        sideways = Gap(from.Left, from.Right, to.Left, to.Right);
                        break;
                    case FocusDirection.Right:
                        position = to.Left;
                        sideways = Gap(from.Top, from.Bottom, to.Top, to.Bottom);
                        break;
                    default:
                        position = -to.Right;
                        sideways = Gap(from.Top, from.Bottom, to.Top, to.Bottom);
                        break;
                }
                var score = position + sidewaysWeight * sideways;
                if (score >= bestScore)
                    continue;
                best = candidate;
                bestScore = score;
            }
            return best;
        }

        internal static bool TryScoreFocusCandidate(Rect from, Rect to, FocusDirection direction, out float score)
        {
            const float sidewaysWeight = 2f;
            var fromCenterX = from.Left + from.Width / 2;
            var fromCenterY = from.Top + from.Height / 2;
            var toCenterX = to.Left + to.Width / 2;
            var toCenterY = to.Top + to.Height / 2;
            float primary;
            float sideways;
            bool beyond;
            switch (direction)
            {
                case FocusDirection.Right:
                    beyond = toCenterX > fromCenterX;
                    primary = to.Left - from.Right;
                    sideways = Gap(from.Top, from.Bottom, to.Top, to.Bottom);
                    break;
                case FocusDirection.Left:
                    beyond = toCenterX < fromCenterX;
                    primary = from.Left - to.Right;
                    sideways = Gap(from.Top, from.Bottom, to.Top, to.Bottom);
                    break;
                case FocusDirection.Down:
                    beyond = toCenterY > fromCenterY;
                    primary = to.Top - from.Bottom;
                    sideways = Gap(from.Left, from.Right, to.Left, to.Right);
                    break;
                default:
                    beyond = toCenterY < fromCenterY;
                    primary = from.Top - to.Bottom;
                    sideways = Gap(from.Left, from.Right, to.Left, to.Right);
                    break;
            }

            score = Math.Max(0, primary) + sidewaysWeight * sideways;
            return beyond;
        }

        // Distance between two 1-D ranges (0 when they overlap).
        private static float Gap(float aStart, float aEnd, float bStart, float bEnd)
        {
            if (bEnd < aStart)
                return aStart - bEnd;
            if (bStart > aEnd)
                return bStart - aEnd;
            return 0;
        }

        /// <summary>Scrolls every ScrollViewer around <paramref name="control"/> so it is visible.</summary>
        internal static void BringIntoView(Control control)
        {
            for (var parent = control.Parent as Control; parent != null; parent = parent.Parent as Control)
            {
                if (parent is ScrollViewer viewer)
                    viewer.BringIntoView(control);
            }
        }

        /// <summary>
        ///     Raised when the gamepad B button is pressed and no popup consumed it (the game decides
        ///     what "back" means: close a menu, NavigateBack, ...). Set Handled to mark it consumed.
        /// </summary>
        public event EventHandler<System.ComponentModel.HandledEventArgs>? BackRequested;

        private GamePadState _lastGamePad;
        private FocusDirection? _gamePadRepeatDirection;
        private TimeSpan _nextGamePadRepeatTime;
        private const float StickThreshold = 0.5f;

        /// <summary>Gamepad navigation. <paramref name="resyncing"/>: just became the active screen, so the buttons and the
        /// direction held now were pressed on another one and do nothing here until they are let go or change.</summary>
        private void HandleGamePadInput(IInputSource inputSource, bool resyncing)
        {
            var pad = inputSource.GamePad;
            var last = resyncing ? pad : _lastGamePad;
            _lastGamePad = pad;
            if (resyncing)
            {
                _gamePadRepeatDirection = GetPadDirection(pad);
                _nextGamePadRepeatTime = TimeSpan.MaxValue;
            }
            if (!pad.IsConnected)
            {
                _gamePadRepeatDirection = null;
                return;
            }

            // Same ownership rule as the keyboard: with several screens updating, only the one
            // holding focus (or any, while nothing is focused) reacts.
            var focused = DropFocusIfNotInteractive();
            if (focused != null && focused.Screen != null && focused.Screen != this)
                return;

            if (Pressed(pad, last, Buttons.LeftShoulder) || Pressed(pad, last, Buttons.RightShoulder))
                FocusNextTabStop(backwards: pad.IsButtonDown(Buttons.LeftShoulder));

            if (pad.Buttons != last.Buttons || pad.DPad != last.DPad)
                _keyboardNavigationActive = true;

            if (Pressed(pad, last, Buttons.A) && FocusEngine?.FocusedControl is { } activate)
                activate.OnKeyPressed(KeyboardCommand.Enter, KeyboardModifiers.None);

            if (Pressed(pad, last, Buttons.Y) && FocusEngine?.FocusedControl is { ContextMenu: not null } menuOwner)
                menuOwner.OpenContextMenu();

            if (Pressed(pad, last, Buttons.B))
                RequestBack();

            var direction = GetPadDirection(pad);
            if (direction == null)
            {
                _gamePadRepeatDirection = null;
                return;
            }

            if (direction != _gamePadRepeatDirection)
            {
                _gamePadRepeatDirection = direction;
                _nextGamePadRepeatTime = ScreenSystem.TotalTime + KeyRepeatInitialDelay;
                NavigateWithPad(direction.Value);
            }
            else if (ScreenSystem.TotalTime >= _nextGamePadRepeatTime)
            {
                _nextGamePadRepeatTime = ScreenSystem.TotalTime + GamePadRepeatInterval;
                NavigateWithPad(direction.Value);
            }
        }

        private static readonly TimeSpan GamePadRepeatInterval = TimeSpan.FromMilliseconds(120);

        private void NavigateWithPad(FocusDirection direction)
        {
            var focused = FocusEngine?.FocusedControl;
            if (focused != null && focused.Screen == this && focused.HandlesDirection(direction))
                focused.OnKeyPressed(ToCursorCommand(direction), KeyboardModifiers.None);
            else
                MoveFocus(direction);
        }

        /// <summary>Back action (gamepad B): closes an open popup first, otherwise raises BackRequested.</summary>
        public void RequestBack()
        {
            if (_flyOut != null)
            {
                ClearFlyOut();
                return;
            }

            if (BackRequested != null)
                ScreenEngine?.PlayFeedback(Audio.UiSound.Back, FocusEngine?.FocusedControl);
            BackRequested?.Invoke(this, new System.ComponentModel.HandledEventArgs());
        }

        private static bool Pressed(GamePadState pad, GamePadState last, Buttons button)
        {
            return pad.IsButtonDown(button) && !last.IsButtonDown(button);
        }

        private static FocusDirection? GetPadDirection(GamePadState pad)
        {
            if (pad.DPad.Up == ButtonState.Pressed)
                return FocusDirection.Up;
            if (pad.DPad.Down == ButtonState.Pressed)
                return FocusDirection.Down;
            if (pad.DPad.Left == ButtonState.Pressed)
                return FocusDirection.Left;
            if (pad.DPad.Right == ButtonState.Pressed)
                return FocusDirection.Right;

            var stick = pad.ThumbSticks.Left;
            if (Math.Abs(stick.X) < StickThreshold && Math.Abs(stick.Y) < StickThreshold)
                return null;
            if (Math.Abs(stick.X) > Math.Abs(stick.Y))
                return stick.X > 0 ? FocusDirection.Right : FocusDirection.Left;
            // XNA thumbstick Y points up.
            return stick.Y > 0 ? FocusDirection.Up : FocusDirection.Down;
        }

        /// <summary>Moves keyboard focus to the next (or previous) tab stop on this screen.
        /// Traversal order: controls with a non-negative <see cref="Control.TabIndex"/> first,
        /// ascending, then the rest in visual-tree order. Wraps around at both ends.</summary>
        public void FocusNextTabStop(bool backwards = false)
        {
            _visualTreeScratch.Clear();
            VisualTreeHelper.AppendVisualTree(_mainGrid, _visualTreeScratch, false);

            var stops = new List<Control>();
            foreach (var control in _visualTreeScratch)
            {
                if (control.IsEffectiveTabStop)
                    stops.Add(control);
            }

            _visualTreeScratch.Clear();
            if (stops.Count == 0)
                return;

            // Stable sort: explicit TabIndex first (ascending), ties and the -1 rest keep
            // visual-tree order.
            var ordered = stops
                .Select((control, sequence) => (control, sequence))
                .OrderBy(entry => entry.control.TabIndex < 0 ? int.MaxValue : entry.control.TabIndex)
                .ThenBy(entry => entry.sequence)
                .Select(entry => entry.control)
                .ToList();

            var index = FocusEngine?.FocusedControl is { } focused ? ordered.IndexOf(focused) : -1;
            var next = backwards
                ? index <= 0 ? ordered.Count - 1 : index - 1
                : index < 0 || index == ordered.Count - 1 ? 0 : index + 1;
            ordered[next].Focus();
            ScreenEngine?.PlayFeedback(Audio.UiSound.FocusMove, ordered[next]);
            BringIntoView(ordered[next]);
        }

        private void SwapPressedKeyBuffers(int pressedKeyCount)
        {
            var previous = _lastPressedKeysBuffer;
            _lastPressedKeysBuffer = _pressedKeysBuffer;
            _lastPressedKeyCount = pressedKeyCount;
            _pressedKeysBuffer = previous;
        }

        /// <summary>Hiding, collapsing or disabling an ancestor leaves focus on a control the user
        /// can no longer see; drop it before routing keys so Enter/typing cannot reach it.</summary>
        private Control? DropFocusIfNotInteractive()
        {
            var focused = FocusEngine?.FocusedControl;
            if (focused != null && !focused.IsEffectivelyInteractive)
            {
                if (FocusEngine != null) FocusEngine.FocusedControl = null;
                return null;
            }
            return focused;
        }

        internal void HandleKeyCommand(KeyboardCommand command)
        {
            var focusedControl = DropFocusIfNotInteractive();
            if (focusedControl == null || (focusedControl.Screen != null && focusedControl.Screen != this))
                return;
            focusedControl.OnKeyPressed(command, KeyboardModifiers.None);
        }

        internal void HandleTextInput(char character)
        {
            if (char.IsControl(character))
                return;

            var focusedControl = DropFocusIfNotInteractive();
            // Same ownership rule as HandleKeyboardInput: prevents double characters when both a
            // host screen and a surface screen receive the same TextInput event.
            if (focusedControl == null || (focusedControl.Screen != null && focusedControl.Screen != this))
                return;

            focusedControl.OnKeyPressed(character, KeyboardModifiers.None);
        }

        private static KeyboardModifiers GetKeyboardModifiers(KeyboardState keyboardState)
        {
            var modifiers = KeyboardModifiers.None;
            if (keyboardState.IsKeyDown(Keys.LeftShift) || keyboardState.IsKeyDown(Keys.RightShift))
                modifiers |= KeyboardModifiers.Shift;
            if (keyboardState.IsKeyDown(Keys.LeftControl) || keyboardState.IsKeyDown(Keys.RightControl))
                modifiers |= KeyboardModifiers.Control;
            if (keyboardState.IsKeyDown(Keys.LeftAlt) || keyboardState.IsKeyDown(Keys.RightAlt))
                modifiers |= KeyboardModifiers.Alt;
            return modifiers;
        }

        private static KeyboardCommand? TryGetKeyboardCommand(Keys key, KeyboardModifiers modifiers)
        {
            if ((modifiers & KeyboardModifiers.Control) != 0)
            {
                switch (key)
                {
                    case Keys.A:
                        return KeyboardCommand.SelectAll;
                    case Keys.C:
                        return KeyboardCommand.Copy;
                    case Keys.X:
                        return KeyboardCommand.Cut;
                    case Keys.V:
                        return KeyboardCommand.Paste;
                    case Keys.Z:
                        return (modifiers & KeyboardModifiers.Shift) != 0 ? KeyboardCommand.Redo : KeyboardCommand.Undo;
                    case Keys.Y:
                        return KeyboardCommand.Redo;
                }
            }

            switch (key)
            {
                case Keys.Back:
                    return KeyboardCommand.Backspace;
                case Keys.Enter:
                    return KeyboardCommand.Enter;
                case Keys.Left:
                    return KeyboardCommand.CursorLeft;
                case Keys.Right:
                    return KeyboardCommand.CursorRight;
                case Keys.Up:
                    return KeyboardCommand.CursorUp;
                case Keys.Down:
                    return KeyboardCommand.CursorDown;
                case Keys.Delete:
                    return KeyboardCommand.Delete;
                case Keys.Insert:
                    return KeyboardCommand.Insert;
                case Keys.Home:
                    return KeyboardCommand.Home;
                case Keys.End:
                    return KeyboardCommand.End;
                case Keys.Escape:
                    return KeyboardCommand.Escape;
                case Keys.PageUp:
                    return KeyboardCommand.PageUp;
                case Keys.PageDown:
                    return KeyboardCommand.PageDown;
                case Keys.Apps:
                    return KeyboardCommand.ContextMenu;
                case Keys.F10 when (modifiers & KeyboardModifiers.Shift) != 0:
                    return KeyboardCommand.ContextMenu;
                default:
                    return null;
            }
        }

        private void HandleMouseButton(ButtonState buttonState, ButtonState newState, MouseButton button, PointF position, Control control, Action<Control, MouseEventArgs> action)
        {
            if (buttonState != newState || MouseButtonStates[button] == newState)
                return;
            MouseButtonStates[button] = newState;
            var args = new MouseEventArgs(position, button);
            if (RouteCapturedMouseInput(args, action))
                return;

            VisualTreeHelper.IterateVisualTree(control, args,
                (c, a) => c.ClippingRect.Contains(a.Position),
                action,
                null
            );
        }

        private DragOperation? _activeDrag;

        /// <summary>The running drag &amp; drop operation, if any.</summary>
        public DragOperation? ActiveDrag => _activeDrag;

        internal DragOperation? BeginDrag(Control source, object? payload, DragDropEffects allowedEffects, Control? dragVisual)
        {
            if (_activeDrag != null)
                CancelDrag();

            var operation = new DragOperation(source, payload, allowedEffects, dragVisual)
            {
                IsTouchDrag = MouseButtonStates[MouseButton.Left] != ButtonState.Pressed,
                IsActive = true
            };
            _capturedMouseControl = null;
            if (dragVisual != null)
            {
                dragVisual.Parent = this;
                dragVisual.Opacity = Math.Min(dragVisual.Opacity, 0.75);
            }

            _activeDrag = operation;
            return operation;
        }

        /// <summary>Cancels the running drag operation (also triggered by Esc / right-click / navigation).</summary>
        public void CancelDrag()
        {
            var drag = _activeDrag;
            if (drag == null)
                return;

            if (drag.CurrentTarget is { } target)
                target.OnDragLeave(new DragEventArgs(drag) { Position = LastMousePosition });
            FinishDrag(drag, canceled: true, target: null, LastMousePosition, DragDropEffects.None);
        }

        internal void UpdateDrag(DragOperation drag, PointF position, Control content)
        {
            // The deepest AllowDrop control under the pointer (descendants are visited before their parents). The
            // predicates read the position from the args and the action writes a field: made once, no closures per frame.
            _dropTarget = null;
            var probe = ReuseDragArgs(drag, position, DragDropEffects.None);
            _dropTargetAction ??= (c, a) =>
            {
                _dropTarget = c;
                a.Handled = true;
            };
            VisualTreeHelper.IterateVisualTree(content, probe,
                static (c, a) => c.AllowDrop && c.ClippingRect.Contains(a.Position),
                _dropTargetAction,
                static (c, a) => c.ClippingRect.Contains(a.Position));
            var target = _dropTarget;
            _dropTarget = null;

            if (!ReferenceEquals(target, drag.CurrentTarget))
            {
                drag.CurrentTarget?.OnDragLeave(new DragEventArgs(drag) { Position = position });
                drag.CurrentTarget = target;
                drag.LastEffect = DragDropEffects.None;
                if (target != null)
                {
                    var enter = new DragEventArgs(drag) { Position = position };
                    target.OnDragEnter(enter);
                    drag.LastEffect = enter.Effect & drag.AllowedEffects;
                }
            }

            if (drag.CurrentTarget is { } current)
            {
                var over = ReuseDragArgs(drag, position, drag.LastEffect);
                current.OnDragOver(over);
                drag.LastEffect = over.Effect & drag.AllowedEffects;
            }
            else
            {
                drag.LastEffect = DragDropEffects.None;
            }

            drag.RaiseMoved(ReuseDragArgs(drag, position, drag.LastEffect));

            if (drag.DragVisual is { } ghost)
            {
                var size = ghost.MeasureLayout();
                ghost.UpdateLayout(new Rect(new PointF(position.X - drag.GrabOffset.X, position.Y - drag.GrabOffset.Y), size));
            }
        }

        internal void CompleteDrag(DragOperation drag, PointF position)
        {
            var target = drag.CurrentTarget;
            if (target != null && drag.LastEffect != DragDropEffects.None)
            {
                var args = new DragEventArgs(drag) { Position = position, Effect = drag.LastEffect };
                target.OnDrop(args);
                FinishDrag(drag, canceled: false, target, position, args.Effect & drag.AllowedEffects);
            }
            else
            {
                target?.OnDragLeave(new DragEventArgs(drag) { Position = position });
                FinishDrag(drag, canceled: true, target: null, position, DragDropEffects.None);
            }
        }

        private void FinishDrag(DragOperation drag, bool canceled, Control? target, PointF position, DragDropEffects effect)
        {
            if (drag.DragVisual is { } ghost && ReferenceEquals(ghost.Parent, this))
                ghost.Parent = null;
            drag.IsActive = false;
            drag.CurrentTarget = null;
            _activeDrag = null;
            drag.Source.ResetInputs();
            MarkHoverStale();
            if (canceled)
                drag.RaiseCanceled();
            else
                drag.RaiseCompleted(target, effect, position);
        }

        internal Control? CapturedMouseControl => _capturedMouseControl;

        public void CaptureMouse(Control control)
        {
            if (control.Screen != this)
                return;

            _capturedMouseControl = control;
        }

        public void ReleaseMouse(Control control)
        {
            if (_capturedMouseControl != control)
                return;
            _capturedMouseControl = null;
            MarkHoverStale();
        }

        internal bool RouteCapturedMouseMove(PointF position, List<MouseButton> buttons)
        {
            if (_capturedMouseControl == null)
                return false;

            var args = ReusePointerArgs(ref _capturedArgs, _capturedButtons, position, buttons);
            return RouteCapturedMouseInput(args, MouseMoveAction);
        }

        /// <summary>Not called by the frame loop (mouse-up routing happens in HandleMouseButton);
        /// kept as the counterpart to <see cref="RouteCapturedMouseMove"/> for simulating captured
        /// input in tests.</summary>
        internal bool RouteCapturedMouseUp(PointF position, MouseButton button)
        {
            var args = new MouseEventArgs(position, button);
            return RouteCapturedMouseInput(args, (control, eventArgs) => control.OnMouseUp(eventArgs));
        }

        private bool RouteCapturedMouseInput(MouseEventArgs args, Action<Control, MouseEventArgs> action)
        {
            var captured = _capturedMouseControl;
            if (captured == null)
                return false;

            if (captured.IsGone || !captured.IsVisible || !captured.IsEnabled)
            {
                _capturedMouseControl = null;
                return false;
            }

            action(captured, args);
            return true;
        }

        public void ClearFlyOut()
        {
            if (_flyOut == null)
                return;

            var flyOut = _flyOut;
            var contextMenu = _activeContextMenu;
            var animationStyle = _activeFlyOutAnimationStyle;
            ScreenEngine?.PlayFeedback(Audio.UiSound.Close, flyOut);
            _flyOut = null;
            ResyncMainTreeHover();
            RestoreFocusAfterFlyOut(flyOut);
            _activeContextMenu = null;
            _activeFlyOutAnimationStyle = FlyOutAnimationStyle.Popup;
            _dismissingFlyOut = flyOut;
            _dismissingContextMenu = contextMenu;
            contextMenu?.OnClosing();
            flyOut.NotifyDismissing();
            AnimateFlyOutOut(flyOut, animationStyle, () =>
            {
                if (_dismissingFlyOut == flyOut)
                    FinishDismissedFlyOut();
            });
        }

        internal Control? FlyOutContent => FlyOut?.Content;

        private enum FlyOutAnimationStyle
        {
            Popup,
            DropDown
        }

        private static void AnimateFlyOutIn(FlyOut flyOut, FlyOutAnimationStyle style)
        {
            var animatedControl = flyOut.Content ?? flyOut;
            if (style == FlyOutAnimationStyle.DropDown)
                AnimateDropDownIn(animatedControl, 0.96f, TimeSpan.FromMilliseconds(120));
            else
                AnimatePopupIn(animatedControl, 0.96, new Vector2(0, 6), TimeSpan.FromMilliseconds(120));
        }

        private static void AnimateFlyOutOut(FlyOut flyOut, FlyOutAnimationStyle style, Action completed)
        {
            var animatedControl = flyOut.Content ?? flyOut;
            if (style == FlyOutAnimationStyle.DropDown)
                AnimateDropDownOut(animatedControl, 0.96f, TimeSpan.FromMilliseconds(90), completed);
            else
                AnimatePopupOut(animatedControl, 0.96, new Vector2(0, 6), TimeSpan.FromMilliseconds(90), completed);
        }

        private static void AnimatePopupIn(Control control, double startScale, Vector2 startTranslation, TimeSpan duration)
        {
            control.Opacity = 0;
            control.Scale = new Vector2((float)startScale, (float)startScale);
            control.Translation = startTranslation;
            control.Animate()
                .FadeTo(1)
                .Scale(1)
                .TranslateTo(Vector2.Zero)
                .Duration(duration)
                .Ease(Easings.CubicOut)
                .Start();
        }

        private static void AnimateDropDownIn(Control control, float startScaleY, TimeSpan duration)
        {
            control.Opacity = 0;
            control.TransformOrigin = new Vector2(0.5f, 0);
            control.Scale = new Vector2(1, startScaleY);
            control.Translation = Vector2.Zero;
            control.Animate()
                .FadeTo(1)
                .Scale(Vector2.One)
                .Duration(duration)
                .Ease(Easings.CubicOut)
                .Start();
        }

        private static void AnimateDropDownOut(Control control, float targetScaleY, TimeSpan duration, Action completed)
        {
            control.TransformOrigin = new Vector2(0.5f, 0);
            control.Animate()
                .FadeTo(0)
                .Scale(new Vector2(1, targetScaleY))
                .Duration(duration)
                .Ease(Easings.CubicOut)
                .OnCompleted(completed)
                .Start();
        }

        private static void AnimatePopupOut(Control control, double targetScale, Vector2 targetTranslation, TimeSpan duration, Action completed)
        {
            control.Animate()
                .FadeTo(0)
                .Scale(targetScale)
                .TranslateTo(targetTranslation)
                .Duration(duration)
                .Ease(Easings.CubicOut)
                .OnCompleted(completed)
                .Start();
        }

        private static void RemoveFlyOutNow(FlyOut flyOut, ContextMenu? contextMenu)
        {
            contextMenu?.OnClosing();
            flyOut.NotifyDismissing();
            flyOut.Parent = null;
            flyOut.Dispose();
            flyOut.NotifyDismissed();
            contextMenu?.OnClosed();
        }

        internal static Rect ClampPopupRect(Rect preferredRect, Rect screenRect, float padding)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0)
                return preferredRect;

            var result = preferredRect;
            var availableWidth = Math.Max(0, screenRect.Width - padding * 2);
            var availableHeight = Math.Max(0, screenRect.Height - padding * 2);

            if (availableWidth > 0 && result.Width > availableWidth)
                result.Width = availableWidth;
            if (availableHeight > 0 && result.Height > availableHeight)
                result.Height = availableHeight;

            var minLeft = screenRect.Left + padding;
            var maxLeft = screenRect.Right - padding - result.Width;
            result.Left = maxLeft < minLeft ? minLeft : Math.Max(minLeft, Math.Min(result.Left, maxLeft));

            var minTop = screenRect.Top + padding;
            var maxTop = screenRect.Bottom - padding - result.Height;
            result.Top = maxTop < minTop ? minTop : Math.Max(minTop, Math.Min(result.Top, maxTop));

            return result;
        }

        public void ShowKeyboard()
        {
            var currentKeyboard = ScreenEngine?.CurrentKeyboard;
            if (currentKeyboard != null && !_mainGrid.Children.Contains(currentKeyboard.Control))
                _mainGrid.AddChild(currentKeyboard.Control, 1);
            _mainGrid.InvalidateLayout(true);
        }

        public void HideKeyboard()
        {
            var currentKeyboard = ScreenEngine?.CurrentKeyboard;
            if (currentKeyboard == null)
                return;
            _mainGrid.Children.Remove(currentKeyboard.Control);
            _mainGrid.InvalidateLayout(true);
        }
    }
}
