using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls.Events;
using MonoGame.PortableUI.Controls.Input;
using MonoGame.PortableUI.Effects;
using MonoGame.PortableUI.Exceptions;
using MonoGame.PortableUI.Media;
using ControlAnimation = MonoGame.PortableUI.Animation.Animation;
using TransitionProperty = MonoGame.PortableUI.Animation.TransitionProperty;

namespace MonoGame.PortableUI.Controls
{
    public abstract partial class Control : UIElement
    {
        private readonly Timer _longPressTimer;
        private readonly Timer _toolTipHoverTimer;
        private readonly Timer _toolTipLongPressTimer;
        private readonly List<ControlAnimation> _animations = new List<ControlAnimation>();

        private ContextMenu? _contextMenu;
        private float _height;
        private float _maxHeight;
        private float _maxWidth;
        private float _minHeight;
        private float _minWidth;
        // Set by the app (not the default): then the theme's MinimumControlSize no longer applies.
        private bool _minHeightSet;
        private bool _minWidthSet;
        // A fixed Width/Height set by the app (not seeded from the theme) also wins over MinimumControlSize.
        private bool _widthSet;
        private bool _heightSet;
        private FrameworkElement? _parent;
        private float _width;
        private bool _isEnabled;
        private TimeSpan? _lastClickAt;
        private TimeSpan? _lastRightClickAt;
        private PointF _lastToolTipAnchorPosition;
        private bool _suppressUpdate;
        private string? _toolTip;
        private long _resolvedThemeVersion = -1;
        private PortableTheme? _resolvedTheme;
        private PortableTheme? _appliedTheme;
        private static readonly ScreenEngineOptions DefaultOptions = new ScreenEngineOptions();
        public bool HandleTouchDownEnter { get; set; }

        protected Control()
        {
            var theme = PortableTheme.ResolveCurrent();

            SnapToPixel = theme.PixelSnapping;
            Opacity = 1;
            IsEnabled = true;
            IsVisible = true;
            Scale = new Vector2(1, 1);
            Translation = new Vector2();
            Margin = new Thickness(0);
            Width = Size.Auto;
            Height = Size.Auto;
            _minWidth = 0;
            _minHeight = 0;
            MaxWidth = Size.Infinity;
            MaxHeight = Size.Infinity;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
            Position = new PointF(0, 0);
            FocusBorderBrush = theme.FocusBorderBrush;
            FocusBorderWidth = theme.FocusBorderWidth;
            FocusVisualKind = theme.FocusVisualKind;
            DisabledOverlayBrush = theme.DisabledOverlayBrush;
            // BorderThickness/CornerRadius intentionally stay unset so theme styles can supply them.
            _appliedTheme = theme;

            _longPressTimer = new Timer(300);
            _longPressTimer.Elapsed += OnLongPressTimerElapsed;
            _toolTipHoverTimer = new Timer(0);
            _toolTipHoverTimer.Elapsed += OnToolTipHoverTimerElapsed;
            _toolTipLongPressTimer = new Timer(0);
            _toolTipLongPressTimer.Elapsed += OnToolTipLongPressTimerElapsed;
        }

        private static readonly MouseButton[] AllMouseButtons = { MouseButton.Left, MouseButton.Middle, MouseButton.Right };

        protected Dictionary<MouseButton, ButtonState> MouseButtonStates { get; } = new Dictionary<MouseButton, ButtonState>
        {
            {MouseButton.Left, ButtonState.Released},
            {MouseButton.Middle, ButtonState.Released},
            {MouseButton.Right, ButtonState.Released}
        };

        public bool IsFocused
        {
            get { return ScreenEngine.For(this)?.FocusedControl == this; }
        }

        /// <summary>Whether pointer-down moves keyboard focus to this control. Non-interactive
        /// controls (TextBlock, Image, Border, panels, progress indicators) default to false so
        /// clicking them doesn't blur an active TextBox and hide the soft keyboard. A direct
        /// <see cref="Focus"/> call is programmatic and ignores this flag.</summary>
        public bool IsFocusable { get; set; } = true;

        /// <summary>Whether Tab/Shift+Tab traversal stops at this control. Defaults to
        /// <see cref="IsFocusable"/>, so interactive controls participate automatically and
        /// labels/panels don't; set explicitly to opt a control in or out.</summary>
        public bool? IsTabStop { get; set; }

        /// <summary>Explicit traversal order. Controls with a non-negative TabIndex come first
        /// (ascending); the rest follow in visual-tree order.</summary>
        public int TabIndex { get; set; } = -1;

        internal bool IsEffectiveTabStop => (IsTabStop ?? IsFocusable) && IsEnabled && IsVisible && !IsGone;

        internal Screen? Screen
        {
            get { return Parent as Screen ?? (Parent as Control)?.Screen; }
        }

        /// <summary>Routes subsequent mouse move/up events to this control even when the
        /// pointer leaves its bounds, until <see cref="ReleaseMouse"/> is called.</summary>
        protected void CaptureMouse() => Screen?.CaptureMouse(this);

        protected void ReleaseMouse() => Screen?.ReleaseMouse(this);

        public object? Tag { get; set; }

        /// <summary>Where the tooltip appears: at the pointer (default) or centred on one side of the control.</summary>
        public ToolTipPlacement ToolTipPlacement { get; set; }

        public string? ToolTip
        {
            get { return _toolTip; }
            set
            {
                var normalized = string.IsNullOrEmpty(value) ? null : value;
                if (_toolTip == normalized)
                    return;

                _toolTip = normalized;
                if (_toolTip == null)
                    ClearToolTipState();
            }
        }

        public ContextMenu? ContextMenu
        {
            get { return _contextMenu; }
            set
            {
                LongTouch -= ShowContextMenuTouch;
                MouseDown -= ShowContextMenuDown;
                RightClick -= ShowContextMenuClick;
                Click -= ShowContextMenuLeftClick;
                _contextMenu = value;
                if (_contextMenu == null)
                    return;
                LongTouch += ShowContextMenuTouch;
                MouseDown += ShowContextMenuDown;
                RightClick += ShowContextMenuClick;
                Click += ShowContextMenuLeftClick;
            }
        }

        // Read at draw time: a change is a visual invalidation (redraw, cached layers).
        protected HoverStates HoverState
        {
            get => _hoverState;
            set
            {
                if (_hoverState == value)
                    return;
                _hoverState = value;
                InvalidateLayout(false);
            }
        }

        protected TouchStates TouchState
        {
            get => _touchState;
            set
            {
                if (_touchState == value)
                    return;
                _touchState = value;
                InvalidateLayout(false);
            }
        }

        private HoverStates _hoverState;
        private TouchStates _touchState;
        internal bool IsMouseHovering => HoverState == HoverStates.Hovering;

        /// <summary>Whether to draw the hover look: hovering, unless the screen merges hover into focus
        /// (<see cref="PortableUI.Screen.FocusFollowsPointer"/>).</summary>
        protected bool ShowsHoverLook => HoverState == HoverStates.Hovering && Screen is not { FocusFollowsPointer: true };

        /// <summary>Whether the pointer focuses the control by moving over it where
        /// <see cref="PortableUI.Screen.FocusFollowsPointer"/> is on.</summary>
        internal virtual bool TakesFocusFromHover => true;

        // FocusFollowsPointer: the pointer selects the focusable control under it. Events bubble from the
        // innermost control, so a focusable container never takes focus from a focusable child.
        private void FocusFromPointer()
        {
            if (!TakesFocusFromHover || !IsFocusable || !IsEffectiveTabStop || !IsEffectivelyInteractive)
                return;
            if (ScreenEngine.For(this) is not { } engine)
                return;
            for (var focused = engine.FocusedControl; focused != null; focused = focused.Parent as Control)
            {
                if (ReferenceEquals(focused, this))
                    return;
            }
            Focus();
        }

        public override FrameworkElement? Parent
        {
            get { return _parent; }
            internal set
            {
                if (_parent == value)
                    return;
                if (_parent != null && value != null)
                    throw new MultipleParentException();
                // Detaching a subtree that holds focus must drop it, or keys keep reaching a
                // control that is no longer on screen.
                if (value == null && ScreenEngine.For(this) is { FocusedControl: { } focused } engine && IsSelfOrAncestorOf(focused))
                    engine.FocusedControl = null;
                if (value == null)
                    Screen?.RememberDetachedHover(this);
                _parent = value;
                if (value != null)
                {
                    // The resolved theme is cached per global ThemeVersion only; moving a subtree
                    // into or between ThemeIslands must re-resolve it and re-seed its snapshots.
                    InvalidateResolvedTheme(this);
                    // A subtree that already fits needs no refresh: a scrolled list takes rows out and back in with every
                    // layout pass, and the pass that the refresh asks for did it again, forever.
                    if ((value as Screen ?? (value as Control)?.Screen) is { } screen && NeedsThemeRefresh(this))
                        screen.RequestThemeRefresh();
                }
            }
        }

        private static void InvalidateResolvedTheme(Control control)
        {
            control._resolvedThemeVersion = -1;
            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
                InvalidateResolvedTheme(control.GetVisualChild(i));
        }

        /// <summary>Whether the screen's refresh would change something: another theme, or text measured for another scale.</summary>
        private static bool NeedsThemeRefresh(Control control)
        {
            if (!ReferenceEquals(control._appliedTheme, control.ResolveTheme()) || control is TextBlock { IsMeasuredForThisScreen: false })
                return true;
            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                if (NeedsThemeRefresh(control.GetVisualChild(i)))
                    return true;
            }
            return false;
        }

        private bool IsSelfOrAncestorOf(Control control)
        {
            for (FrameworkElement? current = control; current != null; current = current.Parent)
            {
                if (ReferenceEquals(current, this))
                    return true;
            }
            return false;
        }

        /// <summary>False when this control or any ancestor is gone, hidden or disabled.</summary>
        internal bool IsEffectivelyInteractive
        {
            get
            {
                for (var current = this; current != null; current = current.Parent as Control)
                {
                    if (current.IsGone || !current.IsVisible || !current.IsEnabled)
                        return false;
                }
                return true;
            }
        }

        /// <summary>Fixed width, or NaN for Auto. With a <see cref="Transitions"/> entry for
        /// <see cref="TransitionProperty.Size"/>, setting it animates; the getter returns the width shown.</summary>
        public float Width
        {
            get { return _width; }
            set
            {
                _widthSet = value.IsFixed();
                if (_widthTransition is { IsRunning: true } transition ? transition.Target.X == value : Math.Abs(_width - value) < float.Epsilon)
                    return;
                if (TryTransitionLength(TransitionProperty.Size, ref _widthTransition, _width, value, vertical: false))
                    return;
                _width = value;
                InvalidateLayout(true);
            }
        }

        /// <summary>Fixed height, or NaN for Auto. With a <see cref="Transitions"/> entry for
        /// <see cref="TransitionProperty.Size"/>, setting it animates; the getter returns the height shown.</summary>
        public float Height
        {
            get { return _height; }
            set
            {
                _heightSet = value.IsFixed();
                if (_heightTransition is { IsRunning: true } transition ? transition.Target.Y == value : Math.Abs(_height - value) < float.Epsilon)
                    return;
                if (TryTransitionLength(TransitionProperty.Size, ref _heightTransition, _height, value, vertical: true))
                    return;
                _height = value;
                InvalidateLayout(true);
            }
        }

        /// <summary>Sets <see cref="Height"/> from the theme: unlike an app's height it leaves <see cref="PortableTheme.MinimumControlSize"/> in force.</summary>
        private protected void SeedThemeHeight(float value)
        {
            Height = value;
            _heightSet = false;
        }

