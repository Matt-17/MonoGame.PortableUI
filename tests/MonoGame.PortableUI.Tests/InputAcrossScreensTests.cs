using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Haptics;
using MonoGame.PortableUI.Input;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>#294: input belongs to the screen it was made on. Keys and gamepad buttons still held when another screen
    /// becomes the active one count there only after they were let go, as with the mouse and a finger; a wheel turned and a
    /// pointer moved before that are no input of the new screen at all.</summary>
    [TestClass]
    [DoNotParallelize]
    public class InputAcrossScreensTests
    {
        private sealed class Page : Screen
        {
            public readonly List<string> Log = new List<string>();

            public Page(VirtualInputSource input)
            {
                InputSource = input;
                KeyDown += (_, args) => Log.Add((args.Modifiers != KeyboardModifiers.None ? args.Modifiers + "+" : "") + args.Key + (args.IsRepeat ? " again" : ""));
                KeyUp += (_, args) => Log.Add("up " + args.Key);
            }
        }

        private sealed class Ui : IDisposable
        {
            private readonly Game _game = new Game();
            public readonly VirtualInputSource Input = new VirtualInputSource();
            public readonly ScreenEngine Engine;
            public readonly Page Page;

            public Ui(Control? content = null)
            {
                ScreenSystem.TotalTime = TimeSpan.FromSeconds(1);
                Engine = ScreenEngine.Initialize(_game, new ScreenEngineOptions { AddComponentToGame = false });
                Engine.SetScreenSize(400, 300);
                Engine.TransitionDuration = TimeSpan.Zero;
                Page = new Page(Input) { Content = content };
                Engine.NavigateToScreen(Page);
                Step();
            }

            public void Step(int frames = 1)
            {
                for (var i = 0; i < frames; i++)
                    Engine.Update(new GameTime(ScreenSystem.TotalTime + TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(16)));
            }

            public void Hold(params Keys[] keys)
            {
                Input.SetKeyboardState(new KeyboardState(keys));
                Step();
            }

            public void Hold(Buttons button, Vector2 stick = default)
            {
                Input.SetGamePadState(new GamePadState(new GamePadThumbSticks(stick, Vector2.Zero), new GamePadTriggers(), new GamePadButtons(button),
                    new GamePadDPad(State(button, Buttons.DPadUp), State(button, Buttons.DPadDown), State(button, Buttons.DPadLeft), State(button, Buttons.DPadRight))));
                Step();
            }

            private static ButtonState State(Buttons held, Buttons button) => (held & button) != 0 ? ButtonState.Pressed : ButtonState.Released;

            public void LetGo()
            {
                Hold();
                Hold(0);
            }

            public void Click(Control control)
            {
                var at = new PointF(control.ClippingRect.Left + 5, control.ClippingRect.Top + 5);
                Input.SetPointer(at);
                Step();
                Input.SetPointer(at, leftDown: true);
                Step();
                Input.SetPointer(at);
                Step(2);
            }

            /// <summary>Touch platforms move the mouse to the finger and leave it there.</summary>
            public void Tap(Control control)
            {
                var at = new PointF(control.ClippingRect.Left + 5, control.ClippingRect.Top + 5);
                Input.SetPointer(at);
                foreach (var state in new[] { TouchLocationState.Pressed, TouchLocationState.Moved, TouchLocationState.Released })
                {
                    Input.SetTouches(new TouchCollection(new[] { new TouchLocation(1, state, new Vector2(at.X, at.Y)) }));
                    Step();
                }
                Input.SetTouches(new TouchCollection(Array.Empty<TouchLocation>()));
                Step();
            }

            public ModalScreen Open(Control content)
            {
                var modal = Engine.ShowModal(content);
                modal.InputSource = Input;
                return modal;
            }

            public void Dispose()
            {
                Engine.Dispose();
                _game.Dispose();
            }
        }

        /// <summary>Long enough for a held key to repeat many times.</summary>
        private const int LongHold = 80;

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Back_closes_only_the_top_one_of_two_stacked_pages(bool gamePad)
        {
            using var ui = new Ui();
            var pause = ui.Open(new Button { Text = "Options" });
            ui.Step();
            var options = ui.Open(new Button { Text = "Back" });
            ui.Step();

            if (gamePad)
                ui.Hold(Buttons.B);
            else
                ui.Hold(Keys.Escape);
            ui.Step(LongHold);

            Assert.IsFalse(options.IsOpen);
            Assert.IsTrue(pause.IsOpen, "the press that closed the options is not one for the page below");

            ui.LetGo();
            if (gamePad)
                ui.Hold(Buttons.B);
            else
                ui.Hold(Keys.Escape);
            Assert.IsFalse(pause.IsOpen, "the next press is");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Closing_a_page_with_its_button_does_not_open_it_again(bool gamePad)
        {
            var open = new Button { Text = "Options", Width = 100, Height = 40 };
            using var ui = new Ui(open);
            ModalScreen? options = null;
            var opened = 0;
            open.Click += (_, _) =>
            {
                opened++;
                var close = new Button { Text = "Back" };
                close.Click += (_, _) => options!.Close();
                options = ui.Open(close);
                close.Focus();
            };
            ui.Click(open);
            Assert.IsTrue(options!.IsOpen);

            void Activate()
            {
                if (gamePad)
                    ui.Hold(Buttons.A);
                else
                    ui.Hold(Keys.Enter);
            }

            Activate();
            ui.Step(LongHold);

            Assert.IsFalse(options.IsOpen);
            Assert.AreSame(open, ui.Engine.FocusedControl, "the focus is back on the button that opened the page");
            Assert.AreEqual(1, opened, "the press that closed the page does not click it");

            ui.LetGo();
            Activate();
            Assert.AreEqual(2, opened);
        }

        [TestMethod]
        public void A_page_opened_by_a_key_is_not_closed_by_the_same_key()
        {
            using var ui = new Ui();
            ModalScreen? pause = null;
            var opened = 0;
            ui.Page.KeyDown += (_, args) =>
            {
                if (args.Key != Keys.Escape)
                    return;
                args.Handled = true;
                opened++;
                pause = ui.Open(new Button { Text = "Resume" });
            };

            ui.Hold(Keys.Escape);
            ui.Step(LongHold);
            Assert.IsTrue(pause!.IsOpen);
            Assert.AreEqual(1, opened, "it stays open, instead of closing and opening again and again");

            ui.LetGo();
            ui.Hold(Keys.Escape);
            Assert.IsFalse(pause.IsOpen);
            ui.Step(LongHold);
            Assert.AreSame(ui.Page, ui.Engine.ActiveScreen, "nor does the key that closed it open it again");
            Assert.AreEqual(1, opened);
        }

        [TestMethod]
        public void A_key_held_across_a_navigation_never_reaches_the_new_screen()
        {
            using var ui = new Ui();
            var next = new Page(ui.Input);
            ui.Hold(Keys.W);
            ui.Engine.NavigateToScreen(next);
            ui.Step(LongHold);
            Assert.AreEqual(0, next.Log.Count, "no press and no repeat");

            ui.Hold(Keys.D, Keys.W);
            ui.Hold(Keys.D);
            ui.Hold(Keys.D, Keys.W);
            ui.LetGo();

            CollectionAssert.AreEqual(new[] { "D", "W", "up D", "up W" }, next.Log, "a release only for keys pressed here");
        }

        [TestMethod]
        public void A_modifier_held_across_a_navigation_still_modifies()
        {
            using var ui = new Ui();
            var next = new Page(ui.Input);
            ui.Hold(Keys.LeftShift);
            ui.Engine.NavigateToScreen(next);
            ui.Step();

            ui.Hold(Keys.LeftShift, Keys.D);

            CollectionAssert.AreEqual(new[] { "Shift+D" }, next.Log);
        }

        [TestMethod]
        public void A_key_let_go_while_the_screen_was_covered_goes_up_there_when_it_comes_back()
        {
            using var ui = new Ui();
            ui.Hold(Keys.W);
            var page = ui.Open(new Button { Text = "Resume" });
            ui.Step(LongHold);
            ui.LetGo();
            page.Close();
            ui.Step(LongHold);

            CollectionAssert.AreEqual(new[] { "W", "up W" }, ui.Page.Log);
        }

        [TestMethod]
        public void A_key_held_while_an_overlay_came_and_went_stays_down_without_repeating()
        {
            using var ui = new Ui();
            ui.Hold(Keys.W);
            var page = ui.Open(new Button { Text = "Resume" });
            ui.Step(LongHold);
            page.Close();
            ui.Step(LongHold);
            ui.LetGo();

            CollectionAssert.AreEqual(new[] { "W", "up W" }, ui.Page.Log);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        public void A_direction_held_across_a_navigation_does_not_move_the_focus(int device)
        {
            using var ui = new Ui();
            var first = new Button { Text = "First" };
            var second = new Button { Text = "Second" };
            var third = new Button { Text = "Third" };
            var list = new StackPanel();
            list.AddChild(first);
            list.AddChild(second);
            list.AddChild(third);

            void Down()
            {
                if (device == 0)
                    ui.Hold(Keys.Down);
                else if (device == 1)
                    ui.Hold(Buttons.DPadDown);
                else
                    ui.Hold(0, new Vector2(0, -1));
            }

            Down();
            ui.Open(list);
            first.Focus();
            ui.Step(LongHold);
            Assert.AreSame(first, ui.Engine.FocusedControl);

            ui.LetGo();
            Down();
            Assert.AreSame(second, ui.Engine.FocusedControl);
            ui.Step(LongHold);
            Assert.AreSame(third, ui.Engine.FocusedControl, "pressed here, it repeats as always");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void The_wheel_turned_on_another_screen_does_not_scroll_this_one(bool comingBack)
        {
            var list = new ScrollViewer { Content = new Border { Height = 2000 } };
            using var ui = new Ui(comingBack ? list : null);
            ui.Input.SetPointer(new PointF(200, 150));
            ui.Step(2);
            if (comingBack)
            {
                var page = ui.Open(new Button { Text = "Resume" });
                ui.Step(2);
                ui.Input.SetScrollWheelValue(-600);
                ui.Step(2);
                page.Close();
            }
            else
            {
                ui.Input.SetScrollWheelValue(-600);
                ui.Step(2);
                ui.Engine.NavigateToScreen(new Page(ui.Input) { Content = list });
            }
            ui.Step(LongHold);
            Assert.AreEqual(0, list.Offset.Y, 0.01f);

            ui.Input.SetScrollWheelValue(-720);
            ui.Step(LongHold);
            Assert.AreNotEqual(0, list.Offset.Y, 0.01f, "turned here, it scrolls");
        }

        private static StackPanel Menu(out Button[] entries)
        {
            entries = new[] { new Button(), new Button(), new Button() };
            var menu = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            foreach (var entry in entries)
            {
                entry.Height = 40;
                menu.AddChild(entry);
            }
            return menu;
        }

        private static readonly PointF OverSecondEntry = new PointF(20, 60);

        [TestMethod]
        public void A_page_opening_under_a_resting_pointer_keeps_the_focus_set_by_code()
        {
            using var ui = new Ui();
            ui.Input.SetPointer(OverSecondEntry);
            ui.Step(2);

            ui.Engine.NavigateToScreen(new Page(ui.Input) { Content = Menu(out var entries), FocusFollowsPointer = true });
            entries[0].Focus();
            ui.Step(LongHold);
            Assert.AreSame(entries[0], ui.Engine.FocusedControl);

            ui.Input.SetPointer(OverSecondEntry + new PointF(1, 0));
            ui.Step();
            Assert.AreSame(entries[1], ui.Engine.FocusedControl, "a pointer that moves selects");
        }

        [TestMethod]
        public void A_page_coming_back_keeps_its_focus_although_the_pointer_moved_meanwhile()
        {
            using var ui = new Ui(Menu(out var entries));
            ui.Page.FocusFollowsPointer = true;
            entries[0].Focus();
            var page = ui.Open(new Button { Text = "Resume" });
            ui.Step(2);
            ui.Input.SetPointer(OverSecondEntry);
            ui.Step(2);

            page.Close();
            ui.Step(LongHold);

            Assert.AreSame(entries[0], ui.Engine.FocusedControl);
        }

        [TestMethod]
        public void Another_screen_does_not_make_the_mouse_the_last_used_device()
        {
            using var ui = new Ui();
            ui.Input.SetPointer(OverSecondEntry);
            ui.Input.SetScrollWheelValue(-600);
            ui.Step();
            ui.Hold(Buttons.A);
            ui.LetGo();
            Assert.AreEqual(UiInputDevice.GamePad, ui.Engine.LastInputDevice);

            ui.Engine.NavigateToScreen(new Page(ui.Input));
            ui.Step(2);

            Assert.AreEqual(UiInputDevice.GamePad, ui.Engine.LastInputDevice);
        }

        [TestMethod]
        public void A_page_opened_by_a_tap_does_not_hover_where_the_finger_was()
        {
            using var ui = new Ui(Menu(out var entries));
            Button[]? next = null;
            entries[1].Click += (_, _) => ui.Engine.NavigateToScreen(new Page(ui.Input) { Content = Menu(out next) });

            ui.Tap(entries[1]);
            ui.Step(LongHold);

            Assert.IsFalse(next![1].IsMouseHovering, "the lifted finger is no mouse");
            Assert.AreEqual(UiInputDevice.Touch, ui.Engine.LastInputDevice);
        }
    }
}
