# MonoGame.PortableUI — Agent Guide

A WPF-inspired retained-tree UI library for MonoGame. Core library targets `net10.0` (DesktopGL), `net10.0-windows`
(WindowsDX, DirectX 11) and `net10.0-android`.
No XAML — trees are built in C#. Known open issues and deferred work live in `docs/audit.md`.

## Repository layout

- `src/MonoGame.PortableUI` — the library (controls, layout, input, media/brushes, theming core, `FontStashUIFont` runtime fonts via FontStashSharp — in the core until MonoGame's own font system lands). Core visuals with shaders live here too: glass brushes (`Media/Glass`: frosted, acrylic, liquid, shimmer), the backdrop blur they sample (`BackdropRenderer`/`BackdropManager`/`BackdropSource`, default renderer of `ScreenEngine.BackdropRenderer`), `ProgressiveBlur`; shaders `Shaders/*.fx` + `*.ogl.mgfxo` (OpenGL) + `*.dx11.mgfxo` (DirectX 11, `ps_4_0_level_9_3` via `PS_SHADERMODEL`), each target embedding its own, loaded by `CoreShaders` for the running backend (`CoreShaders.Profile`; a shader that cannot load is reported once via `Trace`). Recompile both with `eng/build-effects.ps1` (Windows) after editing a `.fx`.
  **Decision:** the effects package is for decorative post effects only; core visuals (glass, blur) belong in the core and must never silently degrade because an optional assembly did not load (a referenced package whose types are unused never runs its module initializer).
- `src/MonoGame.PortableUI.Effects` — optional decorative post effects, NuGet ID `CodeIX.PortableUI.Effects`: concrete
  `PostEffect`s (scanlines, CRT barrel, vignette, film grain, bloom, dot matrix) + `PostProcessManager`, shaders `PostFx`
  and `Primitives` (`compiled/*.mgfxo`, `src/*.fx`, `EffectCache`, which also finds the core's shaders by name). It installs
  itself on first use (`[ModuleInitializer]` → `EffectRenderers.PostEffects`). The core keeps the `PostEffect` base
  (with `IsDisplayOnly`/`DisplayToUi`/`UiToDisplay` for pointer mapping), the effect lists and the
  `IPostEffectRenderer` hook; without the package post effects are skipped. Namespaces are unchanged.
  It sees core internals (`InternalsVisibleTo`) and ships in lockstep with the core version.
- `src/MonoGame.PortableUI.Themes` — theme catalog add-on (depends on the effects package), NuGet ID `CodeIX.PortableUI.Themes` because the `MonoGame.` prefix is reserved on NuGet (`PortableThemes.All`, 42 themes incl. 5 game UIs, one self-contained file each under `Themes/`; `ThemeBuilder` lives in the core so a theme file can be copied alone — see `Themes/README.md`).
- `samples/MonoGame.PortableUI.Demo` — DesktopGL demo; `samples/MonoGame.PortableUI.Demo.Android` — Android host.
- `tests/MonoGame.PortableUI.Tests` — MSTest suite (headless, no graphics device needed for most tests).
- `benchmarks/` — BenchmarkDotNet. `docs/` — fonts, release process, historical issue log (`issues.md`), audit (`audit.md`).

## Build, test, run

```bash
dotnet tool restore                                  # MGCB/MGFXC local tools
dotnet test tests/MonoGame.PortableUI.Tests          # fastest verification loop
dotnet build MonoGame.PortableUI.slnx -c Release     # full solution — requires the Android workload!
dotnet run --project samples/MonoGame.PortableUI.Demo
dotnet run --project benchmarks/MonoGame.PortableUI.Benchmarks -c Release -- --filter *Layout*
```

- Building the `.slnx` includes `net10.0-android` inner builds and needs `dotnet workload install android`.
  **Prefer targeting individual projects** when iterating on desktop.
- Demo flags: `--theme <id>`, `--screenshot <dir>` (renders every theme to PNG and exits — the primary
  visual-verification loop), `--screenshot-screen <tab>`, `--layout-scale 0.667` and `--layout-rounding` (the same pictures at another
  render scale or in whole layout pixels: after touching drawing code look at one below 1, at 1.5 and at 2.75), `--benchmark-navigation out.csv` (frame times while never-seen pages slide in), `--benchmark-scale out.csv` (a shadowed solid/gradient/glass card scaling); env var `PORTABLEUI_DEMO_THEME`.
- Conventions: `Nullable=enable`, `ImplicitUsings=disable` (write full `using`s), central package versions
  (`Directory.Packages.props`), warnings-as-errors only on CI (`CI=true`).

## Architecture

**Class hierarchy:** `FrameworkElement` (Parent, BackgroundBrush, InvalidateLayout) → `UIElement`
(IsVisible/IsGone) → `Control` (the workhorse: sizing, margin/alignment, input events, theming,
animations, tooltips, context menu). Specializations: `Panel` → `Grid`/`StackPanel`/`SwipePresenter`/`Canvas` (absolute positions; moves shift via `OffsetArrangement`, no layout pass);
`ContentControl` → `Button` (→ `ToggleButton` → `RadioButton`), `Border`, `CheckBox`, `ScrollViewer`,
`FlyOut`, `Badge`; `TextBlock` → `TextBox`; direct: `ListBox`, `DataGrid`, `Slider`, `ProgressBar`, `DrawingCanvas` (immediate `DrawingContext`: triangles via `BasicEffect` between `End`/`ResumeControlBatch`),
`ToggleSwitch` (its `Track`/`Knob` are private child controls exposed as `Control`; the knob moves by its shown `Translation` under a `PartMotion`, `Animation/PartMotion.cs`, which themes default per part), `TabControl`, `SegmentedControl` (equal option slots; its `Indicator` Border moves by shown `Translation` under a `PartMotion`, and a clipping cover layer moving with it holds the labels in the selected colours, counter-translated), `ThemeIsland`. `ContextMenu`/`MenuItem`/`TabItem` are plain objects, not controls.

**Top level:** `ScreenEngine` owns navigation, focus, viewport scaling (`ReferenceSize` letter-boxing),
the optional post-effect and backdrop renderers (`PostEffectRenderer`/`BackdropRenderer`, null without the effects package). `ScreenComponent` is the MonoGame `DrawableGameComponent` pumping
Update/Draw. Each `Screen` is a `FrameworkElement` hosting a private root `Grid` (`_mainGrid`).

**Layout contract (two-phase, WPF-like):**
- `MeasureLayout() : Size` — bottom-up desired size. `float.NaN` = Auto, `float.PositiveInfinity` =
  unbounded; test with `SizeEx.IsFixed`. Base `Control` returns fixed size (or 0) + constraints + Margin —
  the correct order is `ApplyConstraints(size) + Margin` (Min/Max exclude margin).
- Measure children through `child.Measure()`, not `child.MeasureLayout()`: it caches the result per
  layout pass (a pass starts when a root — parent not a `Control` — is arranged) and
  `InvalidateLayout(true)` drops the cache along the bubble path. Calling `MeasureLayout` directly
  re-measures the whole subtree once per ancestor.
- `UpdateLayout(Rect)` — top-down arrange. Sets `BoundingRect` (margin box), `ClippingRect`
  (= BoundingRect − Margin, the content/hit-test box), `ClientRect`.
- Invalidation: `Control.InvalidateLayout(bool boundsChanged)` bubbles to `Screen`, which marks a dirty
  flag; **one** layout pass runs per frame (start of `Screen.Update`, safety-net flush before `Draw`).
  Explicit `control.UpdateLayout(rect)` is synchronous — tests rely on that. If library code must read
  a fresh `BoundingRect` right after mutating properties, flush via the screen's layout-if-dirty path
  rather than assuming setters laid out synchronously. `InvalidateLayout(false)` (visual-only change)
  does **not** schedule a pass — use it only for state read at draw time.
- Scrolling shifts the arranged content (`OffsetArrangement`) instead of re-arranging it, as long as
  nothing inside invalidated; positions must therefore live only in `BoundingRect`/`ClippingRect`.

**Rendering:** immediate-mode traversal in `Screen.Draw`. Each visible control gets a `RenderContext`
(accumulated transform/opacity/scissor), `GraphicsDevice.ScissorRectangle` is set per control, and
`OnDraw` runs in its own `SpriteBatch.Begin/End` (skipped for controls without an `OnDraw` override,
background, border or shadow); `OnDrawOverlay` gets a second batch only for types that override it.
Translucent rounded fills use a 9-slice of a per-radius mask (`RoundedRectRenderer`), never a
per-size texture; rounded gradients (`StretchedCorners`) compute only the corners at element pixels and stretch 64 texels
between them. Offscreen passes: backdrop blur (glass brushes) and post-FX (CRT/scanline/etc.) via the
effects package's renderers (UI and island targets rented from `RenderTargetPool`), and the letter-box scale target. Render targets are pooled (`RenderTargetHelper`) and recreated on device reset.

**Whole pixels at rest:** the conversion `Rect` → `Rectangle` cuts position and size each, so a line handed to `SpriteBatch` as it is
vanishes below scale 1. `Common/DevicePixels` holds the rules instead: widths of borders and lines go through `Control.ToRenderStroke`
(half up, at least 1 px), the height of a track through `DevicePixels.AtLeastOne`. A fill covers `DevicePixels.Snap(rect)`; a square border and a
brush with a frame of its own (`Brush.ReachesEdges`) cover `SnapEdges(rect)`, which can be a pixel more; `Control.SnapFace` knows which.
Draw a part of a control with `FillPart` and a look on top of it with `GetOverlayContext` + `DrawOverlay`, so the brush gets the scaled radius and the
scale. Containers arrange their content in `GetRectInsideFrame()` and add `AddFrame()` to their natural size.

**Render on demand:** `ScreenEngineOptions.RenderMode = OnDemand` (the Android demo uses it) draws only
when a frame was requested and otherwise calls `Game.SuppressDraw()` and sleeps out
`IdleUpdateInterval` in one wait that `ScreenEngine.WakeUp()` (input bridge, cross-thread `RequestRedraw`,
`InvokeOnGameThread`) or the next `RequestRedrawAt` cuts short. Requests come from
`Screen.InvalidateLayout` (any property change), input activity (+250 ms grace), running animations,
transitions, `InvokeOnGameThread`, insets/viewport changes. A visual that changes with time **only at
draw time** must ask for its next frame from `OnDraw`: `ScreenEngine.RequestAnimationFrame()` (or
`RequestAnimationFrameAt(time)` like the caret) — otherwise it freezes in OnDemand mode. State flipped by
time in update code calls `Control.RequestRedraw()`. Check `FramesDrawn`/`FramesSkipped`, and on Android
`dumpsys SurfaceFlinger --latency` must show 0 frames on an idle screen.
`UISurface` consumes the same bookkeeping itself (any `RenderMode`): `NeedsRedraw`/`NextRedrawDue` peek,
`DrawIfNeeded`/`DrawIfNeededTo` consume; `DrawTo` renders into a host's atlas tile through a scratch target
shared per device and pixel size (every offscreen pass assumes a full target of the surface's size, so never
draw a surface with a viewport offset). `PostEffectMode` (All/ThemeOnly/None) is the host's switch over theme
and display effects. Surface engines (`IsSurfaceEngine`) keep no offscreen targets between draws: post-FX/island
targets, clip layers and the glass stack backdrop are rented from `RenderTargetPool` (per device and size) and
returned at the end of `DrawStack`; only layer caches stay per engine. `--benchmark-surfaces` measures it.

**Layer cache:** `Control.CacheMode = CacheMode.Bitmap` draws the control's subtree into a render target
and composites one quad while it stays valid (scrolling only moves it; consecutive composites share a
batch). Validity rests on the **visual invalidation contract**: anything read at draw time must, when it
changes, call `InvalidateLayout(false)` (or `RequestRedraw()`, which bubbles the same way) so cached
ancestors go dirty - property setters, `HoverState`/`TouchState`, focus, `Opacity`/`Scale`/`Translation`,
`ScrollViewer.Offset` already do. Draw-time animation (`RequestAnimationFrame[At]`) during a layer
render marks it dirty/refreshes it; layers re-rendered in three consecutive frames (for any reason,
e.g. a list scrolling itself) are drawn live for 30 frames, doubling up to 240 while they keep changing.
Safety net: a press/release, key or text input and `InvokeOnGameThread` re-render every layer once, so
property changes in handlers show even where a setter does not invalidate - per-frame changes from
game code still must call `RequestRedraw()`. Layer render targets must use `PreserveContents`: nested
layers and clip passes switch targets mid-render. `ListBox.ItemCacheMode` caches rows. Global changes bump `ScreenEngine.LayerCacheGeneration`. Subtrees with backdrop (glass) brushes,
post-FX islands or overscroll stretch, and transient scales, are drawn live. Unused caches are freed
after 120 frames of their engine; budget three screens of pixels. Surface engines share one budget per `Game`
(`UISurface.SharedLayerCacheBudgetPixels`, 3×1080p): an unseen surface never ages its caches, so a surface in
view evicts the least recently drawn caches of others (global tick; never caches drawn in the current tick; a
nested surface draw does not advance the tick).

**Implicit transitions:** with a `control.Transitions` entry, the `Scale`/`Translation`/`Opacity` setters
start a transition and the getters return the *target*; what is drawn lives in the fields (`ShownScale`,
`ShownTranslation`, `ShownOpacity`). Render code and `Animation` tweens read/write the shown values
(`SetScaleShown` etc. also stop a running transition) - never route per-frame animation writes through the
public setters. Layout values (`TransitionProperty.Size`/`Margin`/`TextSize`) are the exception: their fields hold the shown
value, the getters return it (layout reads them everywhere) and each frame of the transition re-lays out; Auto (NaN) ends snap,
moving text is set at the larger end's size and scaled down (`TextBlock.GlyphSize`), measured and drawn alike - glyph advances of changing sizes jitter. Background/border/text colours fade at draw time (`BrushFade`/`ColorFade`, keyed on the
brush reference; theme switch and first draw snap; `CompleteTransitions()` snaps a subtree).

**Layout transitions (FLIP):** `TransitionProperty.Layout` / `Panel.LayoutTransition` / `ListBox.LayoutTransition`.
`Control.UpdateLayout` ends in `TrackLayoutMove` (only once `LayoutTransitionsInUse` - a static flag keeps the hot path free
until something configures one): the arranged top-left is compared with the last one and the difference minus the
nearest tracked ancestor's move in the same pass glides as `_layoutOffset` (folded into `GetRenderTransform`, render-only).
`OffsetArrangement` shifts the remembered position (scrolling never glides); children of `ScrollViewer`/`SwipePresenter`/
`VirtualItemsPanel` are tracked boundaries that never glide. `Canvas` moves glide via `GlideFromArrangementMove`. ListBox
rows are recycled, so the list keys shown tops by item (`TakeShownRowTops` before rebinding, `GlideMovedRows` after arranging).

**Shared elements:** `Control.SharedElementKey`. Navigation (`Push`/`NavigateBack`) captures the drawn rects of keyed
controls on the screen being left (`ScreenEngine.SharedElements.cs`, only once `SharedElementsInUse`); the target screen's
first layout (`PerformLayoutIfDirty` / `Draw` → `ResolveSharedElements`) starts flights: shared scale + layout-glide offset
from the twin's rect, `SharedFlightRole.Flying` controls are skipped in their tree and drawn by the last-drawn screen
(`SharedFlightHost`) from the root, cross-faded with the hidden twin stretched onto the flying rect (by distortion). Unkeyed controls with a `SharedFlightLayer` are set aside
during the tree draw while flights run (`Screen.SetsAsideForFlights`: in frame coordinates only - the frame or a ProgressiveBlur's full-frame picture -
not in layers/clips/islands/warm-up) with their parent context; the host draws flights and set-aside controls in one order by
`SharedFlightLayer` (flights first at equal layers, `Screen.DrawSharedFlights`, `ScreenEngine.AboveFlightScreens`). Consecutive items
whose target lies in a `ProgressiveBlur` drawn this frame (`ProgressiveBlur.DrawnBands`) go into one frame-sized picture that gets
its bands (`ComposeBlurred`, tint by coverage so it is not applied twice).

**Enter/exit:** `Control.VisibilityTransition` animates `IsVisible`/`IsGone`. The properties return the target; while an exit plays
`UIElement.ExitHolds` keeps it in layout and drawing. Layout and draw code therefore read `IsGoneShown`/`IsVisibleShown`, while input, focus,
tab stops and accessibility read the public properties (an exiting control takes no input). The pose (`PresenceScale`/`PresenceOffset`/
`PresenceOpacity`, `Control.Presence.cs`) is folded into `GetRenderTransform` and `RenderContext.ForControl` on top of the shown values.

**Motion rendering:** `RenderContext.Moving` marks a control or ancestor in motion (`Control.IsInMotion`:
animation, transition, squash/breath). Then `Control.DrawsSubpixel` (unless the theme sets `PixelMotion`) turns
off text snapping (`SnapsDrawing`) and `RoundedRectRenderer.Subpixel` draws fractional rects through padded
9-slice masks with linear filtering; whole-pixel rects keep the snapped path, so static output never changes.
With `PixelMotion` the motion part of `RenderScale` is rounded to whole multiples (`PixelStep`).
Size-keyed textures are built at the rest size while a control moves (`Control.MotionScale` = render scale / rest scale,
passed as `BrushContext.MotionScale`; brushes read `RestPixelWidth`/`RestPixelHeight`/`RestRadius`) and stretched: rounded
gradients and image brushes, `PathShape` rasters, and shadow layers (rest layer count and corner masks,
`RoundedRectRenderer.DrawSolidScaledCorners`), so a Scale animation builds nothing per frame.

**Progressive blur:** `ProgressiveBlur` (`Screen.ProgressiveBlur.cs`) draws its subtree into a full-frame `RenderTargetPool`
target, composites the rows outside its bands sharp and hands each band to `ScreenEngine.ProgressiveBlurRenderer`
(core `ProgressiveBlurRenderer`, shader `Shaders/ProgressiveBlur.fx`: one downscale to <= 24 texels of radius, separable Gaussian with taps spread by the
row's radius, compose shader mixes sharp/blurred/tint by row; a tint with its own extent, `TopTintHeight`/`BottomTintHeight`, is a separate `Tint` pass over the composed rows). Both bands are prepared before the frame's target is rebound.
A deep 2x pyramid was tried first and shimmered while scrolling. Nested blurs draw sharp inside the outer one.

**Deformation:** `Control.Deformation` (soft-body grid, `Animation/Deformation.cs`) is updated in `UpdateMotion` from the
translation velocity; while `IsActive`, `Screen.TryDrawDeformed` renders the control with `RenderTransformSuppressed`
(rest pose, no own transform) into a `RenderTargetPool` texture and draws it as a BasicEffect mesh moved by
`GetRenderTransform() * parent`. Counts as motion (`IsMotionDeformed`), so ancestors' layer caches draw live.
`Rotation`/`Skew` (render-only, about `TransformOrigin`, not hit-tested) use the same path at every quality: controls draw
into axis-aligned rects, so a control with `HasOffAxisTransform` is drawn as its rest-pose texture on one quad (or the
deformation grid); when no texture is possible (glass inside, too large) it draws with `OffAxisSuppressed`, unrotated.
`TryMeasureLayer` includes descendants' render transforms, so rotated children are not cut off in layers.

**Render quality:** `ScreenEngineOptions.RenderQuality` (Auto = Low in Android battery saver, else High)
resolves to `ScreenEngine.EffectiveRenderQuality` each update. Drawing code reads it through the static
`ScreenEngine.DrawingQuality` / `AnimatesDecorations` (the engine currently drawing). New expensive or
perpetually animated visuals must honour it: skip at Low (blur, post FX, heavy overdraw), freeze below
High (anything that would request a frame forever). Never encode quality in theme files.

**Input:** `Screen.Update` polls `IInputSource` (mouse, touch, keyboard) and diffs against the previous
state. While the window is inactive (`Game.IsActive` false) a `DeviceInputSource` reads as an inactive source (pointer
gone, nothing pressed, wheel frozen) - desktop MonoGame reports mouse buttons globally, so clicks into other windows would
reach the UI; `ScreenEngineOptions.InputWhenInactive` opts out, custom sources are never gated. Routing is **bubbling** (depth-first descendants, then self; `args.Handled` stops it); siblings are
visited **topmost first** (reverse `GetDescendants` order = reverse draw order). The only tunneling hook is
`OnPreviewTouchDown`, which lets containers like `ScrollViewer` start a pan under a clickable child; a pan
past the threshold cancels the child's pending click. Hit-testing uses `ClippingRect` — margins are inert. Hover is a state, not
an edge the pointer crosses: `VisualTreeHelper.EnterReached` and `LeaveUnreached` are exact counterparts (same rules for hidden, disabled,
clipped), so every `MouseEnter` is followed by one `MouseLeave`. Whatever changes what a resting pointer reaches calls
`Screen.MarkHoverStale()`; a control taken out of the tree is left in the next update (`RememberDetachedHover`), not amid the change. Focus lives in
the owning engine's `FocusedControl` (per engine, so several surfaces/players keep separate focus; resolve it with `ScreenEngine.For(control)`); only controls with
`IsFocusable` take focus on left-mouse-down. Enter/Space activate the focused clickable control (`Control.ActivatesOnKeys`: on for Button/CheckBox/ToggleSwitch, app controls opt in).
`ScreenSystem.TotalTime` is the global clock for animations, timers, caret blink, and double-click.
Keyboard: every key (F1-F12, Alt/Ctrl chords) is raised as `KeyDown`/`KeyUp` (`KeyEventArgs.Key`, `IsRepeat`,
`Handled`) on the focused control, bubbling through its parents to `Screen.KeyDown`; only unclaimed keys get the
screen's meaning (debug overlay key, Tab, Escape, arrow navigation, `KeyboardCommand` editing commands via
`KeyPressed`). `ScreenEngineOptions.DebugOverlayKey` (F3, null on surfaces). Text arrives separately as chars.
Space activates buttons as a key (`KeyDown`), a typed space only when no Space key is down. `Screen.FocusFollowsPointer` (menu mode: pointer focuses, hover merges into focus; a `TextBox` only by a click) and `Screen.WrapFocusNavigation` are opt-in.
Arrow keys and the gamepad (`IInputSource.GamePad`: D-pad/stick, A, B, Y, shoulders) are screen-level:
a direction the focused control does not claim via `HandlesDirection` moves focus spatially
(`Screen.MoveFocus`) and scrolls it into view; Escape/B close the open popup or raise
`Screen.BackRequested`. Popups opened from keyboard/gamepad take focus and return it on close.
In its first update after becoming the active one (`_resyncInput`) a screen leaves everything held then to the screen it was pressed on:
mouse buttons, a finger (`_touchFromOtherScreen`), keys (`_keysFromOtherScreen`: taken out of the pressed keys until let go, so no
`KeyDown`, repeat or `KeyUp`), gamepad buttons and direction. Wheel and pointer start from where they are (`TakePointerAsItIs`), so they
neither scroll nor take the focus. Tests that press a key or turn the wheel right after a navigation need one update in between.
Navigation: `NavigateToScreen` / `PushOverlay` (screens below stay drawn, frozen) with `ScreenTransition` (enum of built-ins) or a
`ScreenTransitionAnimation` (progress 0..1 sets `ScreenVisual`s of the top screen and the one below; popping runs it
backwards; a non-overlay push draws the covered screen during the transition, `BelowOnTop` swaps the order; the
visual moves the screen root and its background);
Frozen screens still follow what changes for the whole app: a new size lays out every screen (`ScreenEngine.InvalidateScreens`), and
`RefreshFrozenScreens` runs their `Screen.ApplyGlobalChanges` (theme, text measures, language) before the active screen's update.
`OnNavigatedTo`/`OnNavigatedFrom` hooks; focus is restored on `NavigateBack`. A screen pushed with a transition is drawn
once offscreen at rest (half a pixel off, as in motion) at the next `DrawStack` (`WarmUpScreens`); the transition and flights
are postponed by that draw's time, so first-use costs (glyphs, masks, gradients) land before the first step. The Android demo's
"Open a new page" (with a warm-up switch) logs each transition's frame times to logcat (`PortableUI.Nav`); a tapped card on
that page pulses (Scale transition, the third card is acrylic glass) and logs its frames as `pulse`.

**Theme transitions:** `ScreenEngine.TransitionTheme` takes a picture of the old look at the next draw and applies the change at the following update. Live (the default): if `apply` replaced every visible screen or its `Content`, the old screens (or `GhostScreen`s holding the old content) are kept as the change's `ThemeLayer.Ghosts` with `Screen.ThemeOverride` = the old theme (read first by `Control.ResolveTheme`) and `NullInputSource`. They are updated each frame and redrawn into the picture target before it is composited; otherwise the picture stays still. Changes stack (`_themeLayers`, oldest first): each live layer's old look is its ghosts with the previous layer composited in, so a change during a change continues from what is on screen. A layer that ends drops the ones before it. Ghost `ScrollViewer`s with a `StateKey` (or a place key: `RestoresScrollState`, `Screen.PlaceScrollStates`, a hash of the tree path computed each layout) follow the screen the content came from. When `VisibleScreens` differ from the screens shown after apply, the layer hurries to its end in 250 ms. Ghosts are redrawn only when `Screen.VisualDirty` is set or they requested an animation frame while drawing. `ElementFade` (`ScreenEngine.ElementFade.cs`): each update pairs the ghost's tree with the new one (`Screen.ThemeTwins`, a new control → `ThemeTwin` with its old twin and its window). `Screen.DrawControlBatched` draws a control's own visuals at its share and its twin's `OnDraw` over it at the rest. Surfaces draw the new face fully under the fading old one. Pace comes from `Control.ThemeFade` (TextBlocks flip by default). Paired ghosts keep their on-screen layout (`Screen.KeepArrangement`); a `ProgressiveBlur` mixes its tint with its twin's. The picture target comes from `RenderTargetPool` (a new one stalls the GPU); `PrepareThemeTransition` creates two ahead of time.

**UI sound:** `ScreenEngine.Sounds` (`UiSoundService`) plays semantic events through an `IUiSoundPlayer`
(`SoundEffectUiSoundPlayer`, synthesized defaults in `UiSoundSynth`). Controls raise them: `Control.OnClick` plays
`GetClickSound()` (Click when a Click handler exists; toggles override with their new state), hover only on a real
pointer move (`Screen.PointerMovedThisUpdate`), Screen plays FocusMove/Open/Close/Back. Sound only for user
actions, never for programmatic property sets. `control.Sounds` overrides apply to the subtree. With `UseThemeSounds` the
set comes from `control.ResolveTheme().ResolveSounds()` (`PortableTheme.Sounds`, era defaults set in `ThemeBuilder`);
players are cached per `UiSoundSet` in a static table (`UiSoundSet.PlayerFactory` is swappable for tests). Controls and Screen
raise events through `ScreenEngine.PlayFeedback`, which also fires `engine.Haptics` (`UiHapticService`) on the
device in `engine.LastInputDevice` (tracked in `Screen.TrackInputActivity`); backends `GamePadRumbleHaptics`,
`AndroidHaptics` (`#if ANDROID`, `View.PerformHapticFeedback`; on a Pixel 5 Tick/Tap/Click/Heavy/Double play TEXTURE_TICK/CLICK/CLICK/HEAVY_CLICK/DOUBLE_CLICK, usage TOUCH, off with the touch-feedback setting; check with `dumpsys vibrator_manager`). The pulse per event comes from the
control's theme (`PortableTheme.Haptics` / `ResolveHaptics()`, era defaults in `ThemeBuilder.DefaultHaptics`) unless
`engine.Haptics.SetHaptic` overrides it.

**App-wide services** (all on `ScreenEngine` unless noted; screens pick changes up on their next update via
version counters, never by rebuilding, in `Screen.ApplyGlobalChanges`): `TextScaling` (static, text size factor; text is also measured
again when the engine's `DrawScale` changes, `Screen.TextMeasure`), `Localizer.Default`
(static, string catalogues; bind with `control.Localize(...)`), `FontManager.DefaultDynamicFont` (UIFont
backend; a theme's `Typography.ResolveDynamicFont()` - its `DynamicFont` or the TTF registered for its `FontName` via
`FontManager.RegisterDynamicFont` - overrides it per screen/surface/island; pixel fonts snap to their grid, `PixelFontDetector`. It measures in the
pixels of the engine that shows the text, so measure through `TextBlock.MeasureText` or inside `ScreenEngine.MeasureFor(control)`), `SafeAreaInsets` (+ `SafeAreaPanel`; without one, the outermost vertical `ScrollViewer` grows its range by the part the keyboard covers, `ScrollsAboveKeyboard`), `OnScreenKeyboard`, `AccessibilityBridge`, `Toasts`,
`ShowModal`. Platform hooks for Android live in the core's `#if ANDROID` files (`AndroidWindowInsets`,
`AndroidOnScreenKeyboard`, `AndroidTextScaling`, `AndroidAccessibilityBridge`); they are compiled but not
device-tested (`AndroidHaptics` is). There is no iOS head. Platform callbacks must go through `InvokeOnGameThread`.
`WindowsAccessibilityBridge` (`#if !ANDROID`, both desktop targets) is the UI Automation provider: `Accessibility/Windows` holds hand-declared
source-generated COM (`UiaInterop`, method order = vtable order; no `ComImport`, trimmed apps have no built-in COM), the pure mapping (`UiaMapping`), the published
state (`UiaTree`) and the providers (root + one flat child per node). UIA calls arrive on its own threads, so providers read only the `UiaTree` snapshot and act
through `UiaTree.Run`. The HWND comes from SDL's `SDL_GetWindowWMInfo` (`GameWindowHandle`); the bridge re-subclasses when MonoGame recreates the window.
Test without a reader: the client classes of Windows PowerShell 5.1 (`Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes`) against the demo (`--mute`).
Desktop window text input reaches exactly one engine per `Game`: the `UISurface` with
`HasKeyboardFocus` (set directly or via `SurfaceFocusManager`), otherwise the regular engine(s);
surface engines never type on their own. A display can be a text-mode screen (`TextGrid`): the
pointer is snapped to character cells after the display curvature is undone (`Screen.TransformPointerPosition`). `SurfaceFocusManager.RouteTextInput` is only for platforms
without window text input.

## Implementing a control

Override as needed: `MeasureLayout`/`UpdateLayout` (custom layout), `OnDraw`/`OnDrawOverlay` (visuals),
`GetDescendants` **and** `VisualChildCount`/`GetVisualChild(i)` (children — the per-frame walks use the
indexed pair; a control overriding only `GetDescendants` falls back to a materialized list), `GetThemeStyle`/`GetThemeBackgroundBrush`/`OnThemeChanged` (theming), `GetInkOverflow` (drawing that reaches past the box - the clip is the box plus shadow, focus ring and this),
`GetVisualState`/`ChangeVisualState` (state visuals), `CapturesInputBeforeDescendants` (claim input
before children, e.g. scrollbar), `ClipsDescendants`. Wire behavior to events (`Click`, `MouseDown`,
`TouchDown`, `KeyPressed`, …) in the constructor. Interactive drag behaviors must wire **both** mouse
and touch events.

**Theming pattern:** visual properties resolve live from the current theme's `ControlStyle` slot unless
explicitly set by the user. The constructor seeds snapshots from `PortableTheme.ResolveCurrent()`;
`OnThemeChanged(old, new)` re-seeds only values still reference-equal to the old theme's (so user
overrides survive theme switches). App controls use `StyleKey` + `PortableTheme.Styles` (named slots) instead. New built-in themed controls get a `ControlStyle` slot in
`PortableTheme.FromPalette` with **palette-derived defaults** — never edit the 42 theme files for a new
slot. Theme resolution is cached per global `ThemeVersion`.