        public float MinWidth
        {
            get { return _minWidth; }
            set
            {
                // Unchanged values must not invalidate: item controls re-apply them during layout,
                // and an invalidation there would schedule a new layout pass every frame.
                _minWidthSet = true;
                if (_minWidth.Equals(value))
                    return;
                _minWidth = value;
                if (MaxWidth.IsFixed() && MaxWidth < _minWidth)
                    _maxWidth = _minWidth;
                InvalidateLayout(true);
            }
        }

        public float MaxWidth
        {
            get { return _maxWidth; }
            set
            {
                // Unchanged values must not invalidate: item controls re-apply them during layout,
                // and an invalidation there would schedule a new layout pass every frame.
                if (_maxWidth.Equals(value))
                    return;
                _maxWidth = value;
                if (_maxWidth.IsFixed() && _maxWidth < MinWidth)
                    _minWidth = _maxWidth;
                InvalidateLayout(true);
            }
        }

        public float MinHeight
        {
            get { return _minHeight; }
            set
            {
                // Unchanged values must not invalidate: item controls re-apply them during layout,
                // and an invalidation there would schedule a new layout pass every frame.
                _minHeightSet = true;
                if (_minHeight.Equals(value))
                    return;
                _minHeight = value;
                if (MaxHeight.IsFixed() && MaxHeight < _minHeight)
                    _maxHeight = _minHeight;
                InvalidateLayout(true);
            }
        }

        public float MaxHeight
        {
            get { return _maxHeight; }
            set
            {
                // Unchanged values must not invalidate: item controls re-apply them during layout,
                // and an invalidation there would schedule a new layout pass every frame.
                if (_maxHeight.Equals(value))
                    return;
                _maxHeight = value;
                if (_maxHeight.IsFixed() && _maxHeight < MinHeight)
                    _minHeight = _maxHeight;
                InvalidateLayout(true);
            }
        }

        public Rect BoundingRect { get; protected set; }
        public Rect ClientRect { get; protected set; }
        public Rect ClippingRect { get; protected set; }

        /// <summary>
        ///     When true, descendants are scissor-clipped to this control's bounds (e.g. ScrollViewer).
        ///     Default is false so effects like drop shadows can render outside ancestor bounds.
        /// </summary>
        protected internal virtual bool ClipsDescendants => false;

        /// <summary>
        ///     Non-rectangular clip for this control and everything it contains: a rounded rectangle,
        ///     a path, inside or outside (<see cref="ClipShape.Mode"/>). Nested clips intersect.
        ///     Costs an offscreen layer while set, so use it for panels/images, not every label.
        /// </summary>
        public ClipShape? Clip { get; set; }

        /// <summary>Clips the content to the inner edge of this control's rounded border
        /// (<see cref="CornerRadius"/> minus <see cref="BorderThickness"/>).</summary>
        public bool ClipToCornerRadius { get; set; }

        private RoundedRectClip? _cornerClip;

        internal ClipShape? EffectiveClip
        {
            get
            {
                if (Clip != null)
                    return Clip;
                if (!ClipToCornerRadius)
                    return null;
                var radius = CornerRadius;
                if (radius.IsEmpty)
                    return null;
                var border = BorderThickness;
                _cornerClip ??= new RoundedRectClip();
                _cornerClip.Inset = border;
                _cornerClip.Radius = new CornerRadius(
                    Math.Max(0, radius.TopLeft - Math.Max(border.Left, border.Top)),
                    Math.Max(0, radius.TopRight - Math.Max(border.Right, border.Top)),
                    Math.Max(0, radius.BottomRight - Math.Max(border.Right, border.Bottom)),
                    Math.Max(0, radius.BottomLeft - Math.Max(border.Left, border.Bottom)));
                return _cornerClip;
            }
        }

        /// <summary>
        ///     Whether this control uses the given arrow/D-pad direction itself while focused (caret,
        ///     list selection, slider value). Directions it does not use move focus spatially to the
        ///     nearest focusable control instead.
        /// </summary>
        protected internal virtual bool HandlesDirection(FocusDirection direction) => false;

        private Thickness _margin;

        /// <summary>Space around the control, outside its box; inert for hit testing. Changing it re-lays out. With a
        /// <see cref="Transitions"/> entry for <see cref="TransitionProperty.Margin"/>, setting it animates; the getter
        /// returns the margin shown.</summary>
        public Thickness Margin
        {
            get => _margin;
            set
            {
                if (IsMarginTransitioning ? _marginTarget.Equals(value) : _margin.Equals(value))
                    return;
                if (TryTransitionMargin(value))
                    return;
                _margin = value;
                InvalidateLayout(true);
            }
        }

        /// <summary>Render scale about <see cref="TransformOrigin"/>. With a <see cref="Transitions"/> entry,
        /// setting it animates; the getter returns the new value at once.</summary>
        public Vector2 Scale
        {
            get => _scaleTransition is { IsRunning: true } transition ? transition.Target : _scale;
            set
            {
                if (Scale == value)
                    return;
                if (TryTransition(TransitionProperty.Scale, ref _scaleTransition, _scale, value, ScaleRestDelta))
                    return;
                _scale = value;
                InvalidateLayout(false);
            }
        }

        /// <summary>Render offset (layout and hit testing ignore it). With a <see cref="Transitions"/> entry,
        /// setting it animates; the getter returns the new value at once.</summary>
        public Vector2 Translation
        {
            get => _translationTransition is { IsRunning: true } transition ? transition.Target : _translation;
            set
            {
                if (Translation == value)
                    return;
                if (TryTransition(TransitionProperty.Translation, ref _translationTransition, _translation, value, TranslationRestDelta))
                    return;
                _translation = value;
                InvalidateLayout(false);
            }
        }

        /// <summary>
        ///     Render rotation in radians about <see cref="TransformOrigin"/>, clockwise on screen. Render-only
        ///     like <see cref="Scale"/>: layout and hit testing ignore it. A rotated control is drawn as a
        ///     texture of its unrotated look (its subtree included); set <see cref="CacheMode"/> to
        ///     <see cref="Controls.CacheMode.Bitmap"/> when it stays rotated while its content is static.
        ///     Subtrees with glass (backdrop) brushes are drawn unrotated. With a <see cref="Transitions"/>
        ///     entry, setting it animates; the getter returns the new value at once.
        /// </summary>
        public float Rotation
        {
            get => _rotationTransition is { IsRunning: true } transition ? transition.Target.X : _rotation;
            set
            {
                if (Rotation == value)
                    return;
                if (TryTransition(TransitionProperty.Rotation, ref _rotationTransition, new Vector2(_rotation, 0), new Vector2(value, 0), ScaleRestDelta))
                    return;
                _rotation = value;
                InvalidateLayout(false);
            }
        }

        /// <summary>
        ///     Render skew in radians about <see cref="TransformOrigin"/>: X leans the vertical edges (points
        ///     further down shift right), Y the horizontal edges (points further right shift down). Clamped to
        ///     ±80°. Render-only and drawn like <see cref="Rotation"/>; with a <see cref="Transitions"/> entry,
        ///     setting it animates.
        /// </summary>
        public Vector2 Skew
        {
            get => _skewTransition is { IsRunning: true } transition ? transition.Target : _skew;
            set
            {
                value = ClampSkew(value);
                if (Skew == value)
                    return;
                if (TryTransition(TransitionProperty.Skew, ref _skewTransition, _skew, value, ScaleRestDelta))
                    return;
                _skew = value;
                InvalidateLayout(false);
            }
        }

        private const float MaxSkew = 80 * MathF.PI / 180;

        internal static Vector2 ClampSkew(Vector2 skew)
            => new Vector2(MathHelper.Clamp(skew.X, -MaxSkew, MaxSkew), MathHelper.Clamp(skew.Y, -MaxSkew, MaxSkew));

        /// <summary>
        ///     Pivot of <see cref="Scale"/>, <see cref="Rotation"/> and <see cref="Skew"/>, relative to the control's
        ///     box: (0, 0) is the top-left corner, (0.5, 0.5) the centre (default), (0.5, 1) the bottom edge.
        ///     Render-only, like Scale.
        /// </summary>
        public Vector2 TransformOrigin
        {
            get => _transformOrigin;
            set
            {
                if (_transformOrigin == value)
                    return;
                _transformOrigin = value;
                InvalidateLayout(false);
            }
        }

        /// <summary>Opacity of the control and its subtree. With a <see cref="Transitions"/> entry, setting it
        /// fades; the getter returns the new value at once.</summary>
        public double Opacity
        {
            get => _opacityTransition is { IsRunning: true } ? _opacityTarget : _opacity;
            set
            {
                if (Opacity == value)
                    return;
                _opacityTarget = value;
                if (TryTransition(TransitionProperty.Opacity, ref _opacityTransition, new Vector2((float)_opacity, 0), new Vector2((float)value, 0), ScaleRestDelta))
                    return;
                _opacity = value;
                InvalidateLayout(false);
            }
        }

        private Vector2 _scale;
        private Vector2 _translation;
        private Vector2 _transformOrigin = new Vector2(0.5f, 0.5f);
        private double _opacity;
        private float _rotation;
        private Vector2 _skew;

        /// <summary>
        ///     The shown rotation or skew turns the box off the axes, so it is drawn as a transformed texture
        ///     (<c>Screen.TryDrawDeformed</c>). False while that path is not available and the control is drawn
        ///     with only its axis-aligned part.
        /// </summary>
        internal bool HasOffAxisTransform => !OffAxisSuppressed && (_rotation != 0 || _skew != Vector2.Zero);

        /// <summary>Rotation and skew are left out of the render transform (fallback drawing, see <see cref="HasOffAxisTransform"/>).</summary>
        internal bool OffAxisSuppressed;

        /// <summary>
        ///     This control's own render transform in layout space: <see cref="Scale"/> about
        ///     <see cref="TransformOrigin"/> within <see cref="ClippingRect"/> (with squash &amp; stretch), then
        ///     <see cref="Skew"/>, <see cref="Rotation"/> and <see cref="Translation"/> (plus the enter/exit pose and a
        ///     running layout transition).
        /// </summary>
        internal Matrix GetRenderTransform()
        {
            if (RenderTransformSuppressed)
                return Matrix.Identity;
            var scale = DrawnScale;
            var translation = _translation + PresenceOffset + _layoutOffset;
            var offAxis = HasOffAxisTransform;
            if (scale == Vector2.One && translation == Vector2.Zero && !IsMotionDeformed && !offAxis)
                return Matrix.Identity;

            var rect = ClippingRect;
            var origin = new Vector2(rect.Left + rect.Width * _transformOrigin.X, rect.Top + rect.Height * _transformOrigin.Y);
            var transform = Matrix.CreateTranslation(-origin.X, -origin.Y, 0)
                * Matrix.CreateScale(scale.X, scale.Y, 1)
                * GetStretchMatrix();
            if (offAxis)
            {
                if (_skew != Vector2.Zero)
                {
                    var skew = Matrix.Identity;
                    skew.M21 = MathF.Tan(_skew.X);
                    skew.M12 = MathF.Tan(_skew.Y);
                    transform *= skew;
                }
                if (_rotation != 0)
                    transform *= Matrix.CreateRotationZ(_rotation);
            }
            return transform * Matrix.CreateTranslation(origin.X + translation.X, origin.Y + translation.Y, 0);
        }

