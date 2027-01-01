using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework.Input;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Controls.Events;
using MonoGame.PortableUI.Controls.Input;

namespace MonoGame.PortableUI.Tests
{
    [TestClass]
    public class ToolTipRegressionTests
    {
        [TestInitialize]
        public void ResetState()
        {
            FallbackEngine.Reset();
            ScreenSystem.TotalTime = TimeSpan.Zero;
        }

        [TestMethod]
        public void Tooltip_hover_delay_controls_visibility_and_mouse_leave_clears_it()
        {
            var screen = new TestScreen();
            var button = AttachButton(screen);
            button.ToolTip = "Run the action";

            button.OnMouseEnter(new MouseEventArgs(new PointF(12, 8), new List<MouseButton>()));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(499);
            button.UpdateTimers();

            Assert.IsFalse(screen.IsToolTipVisibleFor(button));

            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(500);
            button.UpdateTimers();

            Assert.IsTrue(screen.IsToolTipVisibleFor(button));

            button.OnMouseLeave(new MouseEventArgs(new PointF(220, 8), new List<MouseButton>()));

            Assert.IsFalse(screen.IsToolTipVisibleFor(button));
        }

        [TestMethod]
        [DataRow(ToolTipPlacement.Above, 200)]
        [DataRow(ToolTipPlacement.Below, 200)]
        [DataRow(ToolTipPlacement.Above, 0)]
        public void Tooltip_sits_above_or_below_its_control_wherever_there_is_room(ToolTipPlacement placement, int top)
        {
            var engine = FallbackEngine.Reset();
            engine.SetScreenSize(800, 600);
            var screen = new TestScreen();
            var button = new InspectableButton { Width = 160, Height = 32, ToolTip = "Run the action", ToolTipPlacement = placement };
            screen.Content = button;
            engine.NavigateToScreen(screen, ScreenTransition.None);
            button.UpdateLayout(new Rect(300, top, 160, 32));

            button.OnMouseEnter(new MouseEventArgs(new PointF(301, top + 1), new List<MouseButton>()));
            ScreenSystem.TotalTime = TimeSpan.FromSeconds(1);
            button.UpdateTimers();

            var popup = (ToolTipPopup)typeof(Screen).GetField("_toolTip", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(screen)!;
            var box = popup.BoundingRect;
            Assert.AreEqual(380, box.Left + box.Width / 2, 1);
            if (placement == ToolTipPlacement.Above && top > 0)
                Assert.AreEqual(top - engine.Options.ToolTipGap, box.Bottom, 1);
            else
                Assert.AreEqual(top + 32 + engine.Options.ToolTipGap, box.Top, 1);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Tooltip_opens_for_the_control_the_keyboard_moves_to(bool wanted)
        {
            var engine = FallbackEngine.Reset();
            engine.Options.ToolTipOnKeyboardFocus = wanted;
            var screen = new TestScreen();
            var button = AttachButton(screen);
            button.ToolTip = "Run the action";
            engine.NavigateToScreen(screen, ScreenTransition.None);

            engine.FocusedControl = button;
            Assert.IsFalse(screen.IsToolTipVisibleFor(button), "the pointer focused it");
            engine.FocusedControl = null;
            engine.KeyboardNavigationActive = true;
            engine.FocusedControl = button;

            Assert.AreEqual(wanted, screen.IsToolTipVisibleFor(button));
            engine.FocusedControl = null;
            Assert.IsFalse(screen.IsToolTipVisibleFor(button));
        }

        [TestMethod]
        public void Tooltip_popup_is_reused_and_shown_in_full_again_when_its_fade_out_is_interrupted()
        {
            var screen = new TestScreen();
            var button = AttachButton(screen);
            var popupField = typeof(Screen).GetField("_toolTip", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            button.ToolTip = "First";

            button.OnMouseEnter(new MouseEventArgs(new PointF(12, 8), new List<MouseButton>()));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(500);
            button.UpdateTimers();
            var first = (ToolTipPopup)popupField.GetValue(screen)!;
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(700);
            first.UpdateTimers();
            Assert.AreEqual(1, first.Opacity, 1e-6);

            // Leave, and come back while the popup is still fading out.
            button.OnMouseLeave(new MouseEventArgs(new PointF(220, 8), new List<MouseButton>()));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(740);
            first.UpdateTimers();
            Assert.IsTrue(first.Opacity is > 0 and < 1, $"fading out, opacity {first.Opacity}");
            button.ToolTip = "Second";
            button.OnMouseEnter(new MouseEventArgs(new PointF(12, 8), new List<MouseButton>()));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(1240);
            button.UpdateTimers();

            var second = (ToolTipPopup)popupField.GetValue(screen)!;
            Assert.AreSame(first, second);
            Assert.AreEqual("Second", ((TextBlock)second.Content!).Text);
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(1500);
            second.UpdateTimers();
            Assert.AreEqual(1, second.Opacity, 1e-6);
            Assert.AreEqual(Microsoft.Xna.Framework.Vector2.One, second.Scale);
            Assert.AreEqual(Microsoft.Xna.Framework.Vector2.Zero, second.Translation);
            Assert.IsTrue(screen.IsToolTipVisibleFor(button));
        }

        [TestMethod]
        public void Tooltip_touch_long_press_shows_tooltip_and_suppresses_click()
        {
            var screen = new TestScreen();
            var button = AttachButton(screen);
            var clicks = 0;
            button.ToolTip = "Long press help";
            button.Click += (sender, args) => clicks++;

            button.OnTouchDown(new TouchEventArgs(new PointF(8, 8)));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(649);
            button.UpdateTimers();

            Assert.IsFalse(screen.IsToolTipVisibleFor(button));

            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(650);
            button.UpdateTimers();

            Assert.IsTrue(screen.IsToolTipVisibleFor(button));

            button.OnTouchUp(new TouchEventArgs(new PointF(8, 8)));

            Assert.AreEqual(0, clicks);
            Assert.IsFalse(screen.IsToolTipVisibleFor(button));
        }

        [TestMethod]
        public void Context_menu_takes_touch_long_press_precedence_over_tooltip()
        {
            var screen = new TestScreen();
            var button = AttachButton(screen);
            button.ToolTip = "Menu help";
            button.ContextMenu = new ContextMenu();

            button.OnTouchDown(new TouchEventArgs(new PointF(8, 8)));
            ScreenSystem.TotalTime = TimeSpan.FromMilliseconds(650);
            button.UpdateTimers();

            Assert.IsFalse(screen.IsToolTipVisibleFor(button));
        }

        [TestMethod]
        public void Popup_clamping_keeps_rect_inside_each_screen_edge()
        {
            var screenRect = new Rect(0, 0, 100, 80);

            var right = Screen.ClampPopupRect(new Rect(90, 20, 30, 10), screenRect, 4);
            var left = Screen.ClampPopupRect(new Rect(-20, 20, 30, 10), screenRect, 4);
            var top = Screen.ClampPopupRect(new Rect(20, -12, 30, 10), screenRect, 4);
            var bottom = Screen.ClampPopupRect(new Rect(20, 76, 30, 10), screenRect, 4);

            Assert.AreEqual(66, right.Left);
            Assert.AreEqual(4, left.Left);
            Assert.AreEqual(4, top.Top);
            Assert.AreEqual(66, bottom.Top);
        }

        [TestMethod]
        public void Disabling_control_clears_focus_inputs_and_active_tooltip()
        {
            // Its own engine: focus lives per engine, and ScreenEngine.Instance is whatever an earlier test left.
            using var game = new Microsoft.Xna.Framework.Game();
            using var engine = ScreenEngine.CreateSurfaceEngine(game, new ScreenEngineOptions { AddComponentToGame = false, ScreenSizeMode = ScreenSizeMode.Manual, DebugOverlayKey = null });
            var screen = new TestScreen();
            engine.NavigateToScreen(screen);
            var button = AttachButton(screen);
            button.ToolTip = "Disabled help";
            button.Focus();
            Assert.AreSame(button, engine.FocusedControl, "precondition");
            screen.ShowToolTip(button, button.ToolTip!, new PointF(8, 8));
            button.OnMouseEnter(new MouseEventArgs(new PointF(8, 8), new List<MouseButton>()));
            button.OnMouseDown(new MouseEventArgs(new PointF(8, 8), MouseButton.Left));
            button.OnTouchDown(new TouchEventArgs(new PointF(8, 8)));

            button.IsEnabled = false;

            Assert.IsNull(engine.FocusedControl);
            Assert.IsFalse(screen.IsToolTipVisibleFor(button));
            Assert.AreEqual(HoverStates.NotHovering, button.CurrentHoverState);
            Assert.AreEqual(TouchStates.Released, button.CurrentTouchState);
            Assert.AreEqual(ButtonState.Released, button.LeftMouseButtonState);
        }

        [TestMethod]
        public void Interactive_controls_enable_focus_visuals_by_default()
        {
            Assert.IsTrue(new Button().ShowFocusVisual);
            Assert.IsTrue(new TextBox().ShowFocusVisual);
            Assert.IsNotNull(new Button().FocusBorderBrush);
            Assert.IsNotNull(new Button().DisabledOverlayBrush);
        }

        private static InspectableButton AttachButton(TestScreen screen)
        {
            var button = new InspectableButton
            {
                Text = "Action",
                Width = 160,
                Height = 32
            };
            screen.Content = button;
            button.UpdateLayout(new Rect(0, 0, 160, 32));
            return button;
        }

        private sealed class TestScreen : Screen
        {
        }

        private sealed class InspectableButton : Button
        {
            public HoverStates CurrentHoverState => HoverState;
            public TouchStates CurrentTouchState => TouchState;
            public ButtonState LeftMouseButtonState => MouseButtonStates[MouseButton.Left];
        }
    }
}