**Buttons and chrome brushes:** `Button.Variant` (Primary/Secondary/Danger) resolves the theme's
`PrimaryButton`/`SecondaryButton`/`DangerButton` slots — use variants instead of setting
`BackgroundBrush`, or the theme's look is lost. Theme-level shapes: `BevelBrush` (Win9x),
`FrameBrush` (concentric rings, pixel notches), `ChamferBrush` (cut corners, accent bar),
`ShadowStyle.Also` (chained shadows, e.g. neumorphism). Brushes get `BrushContext.Scale` for HiDPI line widths.

**Item controls**: `TabControl` materializes one child per item; `ListBox` and `DataGrid` virtualize by
default (`IsVirtualizing`) — the internal `VirtualItemsPanel` realizes only the rows in view and recycles
them on scroll (it overrides `OffsetArrangement`, which scrolling calls instead of a layout pass), with
one shared row height. Rows carry their item/display index in `Tag`/`Index`; never assume row position
= item index. The full item→child sync runs in the layout pass (`MeasureLayout`/`UpdateLayout`); `GetDescendants()` (called
several times per frame) only rebuilds on a count mismatch. After editing items **in place** call
`Refresh()` — adds/removes are picked up on the next layout pass. `DataGrid` sorting reorders a
display-order index list (`DisplayedItems`), never the caller's `Items`.