        /// <summary>
        ///     <see cref="Controls.CacheMode.Bitmap"/> renders this control and its subtree into a texture and
        ///     draws that texture while nothing inside changes - moving it (scrolling, translation) costs
        ///     one quad. Changes re-render it: property setters, visual states, animations and anything
        ///     that asks for animation frames while drawing. Subtrees with glass (backdrop) brushes or
        ///     post effects are drawn normally. Good for static blocks of text and chrome inside scrolling
        ///     content; pointless for content that changes every frame.
        /// </summary>
        public CacheMode CacheMode
        {
            get => _cacheMode;
            set
            {
                if (_cacheMode == value)
                    return;
                _cacheMode = value;
                InvalidateLayout(false);
            }
        }

        private CacheMode _cacheMode;

        /// <summary>The texture of <see cref="CacheMode"/>, owned by the engine that draws it.</summary>
        internal Media.LayerCache? LayerCache;

        protected float RenderOpacity { get; private set; } = 1;

        // Visual-only stretch a parent ScrollViewer applies while over-scrolled (OverscrollEffect.Stretch):
        // scale about an absolute origin, on top of this control's own Scale/Translation.
        internal Vector2 OverscrollScale = Vector2.One;
        internal Vector2 OverscrollOrigin;

        protected Vector2 RenderScale { get; private set; } = Vector2.One;

        public bool ShowFocusVisual { get; set; }

        public Brush? FocusBorderBrush { get; set; }

        public float FocusBorderWidth { get; set; }

        public FocusVisualKind FocusVisualKind { get; set; }

        public Brush? DisabledOverlayBrush { get; set; }

        private Brush? _backgroundBrushOverride;
        private bool _backgroundBrushSet;
        private Brush? _borderBrushOverride;
        private bool _borderBrushSet;
        private Thickness? _borderThicknessOverride;
        private CornerRadius? _cornerRadiusOverride;
        private ShadowStyle? _shadowOverride;
        private bool _shadowSet;

        // Visual properties resolve theme StateStyle values live unless explicitly set —
        // explicit assignments (user code or control constructors) always win (T2).
        public override Brush? BackgroundBrush
        {
            get => _backgroundBrushSet ? _backgroundBrushOverride : ResolveStateStyle()?.Background ?? GetThemeBackgroundBrush(ResolveTheme());
            set
            {
                _backgroundBrushOverride = value;
                _backgroundBrushSet = true;
                InvalidateLayout(false);
            }
        }

        public Brush? BorderBrush
        {
            get => _borderBrushSet ? _borderBrushOverride : ResolveStateStyle()?.BorderBrush;
            set
            {
                _borderBrushOverride = value;
                _borderBrushSet = true;
                InvalidateLayout(false);
            }
        }

        public Thickness BorderThickness
        {
            get => _borderThicknessOverride ?? ResolveStateStyle()?.BorderThickness ?? default;
            set
            {
                _borderThicknessOverride = value;
                InvalidateLayout(true);
            }
        }

        /// <summary>
        /// When both this and <see cref="BorderBevelDark"/> are set, the (rounded) border is drawn as a
        /// diagonal bevel — this colour at the top-left blending to <see cref="BorderBevelDark"/> at the
        /// bottom-right — instead of a flat <see cref="BorderBrush"/>. Gives glass panels a lit edge.
        /// </summary>
        public Color? BorderBevelLight
        {
            get => _borderBevelLight;
            set
            {
                _borderBevelLight = value;
                InvalidateLayout(false);
            }
        }

        public Color? BorderBevelDark
        {
            get => _borderBevelDark;
            set
            {
                _borderBevelDark = value;
                InvalidateLayout(false);
            }
        }

        private Color? _borderBevelLight;
        private Color? _borderBevelDark;

        public CornerRadius CornerRadius
        {
            get
            {
                var radius = _cornerRadiusOverride ?? ResolveStateStyle()?.CornerRadius ?? default;
                // CornerRadius.Full: half the shorter side of the box the control was laid out in.
                return radius.HasFullCorner ? radius.ClampTo(ClippingRect.Width, ClippingRect.Height) : radius;
            }
            set
            {
                _cornerRadiusOverride = value;
                InvalidateLayout(false);
            }
        }

        private Thickness _inkOverflow;

        /// <summary>
        ///     How far this control draws past its box (<see cref="ClippingRect"/>), in design pixels: drawing is
        ///     clipped to the box widened by this, the drop <see cref="Shadow"/> and the focus ring. Set it for
        ///     custom drawing (outlines, glows, gauges) that reaches outside the layout box; layout and hit
        ///     testing are unaffected. Subclasses add their own ink through <see cref="GetInkOverflow"/>.
        /// </summary>
        public Thickness InkOverflow
        {
            get => _inkOverflow;
            set
            {
                if (_inkOverflow.Equals(value))
                    return;
                _inkOverflow = value;
                InvalidateLayout(false);
            }
        }

        /// <summary>The ink overflow in effect: <see cref="InkOverflow"/> plus what the control itself draws
        /// outside its box (text strokes, glows, font ink). Read at draw time.</summary>
        protected internal virtual Thickness GetInkOverflow() => _inkOverflow;

        public ShadowStyle? Shadow
        {
            get
            {
                if (_shadowSet)
                    return _shadowOverride;
                var shadows = ResolveStateStyle()?.Shadows;
                return shadows is { Length: > 0 } ? shadows[0] : GetThemeShadow(ResolveTheme());
            }
            set
            {
                _shadowOverride = value;
                _shadowSet = true;
                InvalidateLayout(false);
            }
        }

        private string? _styleKey;

        /// <summary>Per-control style override; when null the control uses its theme style slot.</summary>
        public ControlStyle? Style { get; set; }

        /// <summary>
        ///     Name of an app-defined slot in the theme's <see cref="PortableTheme.Styles"/>: the control takes
        ///     that style (live, so theme switches restyle it) instead of its built-in slot. An explicit
        ///     <see cref="Style"/> still wins; a theme without the key falls back to the built-in slot.
        /// </summary>
        public string? StyleKey
        {
            get => _styleKey;
            set
            {
                if (_styleKey == value)
                    return;
                _styleKey = value;
                ChangeVisualState();
                InvalidateLayout(true);
            }
        }

        /// <summary>The theme style slot this control consumes (e.g. Button → theme.Button); null = unstyled.</summary>
        protected virtual ControlStyle? GetThemeStyle(PortableTheme theme) => null;

        /// <summary>Flat-theme fallback used when neither an override nor a style background exists.</summary>
        protected virtual Brush? GetThemeBackgroundBrush(PortableTheme theme) => null;

        /// <summary>
        ///     Insets background, border and shadow from the control's bounds; null uses the theme style's
        ///     <see cref="ControlStyle.ChromeInset"/>. Layout and hit testing keep the full bounds.
        /// </summary>
        public Thickness? ChromeInset { get; set; }

        /// <summary>The draw rectangle minus the effective <see cref="ChromeInset"/> (render space).</summary>
        protected virtual Rect ChromeRect(Rect rect)
            => (ChromeInset ?? GetThemeStyle(ResolveTheme())?.ChromeInset) is { } inset && !inset.Equals(default(Thickness))
                ? rect - ToRender(inset)
                : rect;

        /// <summary>Whether <see cref="PortableTheme.MinimumControlSize"/> applies (interactive controls).</summary>
        protected virtual bool UsesThemeMinimumSize => false;

        /// <summary>Flat-theme fallback shadow (e.g. theme.ButtonShadow).</summary>
        protected virtual ShadowStyle? GetThemeShadow(PortableTheme theme) => null;

        /// <summary>The state used to pick the StateStyle; interactive controls override this.</summary>
        /// <summary>Test/inspection hook: the state the control would draw now.</summary>
        internal ControlVisualState CurrentVisualStateForTests => GetVisualState();

        protected virtual ControlVisualState GetVisualState()
        {
            if (!IsEnabled)
                return ControlVisualState.Disabled;
            if (IsFocused)
                return ControlVisualState.Focused;
            return ControlVisualState.Normal;
        }

        internal ControlStyle? ResolveStyle()
        {
            if (Style != null)
                return Style;
            var theme = ResolveTheme();
            if (_styleKey != null && theme.Styles.TryGetValue(_styleKey, out var keyed))
                return keyed;
            return GetThemeStyle(theme);
        }

        protected StateStyle? ResolveStateStyle()
        {
            return ResolveStyle()?.GetResolved(GetVisualState());
        }

        internal Control? ThemeOwner { get; set; }

        public void SuppressUpdate(bool suppress)
        {
            _suppressUpdate = suppress;
        }

        protected internal PortableTheme ResolveTheme()
        {
            if (ThemeOwner != null && !ReferenceEquals(ThemeOwner, this))
                return ThemeOwner.ResolveTheme();

            var version = ThemeVersion.Current;
            if (_resolvedTheme != null && _resolvedThemeVersion == version)
                return _resolvedTheme;

            var parent = (FrameworkElement?)this;
            while (parent != null)
            {
                if (parent is ThemeIsland { Theme: { } islandTheme })
                    return CacheResolvedTheme(islandTheme, version);

                parent = parent.Parent;
            }

            var screen = Screen;
            var theme = screen?.ThemeOverride
                ?? screen?.ScreenEngine?.Options.Theme
                ?? ScreenEngine.Instance?.Options.Theme
                ?? PortableTheme.ResolveCurrent();
            return CacheResolvedTheme(theme, version);
        }

        private PortableTheme CacheResolvedTheme(PortableTheme theme, long version)
        {
            _resolvedTheme = theme;
            _resolvedThemeVersion = version;
            return theme;
        }

        /// <summary>
        ///     T3 live switching: re-seeds theme-derived snapshots when the resolved theme changed
        ///     (Options.Theme setter, ThemeIsland reassignment, or the control moving into an island).
        ///     Values the user overrode — no longer equal to the previous theme's value — are kept.
        /// </summary>
        internal void RefreshThemeResources()
        {
            var current = ResolveTheme();
            if (ReferenceEquals(_appliedTheme, current))
                return;

            var previous = _appliedTheme;
            _appliedTheme = current;
            if (previous != null)
                OnThemeChanged(previous, current);
        }

        /// <summary>
        ///     Re-apply constructor theme snapshots: for each themed property, assign the new
        ///     theme's value only when the current value still equals the old theme's value
        ///     (reference equality for brushes — theme brushes are shared instances).
        /// </summary>
        protected virtual void OnThemeChanged(PortableTheme oldTheme, PortableTheme newTheme)
        {
            if (ReferenceEquals(FocusBorderBrush, oldTheme.FocusBorderBrush))
                FocusBorderBrush = newTheme.FocusBorderBrush;
            if (FocusBorderWidth.Equals(oldTheme.FocusBorderWidth))
                FocusBorderWidth = newTheme.FocusBorderWidth;
            if (FocusVisualKind == oldTheme.FocusVisualKind)
                FocusVisualKind = newTheme.FocusVisualKind;
            if (ReferenceEquals(DisabledOverlayBrush, oldTheme.DisabledOverlayBrush))
                DisabledOverlayBrush = newTheme.DisabledOverlayBrush;
            if (SnapToPixel == oldTheme.PixelSnapping)
                SnapToPixel = newTheme.PixelSnapping;
        }

        /// <summary>Helper for OnThemeChanged implementations: re-seed a brush-typed property.</summary>
        protected static void SwapThemeBrush<T>(ref T? field, T? oldValue, T? newValue) where T : Brush
        {
            if (ReferenceEquals(field, oldValue))
                field = newValue;
        }

        /// <summary>Reverts an explicit BackgroundBrush assignment back to theme/style resolution.</summary>
        internal void ClearBackgroundBrushOverride()
        {
            _backgroundBrushSet = false;
            _backgroundBrushOverride = null;
        }

        public bool IsEnabled
        {
            get { return _isEnabled; }
            set
            {
                if (_isEnabled == value)
                    return;

                _isEnabled = value;
                if (!_isEnabled)
                {
                    if (ScreenEngine.For(this) is { } engine && engine.FocusedControl == this)
                        engine.FocusedControl = null;
                    ResetInputs();
                }
                else
                {
                    ChangeVisualState();
                }
                Screen?.MarkHoverStale();
                InvalidateLayout(false);
            }
        }

        /// <summary>
        ///     When false, this control and its whole subtree are ignored by input routing
        ///     (hover, clicks, scroll, touch, focus-by-click, tooltips) while still rendering
        ///     and animating normally. Like WPF's IsHitTestVisible.
        /// </summary>
        public bool IsHitTestVisible
        {
            get => _isHitTestVisible;
            set
            {
                if (_isHitTestVisible == value)
                    return;
                _isHitTestVisible = value;
                Screen?.MarkHoverStale();
            }
        }

        private bool _isHitTestVisible = true;

        /// <summary>When true this control can be a drop target: it receives DragEnter/DragOver/DragLeave/Drop.</summary>
        public bool AllowDrop { get; set; }

        public event DragEventHandler? DragEnter;
        public event DragEventHandler? DragOver;
        public event DragEventHandler? DragLeave;
        public event DragEventHandler? Drop;

        /// <summary>Starts a drag &amp; drop operation with this control as the source (see <see cref="DragDrop.DoDragDrop"/>).</summary>
        public DragOperation? BeginDrag(object? payload, DragDropEffects allowedEffects, Control? dragVisual = null)
        {
            return Screen?.BeginDrag(this, payload, allowedEffects, dragVisual);
        }

        protected internal virtual void OnDragEnter(DragEventArgs args)
        {
            DragEnter?.Invoke(this, args);
        }

        protected internal virtual void OnDragOver(DragEventArgs args)
        {
            DragOver?.Invoke(this, args);
        }

        protected internal virtual void OnDragLeave(DragEventArgs args)
        {
            DragLeave?.Invoke(this, args);
        }

        protected internal virtual void OnDrop(DragEventArgs args)
        {
            Drop?.Invoke(this, args);
        }

        public HorizontalAlignment HorizontalAlignment { get; set; }

        public VerticalAlignment VerticalAlignment { get; set; }

        public bool SnapToPixel { get; set; }
        
        internal PointF Position { get; set; }

        private void ShowContextMenuTouch(object? sender, EventArgs e) { ShowContextMenu(true); }
        private void ShowContextMenuClick(object? sender, EventArgs args) { if (ContextMenu?.ContextMenuType == ContextMenuTypes.OpenAndClick) ShowContextMenu(false); }
        private void ShowContextMenuDown(object? sender, MouseEventArgs args) { if (args.Buttons.Contains(MouseButton.Right) && ContextMenu?.ContextMenuType == ContextMenuTypes.OpenAndHold) ShowContextMenu(false); }
        private void ShowContextMenuLeftClick(object? sender, EventArgs args) { if (ContextMenu?.ContextMenuType == ContextMenuTypes.OpenOnLeftClick) ShowContextMenu(false); }

        /// <summary>Opens the assigned <see cref="ContextMenu"/> programmatically (e.g. from a menu button).</summary>
        public void OpenContextMenu(bool optimizeForTouch = false)
        {
            ShowContextMenu(optimizeForTouch);
        }

        private void ShowContextMenu(bool optimizeForTouch)
        {
            var boundingRect = BoundingRect - Margin;
            var pointF = boundingRect;
            if (Screen != null && ContextMenu != null)
                Screen.CreateContextMenu(pointF.Offset, ContextMenu, optimizeForTouch, this);
        }

        public override void InvalidateLayout(bool boundsChanged)
        {
            // A size-affecting change drops the cached measure of this control and, as the call
            // bubbles, of every ancestor whose measure depends on it.
            if (boundsChanged)
                _desiredSizePass = -1;
            if (LayerCache != null)
                LayerCache.Dirty = true;
            if (_suppressUpdate)
                return;
            Parent?.InvalidateLayout(boundsChanged);
        }

        public override IEnumerable<Control> GetDescendants()
        {
            return Enumerable.Empty<Control>();
        }

        // Indexed, allocation-free view of the visual children for the per-frame walks (draw,
        // timers, input, scans). Built-in containers override both members; a third-party control
        // that only overrides GetDescendants still works through the materializing fallback.
        private List<Control>? _fallbackChildren;

        /// <summary>Grid row/column attached data, stored on the control so the grid's per-child
        /// lookups during layout are a field read instead of a weak-table lookup.</summary>
        internal object? GridPositionSlot;
        /// <summary>Canvas position attached data (see <see cref="Canvas"/>).</summary>
        internal object? CanvasPositionSlot;
        private sbyte _hasCustomDescendants;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> OverridesGetDescendants = new();

        private Accessibility.AccessibilityProperties? _accessibility;

        /// <summary>Screen-reader overrides (label, role, hidden, live region) for this control.</summary>
        public Accessibility.AccessibilityProperties Accessibility => _accessibility ??= new Accessibility.AccessibilityProperties();

        internal Accessibility.AccessibilityProperties? AccessibilityIfCreated => _accessibility;

        internal int AccessibilityId { get; set; }

        /// <summary>Set by <c>Localize(...)</c>; re-applied by the screen when the language changes.</summary>
        internal Localization.LocalizationBinding? LocalizationBinding { get; set; }

        /// <summary>Number of visual children, in draw order (see <see cref="GetVisualChild"/>).</summary>
        protected internal virtual int VisualChildCount
        {
            get
            {
                // Leaves hit this on every walk: resolve the per-type answer once per instance.
                if (_hasCustomDescendants == 0)
                {
                    _hasCustomDescendants = OverridesGetDescendants.GetOrAdd(GetType(), static type =>
                        type.GetMethod(nameof(GetDescendants), Type.EmptyTypes)!.DeclaringType != typeof(Control)) ? (sbyte)1 : (sbyte)-1;
                }
                if (_hasCustomDescendants < 0)
                    return 0;

                var children = _fallbackChildren ??= new List<Control>();
                children.Clear();
                foreach (var child in GetDescendants())
                    children.Add(child);
                return children.Count;
            }
        }

        /// <summary>Visual child at <paramref name="index"/>; valid after reading <see cref="VisualChildCount"/>.</summary>
        protected internal virtual Control GetVisualChild(int index)
        {
            return _fallbackChildren![index];
        }

        protected internal virtual bool CapturesInputBeforeDescendants(BaseEventArgs args)
        {
            return false;
        }

        public virtual void OnClick()
        {
            Click?.Invoke(this, EventArgs.Empty);
            if (IsDoubleClick(ref _lastClickAt))
                DoubleClick?.Invoke(this, EventArgs.Empty);
            // After the handlers: a toggle sounds its new state - unless the mouse press already clicked.
            if (_clickSoundPlayed)
                _clickSoundPlayed = false;
            else if (GetClickSound() is { } sound)
                PlaySound(sound);
        }

        private bool _clickSoundPlayed;

        /// <summary>The sound when the mouse presses this control (the click comes on the press, not the
        /// release): <see cref="GetClickSound"/>; toggles answer with the state the click will give them.</summary>
        protected virtual Audio.UiSound? GetPressSound() => GetClickSound();

        private Audio.UiSoundOverrides? _sounds;

        /// <summary>
        ///     Sound settings for this control and everything inside it: mute, remap an event to another
        ///     sound, volume and pitch. The engine's <see cref="ScreenEngine.Sounds"/> plays them.
        /// </summary>
        public Audio.UiSoundOverrides Sounds => _sounds ??= new Audio.UiSoundOverrides();

        internal Audio.UiSoundOverrides? SoundOverrides => _sounds;

        /// <summary>Plays a UI sound for this control through its engine (its <see cref="Sounds"/> apply).</summary>
        protected internal bool PlaySound(Audio.UiSound sound) => ScreenEngine.For(this)?.PlayFeedback(sound, this) ?? false;

        /// <summary>
        ///     The sound of activating this control, also what makes it hover-sound: by default a click for
        ///     controls with a Click handler, none otherwise. Toggles answer with their new state.
        /// </summary>
        protected virtual Audio.UiSound? GetClickSound() => Click != null ? Audio.UiSound.Click : null;

        private bool _activatesOnKeys;

        /// <summary>
        ///     Whether Enter and Space click this control while it has focus, as they do a <see cref="Button"/>:
        ///     Space as a key (no repeat, no modifiers; works without window text input), Enter as a command, and a
        ///     typed space only from on-screen keyboards and IMEs. On for Button, CheckBox and ToggleSwitch; set it
        ///     on an app's own focusable control (<see cref="IsFocusable"/>) to give it the same activation.
        /// </summary>
        public bool ActivatesOnKeys
        {
            get => _activatesOnKeys;
            set
            {
                if (_activatesOnKeys == value)
                    return;
                _activatesOnKeys = value;
                if (value)
                {
                    KeyPressed += ActivateOnKeyPressed;
                    KeyDown += ActivateOnKeyDown;
                }
                else
                {
                    KeyPressed -= ActivateOnKeyPressed;
                    KeyDown -= ActivateOnKeyDown;
                }
            }
        }

        /// <summary>Raises Click when Enter or a typed space arrives (<see cref="ActivatesOnKeys"/>).</summary>
        private void ActivateOnKeyPressed(object? sender, KeyEventArgs args)
        {
            if (args.Modifiers != KeyboardModifiers.None)
                return;

            if (args.InputType == InputType.Command && args.Command == KeyboardCommand.Enter)
                OnClick();
            // A typed space activates only when no Space key is down: a physical Space already activated
            // through KeyDown (ActivateOnKeyDown); this path is for on-screen keyboards and IMEs.
            else if (args.InputType == InputType.Char && args.Char == ' '
                     && Screen?.InputSource.KeyboardState.IsKeyDown(Keys.Space) != true)
                OnClick();
        }

        /// <summary>Space activates as a key, so it works without window text input (surfaces, gamepad hosts).</summary>
        private void ActivateOnKeyDown(object? sender, KeyEventArgs args)
        {
            if (args.Key != Keys.Space || args.IsRepeat || args.Modifiers != KeyboardModifiers.None || args.Handled)
                return;
            args.Handled = true;
            OnClick();
        }

        public virtual void OnRightClick()
        {
            RightClick?.Invoke(this, EventArgs.Empty);
            if (IsDoubleClick(ref _lastRightClickAt))
                RightDoubleClick?.Invoke(this, EventArgs.Empty);
        }

        private void OnLongPressTimerElapsed(object? sender, EventArgs e)
        {
            _longPressTimer?.Stop();
            _toolTipLongPressTimer.Stop();
            TouchState = TouchStates.Released;
            ChangeVisualState();
            LongTouch?.Invoke(this, EventArgs.Empty);
        }

        private void OnToolTipHoverTimerElapsed(object? sender, EventArgs e)
        {
            ShowToolTip(_lastToolTipAnchorPosition);
        }

        private void OnToolTipLongPressTimerElapsed(object? sender, EventArgs e)
        {
            _toolTipLongPressTimer.Stop();
            if (!HasToolTip || ContextMenu != null)
                return;

            TouchState = TouchStates.Released;
            ChangeVisualState();
            ShowToolTip(_lastToolTipAnchorPosition);
        }

        // --- Render-space helpers -----------------------------------------------------------
        // OnDraw receives a rect that is already transformed (LayoutScale, popup zoom), so lengths
        // authored in layout units (padding, thickness, radii, glyph sizes) must be scaled with it.

        /// <summary>A horizontal layout length in render units.</summary>
        protected float ToRenderX(float length) => length * RenderScale.X;

        /// <summary>A vertical layout length in render units.</summary>
        protected float ToRenderY(float length) => length * RenderScale.Y;