## Pitfalls

- **Premultiplied alpha when drawing, straight alpha in the API.** Brushes/masks draw with premultiplied
  colors (`Color * alpha`, not `new Color(r,g,b,a)`); `RoundedRectRenderer` expects premultiplied input.
  But every colour the public API takes (brush colours, `TextColor`, `TintColor`, `ShadowStyle.Color`,
  theme colours) is straight alpha and premultiplied by `Brush.ApplyOpacity`/`Premultiply` - in API-facing
  code write `color.WithAlpha(a)` (`ColorAlpha`), never `color * a`, or the alpha is applied twice.
- **Hot paths must not allocate.** No LINQ in `MeasureLayout`/`UpdateLayout`/`OnDraw`/per-frame update
  code; reuse buffers (see pressed-keys/render-target caching in `Screen`/`ScreenComponent`).
- **GPU resources need device-lifetime handling.** Any static `Texture2D` cache must register
  `DeviceReset`/`Disposing` cleanup and bound growth — follow `BrushTextureCache`.
- **Don't call `ScreenEngine.Instance` from rendering code** — derive the `GraphicsDevice` from the
  `SpriteBatch` at hand; surface engines are not `Instance`.
- **Android host:** the back buffer must equal the game view's real size — call
  `AndroidSurfaceSize.Follow(view, graphics, engine)` in `Initialize`. MonoGame letter-boxes a
  differently shaped preferred size into the view with a negative viewport offset, so drawing shifts
  while scissor rects do not and text disappears (this is what broke edge-to-edge). Edge to edge works
  with it (`SetDecorFitsSystemWindows(false)`, cutout `ShortEdges`, transparent bars) plus a
  `SafeAreaPanel`; use `ScreenEngineOptions.LayoutScale = density` for dp layout. Screenshot via
  `adb shell screenrecord` (screencap doesn't capture the GL surface).
- **`Rect.Contains`** is inclusive on Left/Top, exclusive on Right/Bottom.
- **Android game loop off the UI thread:** with MonoGame's default `RenderOnUIThread = true` every loop
  iteration is marshalled to the UI thread (~1.8 ms CPU each) and an idle sleep blocks the UI looper, so
  idle costs ~7 % CPU. The demo sets `RenderOnUIThread = false` + `AndroidInputBridge.Attach(view,
  engine)` + a 250 ms idle interval: ~0.5 %. In that mode MonoGame's `TouchPanel`/`Keyboard` are unsafe
  (unsynchronized, touch listener set from the wrong thread) - PortableUI reads the bridge instead - and
  any view access from game code must go through `AndroidUiThread.Run`/`view.Post`.
- **Status bar after resume:** MonoGame's Android presentation parameters report `IsFullScreen = true`
  even for windowed games and `AndroidGameActivity.OnResume` turns that into `FLAG_FULLSCREEN`, which it
  never clears. `AndroidSurfaceSize.Follow` writes the window's real state into the parameters on pause
  (clearing the flag afterwards would make Android re-show bars over an app's immersive mode). Apps
  with their own immersive mode re-apply it in `OnResume`, posted (see the demo's `MainActivity`).
- **Frame pacing:** a fixed time step (MonoGame's default, 60 Hz) on a 90/120 Hz panel shows some
  refreshes twice - visible judder while scrolling. App-style hosts set `IsFixedTimeStep = false` with
  `SynchronizeWithVerticalRetrace = true` so frames follow vsync (the Android demo: 90 fps on a Pixel 5,
  every frame one refresh apart, and less CPU than the fixed step's 1 ms sleep spin). Animations and
  fling already use real elapsed time. Check pacing with `dumpsys SurfaceFlinger --latency` intervals.
- **Verification loop:** run the test suite, then the demo `--screenshot` sweep and diff PNGs against a
  baseline before/after visual changes; run `*Layout*` benchmarks for layout-path changes.