        /// <summary>A uniform layout length (border width, glyph size) in render units.</summary>
        protected float ToRender(float length) => length * Math.Min(RenderScale.X, RenderScale.Y);

        protected Thickness ToRender(Thickness thickness)
            => RenderScale == Vector2.One ? thickness
               : new Thickness(thickness.Left * RenderScale.X, thickness.Top * RenderScale.Y, thickness.Right * RenderScale.X, thickness.Bottom * RenderScale.Y);

        /// <summary>
        ///     Border widths in render space: whole pixels, at least one (1 dp is 1 px at a layout scale of 0.667 and 3 px
        ///     at 2.75). A scale animation scales what shows at rest, so no edge jumps when it ends.
        /// </summary>
        private protected Thickness ToRenderStroke(Thickness thickness)
        {
            var rest = DrawnInMotion ? RestRenderScale : RenderScale;
            var motion = MotionScale;
            return new Thickness(
                DevicePixels.Round(thickness.Left * rest.X) * motion.X, DevicePixels.Round(thickness.Top * rest.Y) * motion.Y,
                DevicePixels.Round(thickness.Right * rest.X) * motion.X, DevicePixels.Round(thickness.Bottom * rest.Y) * motion.Y);
        }

        /// <summary>A uniform border width in render space, see <see cref="ToRenderStroke(Thickness)"/>.</summary>
        private protected float ToRenderStroke(float width) => DevicePixels.Round(width * RestScaleOfStrokes) * MotionOfStrokes;

        private float RestScaleOfStrokes => DrawnInMotion ? Math.Min(RestRenderScale.X, RestRenderScale.Y) : Math.Min(RenderScale.X, RenderScale.Y);

        private float MotionOfStrokes => Math.Min(MotionScale.X, MotionScale.Y);

        protected CornerRadius ToRender(CornerRadius radius)
        {
            if (RenderScale == Vector2.One || radius.IsEmpty)
                return radius;
            var s = Math.Min(RenderScale.X, RenderScale.Y);
            return new CornerRadius(radius.TopLeft * s, radius.TopRight * s, radius.BottomRight * s, radius.BottomLeft * s);
        }

        protected internal virtual void OnDraw(SpriteBatch spriteBatch, Rect rect)
        {
            DrawChrome(spriteBatch, rect);
        }

        /// <summary>
        ///     Draws the control's own chrome — shadows, background, border — from its properties and
        ///     theme style. Controls that replace <see cref="OnDraw"/> entirely call this first.
        /// </summary>
        protected void DrawChrome(SpriteBatch spriteBatch, Rect rect)
        {
            // Chrome may sit inside the control (Android's EditText draws its underline above a bottom
            // inset); hit testing and layout keep the full rectangle.
            rect = ChromeRect(rect);
            var radius = ToRender(CornerRadius);
            var border = ToRenderStroke(BorderThickness);
            var scale = Math.Min(RenderScale.X, RenderScale.Y);
            var motion = MotionScale;

            var shadow = Shadow;
            var background = BackgroundBrush;
            var backgroundFading = UpdateFade(ref _backgroundFade, background, TransitionProperty.Background);
            var borderBrush = BorderBrush;
            var borderFading = UpdateFade(ref _borderFade, borderBrush, TransitionProperty.BorderBrush);
            // Shadows follow the face's shape: a cut-corner face gets rounded corners there
            // instead of a square glow filling the cut.
            var shadowRadius = shadow != null && background is ChamferBrush chamfer ? chamfer.ShadowRadius(scale) : radius;
            for (var s = shadow; s != null; s = s.Also)
            {
                if (!s.Inset)
                    ShadowRenderer.Draw(spriteBatch, rect, shadowRadius, s, RenderOpacity, scale, motion);
            }

            if (backgroundFading)
            {
                var context = GetBrushContext(rect, radius, spriteBatch.GraphicsDevice);
                _backgroundFade!.Draw(spriteBatch, in context);
            }
            else if (background != null)
            {
                var context = GetBrushContext(rect, radius, spriteBatch.GraphicsDevice);
                background.Draw(spriteBatch, in context);
            }

            for (var s = shadow; s != null; s = s.Also)
            {
                if (s.Inset)
                    ShadowRenderer.Draw(spriteBatch, rect, radius, s, RenderOpacity, scale, motion);
            }

            if (BorderBevelLight is { } bevelLight && BorderBevelDark is { } bevelDark && HasBorder(BorderThickness) && !CornerRadius.IsEmpty)
            {
                RoundedRectRenderer.DrawBevelBorder(spriteBatch, rect, radius, border, bevelLight, bevelDark, RenderOpacity);
            }
            else if (borderFading && HasBorder(BorderThickness))
            {
                DrawBorderFade(spriteBatch, rect, radius, border);
            }
            else if (borderBrush != null && HasBorder(BorderThickness))
            {
                if (!CornerRadius.IsEmpty && borderBrush is SolidColorBrush solidBorder)
                    RoundedRectRenderer.DrawBorder(spriteBatch, rect, radius, border, Brush.ApplyOpacity(solidBorder.Color, RenderOpacity));
                else
                    DrawBorder(spriteBatch, rect, border, borderBrush, RenderOpacity);
            }
        }

        // Per type, not per instance: which draw hooks a subclass overrides (reflection once).
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (bool Draw, bool Overlay)> DrawOverrides = new();

        private (bool Draw, bool Overlay) GetDrawOverrides()
        {
            return DrawOverrides.GetOrAdd(GetType(), static type =>
            {
                static bool Overrides(Type t, string name) => t.GetMethod(
                        name,
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                        binder: null,
                        new[] { typeof(SpriteBatch), typeof(Rect) },
                        modifiers: null)!
                    .DeclaringType != typeof(Control);
                return (Overrides(type, nameof(OnDraw)), Overrides(type, nameof(OnDrawOverlay)));
            });
        }

        /// <summary>Whether <see cref="OnDraw"/> can produce output this frame. Plain layout
        /// containers (no background, border or shadow) skip their SpriteBatch Begin/End.</summary>
        internal bool NeedsDrawPass
        {
            get
            {
                if (GetDrawOverrides().Draw)
                    return true;
                return Shadow != null || BackgroundBrush != null || _backgroundFade is { IsRunning: true }
                    || ((BorderBrush != null || BorderBevelLight != null || _borderFade is { IsRunning: true }) && HasBorder(BorderThickness));
            }
        }

        /// <summary>Whether the renderer must open the second per-control SpriteBatch for
        /// <see cref="OnDrawOverlay"/> this frame. Skipping it for the common case (no override,
        /// enabled, unfocused) halves the per-control Begin/End pairs.</summary>
        internal bool NeedsOverlayPass
        {
            get
            {
                if (GetDrawOverrides().Overlay)
                    return true;

                if (IsFocusVisualShown)
                    return true;

                return !IsEnabled && DisabledOverlayBrush != null;
            }
        }

        /// <summary>
        ///     The control style's Focused state may pick the focus visual per control type (e.g. a
        ///     glow for buttons, a thick ring for text boxes); it applies while
        ///     <see cref="FocusVisualKind"/> still has the theme-wide value, so an explicit setting wins.
        /// </summary>
        internal FocusVisualKind EffectiveFocusVisualKind
        {
            get
            {
                if (ResolveStyle()?.Focused.FocusVisualKind is { } styled && FocusVisualKind == ResolveTheme().FocusVisualKind)
                    return styled;
                return FocusVisualKind;
            }
        }

        /// <summary>
        ///     Text entry keeps its focus ring after a click (it shows where typing goes); other
        ///     controls show it only while the user navigates with keyboard or gamepad.
        /// </summary>
        internal virtual bool ShowsFocusVisualForPointer => false;

        /// <summary>
        ///     The focus ring is drawn for keyboard/gamepad navigation only (like CSS :focus-visible):
        ///     clicking or tapping a button must not leave an outline behind.
        /// </summary>
        internal bool IsFocusVisualShown =>
            ShowFocusVisual && IsFocused && FocusBorderWidth > 0 && FocusBorderBrush != null
            && (ShowsFocusVisualForPointer || Screen is { FocusFollowsPointer: true } || ScreenEngine.For(this)?.KeyboardNavigationActive != false);

        protected internal virtual void OnDrawOverlay(SpriteBatch spriteBatch, Rect rect)
        {
            if (IsFocusVisualShown && FocusBorderBrush is { } focusBrush)
                DrawFocusVisual(spriteBatch, rect, FocusBorderWidth, focusBrush, EffectiveFocusVisualKind, RenderOpacity);

            if (!IsEnabled && DisabledOverlayBrush is { } disabledOverlay)
            {
                var context = GetOverlayContext(rect, spriteBatch.GraphicsDevice);
                DrawOverlay(spriteBatch, disabledOverlay, in context);
            }
        }

        /// <summary>The shape of the control as it shows, for a look on top of it (hover, pressed, disabled).</summary>
        internal BrushContext GetOverlayContext(Rect rect, GraphicsDevice device)
        {
            rect = ChromeRect(rect);
            return GetBrushContext(DrawsSubpixel ? rect : SnapFace(rect), ToRender(CornerRadius), device);
        }

        private protected void DrawOverlay(SpriteBatch spriteBatch, Brush brush, in BrushContext context)
        {
            // Cut-corner faces: the overlay takes the same shape instead of refilling the corners.
            if (BackgroundBrush is ChamferBrush chamfer && brush is SolidColorBrush solid)
            {
                chamfer.DrawShape(spriteBatch, in context, solid.Color);
                return;
            }

            // Backdrop brushes (frosted glass/acrylic) draw square; on rounded buttons that reads
            // as the button losing its corners — use their solid stand-in with the proper radius.
            if (!context.Radius.IsEmpty && brush.RoundedFallbackColor is { } fallback)
            {
                RoundedRectRenderer.DrawSolid(spriteBatch, context.Rect, context.Radius, Media.Brush.ApplyOpacity(fallback, RenderOpacity));
                return;
            }

            brush.Draw(spriteBatch, in context);
        }

        private BrushContext GetBrushContext(Rect rect, CornerRadius radius, GraphicsDevice device)
            => new BrushContext(rect, radius, RenderOpacity, device, (float)ScreenSystem.TotalTime.TotalSeconds, null, ToRender(1f)) { MotionScale = MotionScale };

        /// <summary>
        ///     Fills a part of the control (a track, a thumb, a row), all in render space. The brush learns the pixels per
        ///     layout unit, so the lines it draws itself are as wide as those of the chrome.
        /// </summary>
        private protected void FillPart(SpriteBatch spriteBatch, Brush brush, Rect rect, CornerRadius radius, float opacity)
        {
            if (rect.Width > 0 && rect.Height > 0)
                brush.Draw(spriteBatch, new BrushContext(rect, radius, opacity, spriteBatch.GraphicsDevice, 0, null, ToRender(1f)));
        }

        public virtual void UpdateLayout(Rect rect)
        {
            if (_suppressUpdate)
                return;

            // A collapsed control takes no room, whatever MinWidth or MinHeight says.
            if (IsGoneShown)
            {
                BoundingRect = ClippingRect = new Rect(rect.Left, rect.Top, 0, 0);
                return;
            }

            // Arranging a root (no parent control) starts a new layout pass: measures cached in
            // earlier passes expire, so state changes that never invalidated are still picked up.
            if (Parent is not Control)
                _layoutPassId++;

            var measuredSize = Measure();
            var offset = rect.Offset;

            var scale = LayoutRoundingScale;
            BoundingRect = GetRectForAlignment(rect, measuredSize, offset);
            if (scale > 0)
                BoundingRect = RoundToPixels(BoundingRect, scale);
            ClippingRect = BoundingRect - Margin;
            if (scale > 0)
                ClippingRect = RoundToPixels(ClippingRect, scale);
            if (LayoutTransitionsInUse)
                TrackLayoutMove();
        }

        /// <summary>Device pixels per layout unit when <see cref="ScreenEngineOptions.UseLayoutRounding"/> is on, else 0.</summary>
        private float LayoutRoundingScale
            => (Screen?.ScreenEngine ?? ScreenEngine.Instance) is { Options.UseLayoutRounding: true } engine ? engine.RenderScale : 0;

        /// <summary>
        ///     What layout rounding can add to or take from the width of a control inside others that are sized to it, in layout
        ///     units: half a pixel for a padding and up to one more for the next control around it.
        /// </summary>
        private protected float RoundingSlack => LayoutRoundingScale is > 0 and var scale ? 2 / scale : 0.01f;

        // Whole device pixels (layout units in, layout units out); NaN and infinity pass through.
        private static float RoundToPixels(float value, float scale)
            => value.IsFixed() ? DevicePixels.Nearest(value * scale) / scale : value;

        // A measured size. The content is rounded without its margins, so it has as many pixels with one margin as with
        // another, a visible one at least one. The margins are what UpdateLayout makes of them when it rounds the edges.
        private static float RoundToPixels(float size, float before, float after, float scale)
        {
            var content = (size - before - after) * scale;
            return size.IsFixed() && content > 0
                ? RoundToPixels(before, scale) + DevicePixels.Round(content) / scale - RoundToPixels(-after, scale)
                : RoundToPixels(size, scale);
        }

        // Rounds the edges, so neighbours sharing an edge keep sharing it. What is visible keeps at least one pixel.
        private static Rect RoundToPixels(Rect rect, float scale)
        {
            if (rect.Width <= 0 && rect.Height <= 0)
                return rect;
            var left = RoundToPixels(rect.Left, scale);
            var top = RoundToPixels(rect.Top, scale);
            return new Rect(left, top,
                Math.Max(DevicePixels.IsThin(rect.Width * scale) ? 1 / scale : 0, RoundToPixels(rect.Right, scale) - left),
                Math.Max(DevicePixels.IsThin(rect.Height * scale) ? 1 / scale : 0, RoundToPixels(rect.Bottom, scale) - top));
        }

        /// <summary>Moves an already arranged subtree by <paramref name="delta"/> without re-running
        /// layout (scrolling). Positions live only in the arranged rects, so this is equivalent to
        /// arranging the same subtree in a slot of the same size at a shifted origin.</summary>
        internal virtual void OffsetArrangement(PointF delta)
        {
            if (IsGoneShown)
                return;

            BoundingRect += delta;
            ClippingRect += delta;
            if (_layoutTracked)
                ShiftLayoutPosition(delta);
            var count = VisualChildCount;
            for (var i = 0; i < count; i++)
                GetVisualChild(i).OffsetArrangement(delta);
        }

        /// <summary>
        ///     The space for content that fills the control up to its frame (the rows of a list), in layout units: behind the
        ///     border and the lines the background brush draws, both as wide as they are in pixels. Inset by their layout
        ///     widths, rows cover a line of 1 dp at a layout scale of 0.667, and half of one on half pixels.
        /// </summary>
        private protected Rect GetRectInsideFrame()
        {
            var rect = BoundingRect - Margin;
            var scale = PixelsPerUnit;
            var frame = FrameInPixels(scale);
            if (!HasBorder(frame))
                return rect;

            var pixels = SnapFace(new Rect(rect.Left * scale, rect.Top * scale, rect.Width * scale, rect.Height * scale));
            return new Rect((pixels.Left + frame.Left) / scale, (pixels.Top + frame.Top) / scale,
                Math.Max(0, pixels.Width - frame.Horizontal) / scale, Math.Max(0, pixels.Height - frame.Vertical) / scale);
        }

        /// <summary>The size of a control that shows all of its content inside its frame, see <see cref="GetRectInsideFrame"/>.</summary>
        private protected Size AddFrame(Size content)
        {
            var scale = PixelsPerUnit;
            var frame = FrameInPixels(scale);
            return HasBorder(frame)
                ? new Size((DevicePixels.Ceiling(content.Width * scale) + frame.Horizontal) / scale, (DevicePixels.Ceiling(content.Height * scale) + frame.Vertical) / scale)
                : content;
        }

        /// <summary>The pixels the control is drawn at: up to its edges with a square border or a brush that draws a frame,
        /// everything else is cut like a fill.</summary>
        internal Rect SnapFace(Rect pixels)
            => HasBorder(BorderThickness) && CornerRadius.IsEmpty || BackgroundBrush is { ReachesEdges: true }
                ? DevicePixels.SnapEdges(pixels) : DevicePixels.Snap(pixels);

        private float PixelsPerUnit => Screen?.ScreenEngine is { RenderScale: > 0 } engine ? engine.RenderScale : 1;

        private Thickness FrameInPixels(float scale)
        {
            var border = BorderThickness;
            var lines = BackgroundBrush?.ContentInsetInPixels(scale) ?? default;
            return new Thickness(
                DevicePixels.Round(border.Left * scale) + lines.Left, DevicePixels.Round(border.Top * scale) + lines.Top,
                DevicePixels.Round(border.Right * scale) + lines.Right, DevicePixels.Round(border.Bottom * scale) + lines.Bottom);
        }

        protected Rect GetRectForAlignment(Rect rect, Size measuredSize, PointF offset)
        {
            // Center/Bottom/Right need a finite available extent; inside an unbounded axis
            // (e.g. a StackPanel's stacking direction arranges with Size.Infinity) the offset
            // would become Infinity/NaN, so fall back to Top/Left alignment there — the same
            // guard Stretch already applies.
            switch (VerticalAlignment)
            {
                case VerticalAlignment.Stretch:
                    if (!Height.IsFixed() && rect.Height.IsFixed()) measuredSize.Height = rect.Height;
                    break;
                case VerticalAlignment.Center:
                    if (rect.Height.IsFixed()) offset.Y += (rect.Height - measuredSize.Height) / 2;
                    break;
                case VerticalAlignment.Bottom:
                    if (rect.Height.IsFixed()) offset.Y += rect.Height - measuredSize.Height;
                    break;
            }

            switch (HorizontalAlignment)
            {
                case HorizontalAlignment.Stretch:
                    if (!Width.IsFixed() && rect.Width.IsFixed()) measuredSize.Width = rect.Width;
                    break;
                case HorizontalAlignment.Center:
                    if (rect.Width.IsFixed()) offset.X += (rect.Width - measuredSize.Width) / 2;
                    break;
                case HorizontalAlignment.Right:
                    if (rect.Width.IsFixed()) offset.X += rect.Width - measuredSize.Width;
                    break;
            }
            // The limits hold for the control itself, like in MeasureLayout: its margin comes on top.
            measuredSize = ApplyConstraints(measuredSize - Margin) + Margin;
            return new Rect(offset, measuredSize);
        }

        // Measure cache. Every arrange measures its subtree again (and a panel measures each child
        // both while measuring itself and while arranging it), so without caching a node deep in
        // the tree was measured once per ancestor. A cached size is valid for the current layout
        // pass until InvalidateLayout(true) passes through this control.
        private static int _layoutPassId;
        private int _desiredSizePass = -1;
        private Size _desiredSize;

        /// <summary>
        ///     <see cref="MeasureLayout"/> with a per-layout-pass cache. Panels and custom layout code
        ///     should measure children through this so each subtree is measured once per pass.
        /// </summary>
        public Size Measure()
        {
            if (_desiredSizePass == _layoutPassId)
                return _desiredSize;

            var size = MeasureLayout();
            if (LayoutRoundingScale is > 0 and var scale)
                size = new Size(RoundToPixels(size.Width, Margin.Left, Margin.Right, scale), RoundToPixels(size.Height, Margin.Top, Margin.Bottom, scale));
            _desiredSize = size;
            _desiredSizePass = _layoutPassId;
            return size;
        }

        public virtual Size MeasureLayout()
        {
            if (IsGoneShown)
                return Size.Empty;

            var width = Width.IsFixed() ? Width : 0;
            var height = Height.IsFixed() ? Height : 0;

            return ApplyConstraints(new Size(width, height)) + Margin;
        }

        protected internal Size ApplyConstraints(Size size)
        {
            if (MinWidth.IsFixed())
                size.Width = Math.Max(size.Width, MinWidth);
            if (MinHeight.IsFixed())
                size.Height = Math.Max(size.Height, MinHeight);
            // The theme minimum fills in only where the app stated nothing: an own MinWidth/MinHeight or a fixed Width/Height wins.
            var themeWidth = !_minWidthSet && !_widthSet;
            var themeHeight = !_minHeightSet && !_heightSet;
            if ((themeWidth || themeHeight) && UsesThemeMinimumSize && ResolveTheme().MinimumControlSize is > 0 and var themeMinimum)
            {
                if (themeWidth)
                    size.Width = Math.Max(size.Width, themeMinimum);
                if (themeHeight)
                    size.Height = Math.Max(size.Height, themeMinimum);
            }
            if (MaxWidth.IsFixed())
                size.Width = Math.Min(size.Width, MaxWidth);
            if (MaxHeight.IsFixed())
                size.Height = Math.Min(size.Height, MaxHeight);
            return size;
        }

        protected virtual void OnLongTouch()
        {
            LongTouch?.Invoke(this, EventArgs.Empty);
        }

        internal virtual void ChangeVisualState()
        {
        }

        #region Events

        /// <summary>The mouse pointer came over the control. Followed by exactly one <see cref="MouseLeave"/>.</summary>
        public event MouseEventHandler? MouseEnter;

        /// <summary>
        ///     The control is not hovered any more, whatever the reason: the pointer went away, or the control or a parent was
        ///     disabled, hidden, removed, scrolled away or covered by another screen or a popup.
        /// </summary>
        public event MouseEventHandler? MouseLeave;
        public event MouseEventHandler? MouseMove;
        public event MouseEventHandler? MouseDown;
        public event MouseEventHandler? MouseUp;
        public event ScrollWheelChangedEventHandler? ScrollWheelChanged;
        public event TouchEventHandler? TouchDown;
        public event TouchEventHandler? TouchUp;
        public event TouchEventHandler? TouchMove;
        public event TouchEventHandler? TouchCancel;

        /// <summary>A second finger joined the first on this control (it is the topmost one with pinch handlers).</summary>
        public event EventHandler<PinchEventArgs>? PinchStarted;

        /// <summary>Two fingers moved apart, together or turned (zoom, rotate); see <see cref="PinchEventArgs"/>.</summary>
        public event EventHandler<PinchEventArgs>? Pinch;

        /// <summary>A finger of the pinch lifted.</summary>
        public event EventHandler<PinchEventArgs>? PinchEnded;

        internal bool HandlesPinch => Pinch != null || PinchStarted != null;

        internal void RaisePinchStarted(PinchEventArgs args) => PinchStarted?.Invoke(this, args);

        internal void RaisePinch(PinchEventArgs args) => Pinch?.Invoke(this, args);

        internal void RaisePinchEnded(PinchEventArgs args) => PinchEnded?.Invoke(this, args);

        public event EventHandler? Click;
        public event EventHandler? DoubleClick;
        public event EventHandler? RightClick;
        public event EventHandler? RightDoubleClick;
        public event EventHandler? LongTouch;
        public event KeyEventHandler? KeyPressed;
        public event KeyEventHandler? KeyDown;
        public event KeyEventHandler? KeyUp;

        public event GotFocusEventHandler? GotFocus;
        public event LostFocusEventHandler? LostFocus;

        #endregion

        #region Event handlers

        internal void OnMouseEnter(MouseEventArgs args)
        {
            if (IsMouseHovering)
                return;
            HoverState = HoverStates.Hovering;
            if (IsEnabled && Screen is { PointerMovedThisUpdate: true } && GetClickSound() != null)
                PlaySound(Audio.UiSound.Hover);
            // Only a real pointer move selects: content appearing under a resting pointer (page swap,
            // layout change) enters too, but must not take focus from the control focused in code.
            if (Screen is { FocusFollowsPointer: true, PointerMovedThisUpdate: true })
                FocusFromPointer();
            foreach (var button in AllMouseButtons)
            {
                if (MouseButtonStates[button] == ButtonState.Pressed && !args.Buttons.Contains(button))
                    MouseButtonStates[button] = ButtonState.Released;
            }
            MouseEnter?.Invoke(this, args);
            StartToolTipHover(args.Position);
            ChangeVisualState();
        }

        internal void OnMouseLeave(MouseEventArgs args)
        {
            if (!IsMouseHovering)
                return;
            HoverState = HoverStates.NotHovering;
            ClearToolTipState();
            MouseLeave?.Invoke(this, args);
            ChangeVisualState();
        }

        internal void OnMouseDown(MouseEventArgs args)
        {
            LastPressPosition = args.Position;
            ClearToolTipState();
            foreach (var button in args.Buttons)
                MouseButtonStates[button] = ButtonState.Pressed;
            // Only a primary click on a focusable control moves focus; right-clicks and clicks on
            // labels/decoration must not blur an active TextBox (which would hide the soft keyboard).
            if (IsFocusable && args.Buttons.Contains(MouseButton.Left))
                Focus();
            MouseDown?.Invoke(this, args);
            ChangeVisualState();
            // The mouse clicks when the button goes down, like a physical key - the action still waits
            // for the release. (A finger may be starting a scroll: touch sounds on release.)
            if (IsEnabled && args.Buttons.Contains(MouseButton.Left) && GetPressSound() is { } pressSound)
            {
                PlaySound(pressSound);
                _clickSoundPlayed = true;
            }
            if ((Click != null && args.Buttons.Contains(MouseButton.Left)) || (RightClick != null && args.Buttons.Contains(MouseButton.Right)))
                args.Handled = true;
        }


        internal void OnMouseUp(MouseEventArgs args)
        {
            // Runs on every mouse release for every hovered control: track the two buttons that
            // matter as flags instead of allocating a list per event.
            var leftReleased = false;
            var rightReleased = false;
            foreach (var button in args.Buttons)
            {
                if (MouseButtonStates[button] == ButtonState.Pressed)
                {
                    MouseButtonStates[button] = ButtonState.Released;
                    leftReleased |= button == MouseButton.Left;
                    rightReleased |= button == MouseButton.Right;
                }
            }
            MouseUp?.Invoke(this, args);
            ChangeVisualState();
            if (Click != null && leftReleased)
            {
                OnClick();
                args.Handled = true;
            }
            if (RightClick != null && rightReleased)
            {
                OnRightClick();
                args.Handled = true;
            }
            if (leftReleased)
                _clickSoundPlayed = false;
        }

        /// <summary>
        ///     Tunneling notification for a new touch, delivered top-down to every control under the
        ///     finger before the bubbling <see cref="TouchDown"/> pass — so a container (e.g.
        ///     <see cref="ScrollViewer"/>) sees touches that a clickable descendant will handle.
        /// </summary>
        /// <returns>True when the control started following the finger (see <see cref="OnPreviewWithdrawn"/>).</returns>
        internal virtual bool OnPreviewTouchDown(TouchEventArgs args) => false;

        /// <summary>
        ///     The touch this control previewed went to a control on top of it, outside its own subtree (a tab bar
        ///     floating over a list): stop following that finger.
        /// </summary>
        internal virtual void OnPreviewWithdrawn()
        {
        }

        internal bool ContainsInTree(Control control) => IsSelfOrAncestorOf(control);

        /// <summary>Cancels a pending touch press (no click on release), e.g. when an ancestor starts panning.</summary>
        internal void CancelPendingTouch(TouchEventArgs args)
        {
            if (TouchState == TouchStates.Touched)
                OnTouchCancel(args);
        }

        /// <summary>A finger only looks "pressed" after resting this long (<see cref="ScreenEngineOptions.TouchPressedDelay"/>):
        /// if a scroll viewer starts panning first (the touch was a scroll, not a tap) nothing lights up.</summary>
        internal TimeSpan TouchPressedDelay => Screen?.ScreenEngine?.Options.TouchPressedDelay ?? DefaultTouchPressedDelay;

        internal static readonly TimeSpan DefaultTouchPressedDelay = TimeSpan.FromMilliseconds(200);

        /// <summary>When the current finger went down on this control.</summary>
        internal TimeSpan TouchDownTime => _touchDownTime;

        /// <summary>How long a quick tap (released before <see cref="TouchPressedDelay"/>) still shows
        /// the pressed look, so taps get feedback.</summary>
        internal static readonly TimeSpan TapFeedbackDuration = TimeSpan.FromMilliseconds(90);

        private TimeSpan _touchDownTime;
        private TimeSpan _tapFeedbackUntil;

        /// <summary>Whether touch input should currently draw the pressed state (see <see cref="TouchPressedDelay"/>).</summary>
        protected bool IsTouchPressedVisual
        {
            get
            {
                var now = ScreenSystem.TotalTime;
                if (TouchState == TouchStates.Touched)
                    return now - _touchDownTime >= TouchPressedDelay;
                return now < _tapFeedbackUntil;
            }
        }

        /// <summary>Whether a held mouse button over the control or a resting finger draws it pressed.</summary>
        protected bool IsPointerPressedVisual
            => HoverState == HoverStates.Hovering && MouseButtonStates[MouseButton.Left] == ButtonState.Pressed || IsTouchPressedVisual;

        /// <summary>Where the pointer last went down on this control (layout units): a ripple's origin.</summary>
        internal PointF LastPressPosition { get; private set; }

        internal void OnTouchDown(TouchEventArgs args)
        {
            LastPressPosition = args.Position;
            TouchState = TouchStates.Touched;
            _touchDownTime = ScreenSystem.TotalTime;
            _tapFeedbackUntil = TimeSpan.Zero;
            StartToolTipLongPress(args.Position);
            TouchDown?.Invoke(this, args);
            ChangeVisualState();
            if (LongTouch != null)
                _longPressTimer?.Start();

            if (Click != null)
                args.Handled = true;
        }

        internal void OnTouchUp(TouchEventArgs args)
        {
            _longPressTimer.Stop();
            _toolTipLongPressTimer.Stop();
            Screen?.ClearToolTip(this);
            if (TouchState == TouchStates.Touched)
            {
                // A tap shorter than the pressed delay still flashes the pressed look briefly.
                if (ScreenSystem.TotalTime - _touchDownTime < TouchPressedDelay)
                    _tapFeedbackUntil = ScreenSystem.TotalTime + TapFeedbackDuration;
                TouchState = TouchStates.Released;
                TouchUp?.Invoke(this, args);
                ChangeVisualState();

                if (Click != null)
                {
                    OnClick();
                    args.Handled = true;
                }
            }
            else
                TouchUp?.Invoke(this, args);
        }

        internal void OnTouchMove(TouchEventArgs args)
        {
            _lastToolTipAnchorPosition = args.Position;
            Screen?.UpdateToolTip(this, args.Position);
            if (HandleTouchDownEnter)
            {
                TouchState = TouchStates.Touched;
                ChangeVisualState();
            }
            TouchMove?.Invoke(this, args);
        }

        internal void OnMouseMove(MouseEventArgs args)
        {
            if (Screen is { FocusFollowsPointer: true })
                FocusFromPointer();
            _lastToolTipAnchorPosition = args.Position;
            Screen?.UpdateToolTip(this, args.Position);
            MouseMove?.Invoke(this, args);
        }

        internal void OnTouchCancel(TouchEventArgs args)
        {
            _longPressTimer.Stop();
            ClearToolTipState();
            TouchState = TouchStates.Released;
            TouchCancel?.Invoke(this, args);
            ChangeVisualState();
        }

        protected internal void OnKeyPressed(string key)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key));
        }

        protected internal void OnKeyPressed(string key, KeyboardModifiers modifiers)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key, modifiers));
        }

        protected internal void OnKeyPressed(char key)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key));
        }

        protected internal void OnKeyPressed(char key, KeyboardModifiers modifiers)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key, modifiers));
        }

        protected internal void OnKeyPressed(KeyboardCommand key)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key));
        }

        protected internal void OnKeyPressed(KeyboardCommand key, KeyboardModifiers modifiers)
        {
            KeyPressed?.Invoke(this, new KeyEventArgs(key, modifiers));
        }

        #endregion

        protected internal virtual void OnScrollWheelChanged(ScrollWheelChangedEventArgs args)
        {
            ScrollWheelChanged?.Invoke(this, args);
        }

        /// <summary>Lets go of everything pressed on the control and ends its hover (with <see cref="MouseLeave"/>).</summary>
        public void ResetInputs()
        {
            TouchState = TouchStates.Released;
            MouseButtonStates[MouseButton.Left] = ButtonState.Released;
            MouseButtonStates[MouseButton.Middle] = ButtonState.Released;
            MouseButtonStates[MouseButton.Right] = ButtonState.Released;
            if (IsMouseHovering)
                OnMouseLeave(new MouseEventArgs(Screen?.LastMousePosition ?? new PointF(-1, -1), new List<MouseButton>()));
            ClearToolTipState();
            ChangeVisualState();
        }

        internal void UpdateTimers()
        {
            _longPressTimer.Update();
            _toolTipHoverTimer.Update();
            _toolTipLongPressTimer.Update();
            UpdateTransitions();
            UpdatePresence();
            if (_animations.Count > 0)
            {
                UpdateAnimations();
                // Tweens write render state directly; also draws the frame a tween finished on.
                RequestRedraw();
            }
            UpdateMotion();
            OnFrameUpdate();
        }

        /// <summary>
        ///     Asks the engine showing this control to draw the next frame
        ///     (<see cref="PortableUI.RenderMode.OnDemand"/>). Property setters do this already through
        ///     <see cref="InvalidateLayout"/>; call it for state a custom control changes on its own
        ///     in update code. While drawing, use <see cref="ScreenEngine.RequestAnimationFrame"/>.
        /// </summary>
        public void RequestRedraw()
        {
            // Bubbles like any visual change, so cached ancestor layers re-render too.
            InvalidateLayout(false);
            ScreenEngine.For(this)?.RequestRedraw();
        }

        /// <summary>Runs once per screen update for every control in the tree (physics-style
        /// animations such as scroll momentum). Keep it cheap; most controls do nothing.</summary>
        internal virtual void OnFrameUpdate()
        {
        }

        internal void StartAnimation(ControlAnimation animation)
        {
            for (var i = _animations.Count - 1; i >= 0; i--)
            {
                animation.InheritVelocity(_animations[i]);
                if (_animations[i].RemoveConflictingTweens(animation))
                    _animations.RemoveAt(i);
            }

            _animations.Add(animation);
        }

        internal void RemoveAnimation(ControlAnimation animation)
        {
            _animations.Remove(animation);
        }

        internal void SetRenderState(float opacity, Vector2 scale, bool moving = false, Vector2? restScale = null)
        {
            RenderOpacity = opacity;
            RenderScale = scale;
            RestRenderScale = restScale ?? scale;
            DrawsSubpixel = false;
            DrawnInMotion = moving;
            if (!moving)
                return;
            if (!ResolveTheme().PixelMotion)
            {
                DrawsSubpixel = true;
                return;
            }

            // Pixel motion: the motion's share of the scale in whole multiples, so pixel fonts and
            // line widths stay crisp (a pixel font at 1.03x is smeared, at 1x or 2x it is sharp).
            var rest = restScale ?? scale;
            RenderScale = new Vector2(PixelStep(scale.X, rest.X), PixelStep(scale.Y, rest.Y));
        }

        private static float PixelStep(float scale, float rest)
        {
            if (rest <= 0)
                return scale;
            var motion = scale / rest;
            // Shrinking away (a pop-out, a fade to nothing) keeps its smooth scale.
            return motion < 0.75f ? scale : rest * Math.Max(1, MathF.Round(motion));
        }

        /// <summary>
        ///     True while this frame draws the control in motion with subpixel precision: it or an ancestor
        ///     animates, transitions, squashes or breathes, and the theme does not ask for
        ///     <see cref="PortableTheme.PixelMotion"/>. Shapes and text then sit at their exact fractional
        ///     positions (anti-aliased) instead of snapping to whole pixels, so motion glides.
        /// </summary>
        protected internal bool DrawsSubpixel { get; private set; }

        /// <summary>The render scale without the motion of this control and its ancestors (layout scale,
        /// popup zoom): text in motion rasterizes its glyphs at this size and scales them.</summary>
        protected Vector2 RestRenderScale { get; private set; } = Vector2.One;

        private bool DrawnInMotion { get; set; }

        /// <summary>
        ///     While the control is drawn in motion, how much its motion (its own and its ancestors' Scale, squash)
        ///     scales it beyond the rest pose; otherwise one. Size-keyed textures (gradients, shadow masks, rasterized
        ///     paths) are built at the rest size and stretched by it, so a scale animation builds nothing per frame.
        /// </summary>
        internal Vector2 MotionScale => DrawnInMotion && RestRenderScale.X > 0 && RestRenderScale.Y > 0
            ? RenderScale / RestRenderScale
            : Vector2.One;

        /// <summary>Whether drawing snaps to whole pixels now: <see cref="SnapToPixel"/>, except while the
        /// control moves with subpixel precision (<see cref="DrawsSubpixel"/>).</summary>
        protected bool SnapsDrawing => SnapToPixel && !DrawsSubpixel;

        /// <summary>A render-only motion is running on this control right now.</summary>
        internal bool IsInMotion => _animations.Count > 0 || IsTransitioning || IsPresenceAnimating || IsMotionDeformed || MovedFromOutside;

        /// <summary>
        ///     Moved every frame by something that sets its pose directly (a screen transition moves the screen root):
        ///     drawn as motion - subpixel, text scaled from its rest size instead of rasterized per frame.
        /// </summary>
        internal bool MovedFromOutside;

        protected internal virtual void OnGotFocus(GotFocusEventArgs args)
        {
            InvalidateLayout(false); // focus ring
            // Whoever walks the controls with the keyboard has no pointer to ask for the explanation with.
            if (HasToolTip && GetOptions().ToolTipOnKeyboardFocus && ScreenEngine.For(this)?.KeyboardNavigationActive == true)
                ShowToolTip(new PointF(ClippingRect.Left, ClippingRect.Bottom));
            GotFocus?.Invoke(this, args);
        }

        protected internal virtual void OnLostFocus(LostFocusEventArgs args)
        {
            InvalidateLayout(false);
            Screen?.ClearToolTip(this);
            LostFocus?.Invoke(this, args);
        }

        /// <summary>
        ///     A key went down while this control or a descendant has focus (bubbles from the focused
        ///     control up to the screen): any key, F1-F12 and Alt/Ctrl chords included. Set
        ///     <see cref="KeyEventArgs.Handled"/> to claim it - also Tab, Escape and arrows, which the
        ///     screen otherwise uses for navigation.
        /// </summary>
        protected virtual void OnKeyDown(KeyEventArgs args)
        {
            KeyDown?.Invoke(this, args);
        }

        /// <summary>A key went up while this control or a descendant has focus (bubbles like KeyDown).</summary>
        protected virtual void OnKeyUp(KeyEventArgs args)
        {
            KeyUp?.Invoke(this, args);
        }

        internal void RaiseKeyDown(KeyEventArgs args) => OnKeyDown(args);

        internal void RaiseKeyUp(KeyEventArgs args) => OnKeyUp(args);

        public void Focus()
        {
            if (!IsEnabled || !IsVisible || IsGone)
                return;
            if (ScreenEngine.For(this) is { } focusEngine)
                focusEngine.FocusedControl = this;
        }

        private static bool IsDoubleClick(ref TimeSpan? lastClickAt)
        {
            var now = ScreenSystem.TotalTime;
            var threshold = ScreenEngine.Instance?.Options.DoubleClickThreshold ?? TimeSpan.FromMilliseconds(400);
            var isDoubleClick = lastClickAt.HasValue && now - lastClickAt.Value <= threshold;
            lastClickAt = now;
            return isDoubleClick;
        }

        private bool HasToolTip => !string.IsNullOrEmpty(_toolTip);

        private ScreenEngineOptions GetOptions()
        {
            return Screen?.ScreenEngine?.Options ?? ScreenEngine.Instance?.Options ?? DefaultOptions;
        }

        private void StartToolTipHover(PointF position)
        {
            _lastToolTipAnchorPosition = position;
            if (!HasToolTip)
                return;

            var options = GetOptions();
            _toolTipHoverTimer.WaitTime = Math.Max(0, (int)options.ToolTipHoverDelay.TotalMilliseconds);
            _toolTipHoverTimer.Start();
        }

        private void StartToolTipLongPress(PointF position)
        {
            _lastToolTipAnchorPosition = position;
            if (!HasToolTip || ContextMenu != null)
                return;

            var options = GetOptions();
            _toolTipLongPressTimer.WaitTime = Math.Max(0, (int)options.ToolTipLongPressDelay.TotalMilliseconds);
            _toolTipLongPressTimer.Start();
        }

        private void ShowToolTip(PointF position)
        {
            if (!HasToolTip || !IsEnabled || !IsVisible || IsGone)
                return;

            Screen?.ShowToolTip(this, _toolTip!, position);
        }

        private void ClearToolTipState()
        {
            _toolTipHoverTimer.Stop();
            _toolTipLongPressTimer.Stop();
            Screen?.ClearToolTip(this);
        }

        private static void DrawBorder(SpriteBatch spriteBatch, Rect rect, float width, Brush brush, float opacity)
        {
            DrawBorder(spriteBatch, rect, new Thickness(width), brush, opacity);
        }

        private void DrawFocusVisual(SpriteBatch spriteBatch, Rect rect, float width, Brush brush, FocusVisualKind kind, float opacity)
        {
            // Layout lengths in render space (LayoutScale); the plain ring sits a small gap outside
            // the control so it reads as focus rather than as a heavier border. Whole pixels close the ring and keep
            // it equally far away on every side. They are cut, not rounded: the thin ring must not grow into its gap.
            float Line(float length) => DevicePixels.Cut(length * RestScaleOfStrokes) * MotionOfStrokes;
            var radius = ToRender(CornerRadius);
            if (!DrawsSubpixel)
                rect = SnapFace(rect);
            var line = Line(width);
            if (kind == FocusVisualKind.Rectangle)
            {
                const float distance = 2;
                var gap = width < distance ? line + ToRenderStroke(distance - width) : Line(distance);
                rect += new Thickness(gap);
                if (!radius.IsEmpty)
                    radius = new CornerRadius(radius.TopLeft + gap, radius.TopRight + gap, radius.BottomRight + gap, radius.BottomLeft + gap);
            }
            // Rounded controls get a focus ring that follows their corner radius.
            if (!radius.IsEmpty && brush is SolidColorBrush solidBrush && kind != FocusVisualKind.Dotted)
            {
                var color = Media.Brush.ApplyOpacity(solidBrush.Color, opacity);
                switch (kind)
                {
                    case FocusVisualKind.Glow:
                        var glowRadius = new CornerRadius(
                            radius.TopLeft + line, radius.TopRight + line,
                            radius.BottomRight + line, radius.BottomLeft + line);
                        RoundedRectRenderer.DrawBorder(spriteBatch, rect + new Thickness(line), glowRadius, new Thickness(Line(width * 3)), Media.Brush.ApplyOpacity(solidBrush.Color, opacity * 0.28f));
                        RoundedRectRenderer.DrawBorder(spriteBatch, rect, radius, new Thickness(line), color);
                        break;
                    case FocusVisualKind.Thick:
                        RoundedRectRenderer.DrawBorder(spriteBatch, rect, radius, new Thickness(Line(width * 2)), color);
                        break;
                    default:
                        RoundedRectRenderer.DrawBorder(spriteBatch, rect, radius, new Thickness(line), color);
                        break;
                }

                return;
            }

            switch (kind)
            {
                case FocusVisualKind.Dotted:
                    DrawDottedBorder(spriteBatch, rect, line, brush, opacity);
                    break;
                case FocusVisualKind.Glow:
                    DrawBorder(spriteBatch, rect + new Thickness(line), Line(width * 3), brush, opacity * 0.28f);
                    DrawBorder(spriteBatch, rect, line, brush, opacity);
                    break;
                case FocusVisualKind.Thick:
                    DrawBorder(spriteBatch, rect, Line(width * 2), brush, opacity);
                    break;
                default:
                    DrawBorder(spriteBatch, rect, line, brush, opacity);
                    break;
            }
        }

        private static void DrawBorder(SpriteBatch spriteBatch, Rect rect, Thickness width, Brush brush, float opacity)
        {
            BorderRenderer.Draw(spriteBatch, rect, width, brush, opacity);
        }

        private static bool HasBorder(Thickness thickness)
        {
            return thickness.Left > 0 || thickness.Top > 0 || thickness.Right > 0 || thickness.Bottom > 0;
        }

        private static void DrawDottedBorder(SpriteBatch spriteBatch, Rect rect, float width, Brush brush, float opacity)
        {
            var dash = Math.Max(1, width * 2);
            DrawDottedLine(spriteBatch, new Rect(rect.Left, rect.Top, rect.Width, width), dash, true, brush, opacity);
            DrawDottedLine(spriteBatch, new Rect(rect.Left, rect.Bottom - width, rect.Width, width), dash, true, brush, opacity);
            DrawDottedLine(spriteBatch, new Rect(rect.Left, rect.Top, width, rect.Height), dash, false, brush, opacity);
            DrawDottedLine(spriteBatch, new Rect(rect.Right - width, rect.Top, width, rect.Height), dash, false, brush, opacity);
        }

        private static void DrawDottedLine(SpriteBatch spriteBatch, Rect line, float dash, bool horizontal, Brush brush, float opacity)
        {
            var length = horizontal ? line.Width : line.Height;
            for (var offset = 0f; offset < length; offset += dash * 2)
            {
                var segmentLength = Math.Min(dash, length - offset);
                var segment = horizontal
                    ? new Rect(line.Left + offset, line.Top, segmentLength, line.Height)
                    : new Rect(line.Left, line.Top + offset, line.Width, segmentLength);
                brush.Draw(spriteBatch, segment, opacity);
            }
        }

        private void UpdateAnimations()
        {
            for (var i = _animations.Count - 1; i >= 0; i--)
            {
                // A completion callback may cancel or start other animations on this control,
                // shrinking the list below the current index.
                if (i >= _animations.Count)
                    continue;
                var animation = _animations[i];
                if (animation.Update())
                    _animations.Remove(animation);
            }
        }
    }
}
