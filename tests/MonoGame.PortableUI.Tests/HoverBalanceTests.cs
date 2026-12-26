using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input.Touch;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Input;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>Every MouseEnter is followed by exactly one MouseLeave, whatever ends the hover.</summary>
    [TestClass]
    [DoNotParallelize]
    public class HoverBalanceTests
    {
        private const float Inset = 20;
        private static readonly PointF OnButton = new PointF(60, 40);
        private static readonly PointF Elsewhere = new PointF(300, 250);

        private sealed class TestScreen : Screen
        {
        }

        private sealed class Stage : IDisposable
        {
            private readonly Game _game = new Game();

            public Stage(Control content, float inset = Inset)
            {
                content.Margin = new Thickness(inset);
                ScreenSystem.TotalTime = TimeSpan.Zero;
                Engine = ScreenEngine.Initialize(_game, new ScreenEngineOptions { AddComponentToGame = false });
                Engine.SetScreenSize(400, 300);
                Input.SetPointer(Elsewhere);
                Screen = new TestScreen { Content = content, InputSource = Input };
                Engine.NavigateToScreen(Screen);
                Tick();
            }

            public ScreenEngine Engine { get; }

            public Screen Screen { get; }

            public VirtualInputSource Input { get; } = new VirtualInputSource();

            public void Tick(int count = 1)
            {
                for (var i = 0; i < count; i++)
                {
                    ScreenSystem.TotalTime += TimeSpan.FromMilliseconds(16);
                    Engine.Update(new GameTime(ScreenSystem.TotalTime, TimeSpan.FromMilliseconds(16)));
                }
            }

            public void Point(PointF position, bool leftDown = false)
            {
                Input.SetPointer(position, leftDown);
                Tick();
            }

            public void Click(PointF position)
            {
                Point(position);
                Point(position, leftDown: true);
                Point(position);
            }

            public void Dispose() => _game.Dispose();
        }

        private sealed class Counter
        {
            private readonly Control _control;
            private int _enters;
            private int _leaves;

            public Counter(Control control)
            {
                _control = control;
                control.MouseEnter += (_, _) => _enters++;
                control.MouseLeave += (_, _) => _leaves++;
            }

            public void Is(int enters, int leaves, string when)
            {
                Assert.AreEqual((enters, leaves), (_enters, _leaves), $"(enters, leaves) {when}");
                Assert.AreEqual(enters > leaves, _control.IsMouseHovering, $"hovering {when}");
            }
        }

        private static Button CreateButton() => new Button
        {
            Width = 80,
            Height = 40,
            Text = "Up",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };

        private static StackPanel CreatePanel(params Control[] children)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            foreach (var child in children)
                panel.AddChild(child);
            return panel;
        }

        [TestMethod]
        public void A_button_that_disables_itself_when_clicked_is_left_once()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            button.Click += (_, _) => button.IsEnabled = false;
            using var stage = new Stage(button);

            stage.Click(OnButton);
            stage.Tick();
            hover.Is(1, 1, "after the click disabled it");

            stage.Point(new PointF(65, 42));
            stage.Point(Elsewhere);
            hover.Is(1, 1, "after the pointer went away");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void The_tooltip_of_a_button_taken_out_of_the_tree_closes(bool isWholeContent)
        {
            var button = CreateButton();
            button.ToolTip = "Up one floor";
            var panel = CreatePanel(button);
            using var stage = new Stage(panel);
            stage.Point(OnButton);
            stage.Tick(100);
            Assert.IsTrue(stage.Screen.IsToolTipVisibleFor(button), "shown while the pointer rests");

            if (isWholeContent)
                stage.Screen.Content = null;
            else
                panel.Children.Remove(button);
            stage.Tick();
            Assert.IsFalse(stage.Screen.IsToolTipVisibleFor(button), "closed with its button");
        }

        [TestMethod]
        public void A_covered_screen_does_not_keep_a_tooltip_that_was_fading_out()
        {
            var button = CreateButton();
            button.ToolTip = "Up one floor";
            using var stage = new Stage(CreatePanel(button));
            stage.Point(OnButton);
            stage.Tick(100);
            Assert.IsTrue(stage.Screen.IsPopupDrawn, "shown while the pointer rests");

            stage.Engine.PushOverlay(new TestScreen { Content = new Grid(), InputSource = stage.Input });
            Assert.IsFalse(stage.Screen.IsPopupDrawn, "the screen is frozen from here on");
            stage.Tick();

            stage.Engine.NavigateBack(null);
            stage.Tick(100);
            Assert.IsTrue(stage.Screen.IsToolTipVisibleFor(button), "back under the pointer it shows again");
        }

        [TestMethod]
        public void A_covered_screen_does_not_keep_a_menu_that_was_closing()
        {
            var button = CreateButton();
            using var stage = new Stage(CreatePanel(button));
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem("Delete", null));
            var closed = 0;
            menu.Closed += (_, _) => closed++;
            stage.Screen.CreateContextMenu(OnButton, menu, false);
            stage.Tick(30);
            Assert.IsTrue(stage.Screen.IsPopupDrawn, "open");

            stage.Screen.ClearFlyOut();
            stage.Engine.PushOverlay(new TestScreen { Content = new Grid(), InputSource = stage.Input });
            Assert.IsFalse(stage.Screen.IsPopupDrawn, "the screen is frozen from here on");
            stage.Tick(30);
            Assert.AreEqual(1, closed);
        }

        [TestMethod]
        public void A_button_enabled_again_under_a_resting_pointer_is_entered_once()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(button);
            stage.Point(OnButton);

            button.IsEnabled = false;
            stage.Tick();
            hover.Is(1, 1, "disabled");
            button.IsEnabled = true;
            stage.Tick(3);
            hover.Is(2, 1, "enabled again");

            stage.Point(Elsewhere);
            hover.Is(2, 2, "after the pointer went away");
        }

        [TestMethod]
        public void A_button_enabled_again_is_not_left_a_second_time()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(button);
            stage.Point(OnButton);

            button.IsEnabled = false;
            stage.Tick();
            button.IsEnabled = true;
            stage.Point(Elsewhere);

            hover.Is(1, 1, "the pointer left before it could enter again");
        }

        [TestMethod]
        public void Disabling_or_hiding_a_parent_leaves_the_control_under_the_pointer()
        {
            var changes = new Dictionary<string, (Action<Control> Off, Action<Control> On)>
            {
                ["IsEnabled"] = (c => c.IsEnabled = false, c => c.IsEnabled = true),
                ["IsVisible"] = (c => c.IsVisible = false, c => c.IsVisible = true),
                ["IsGone"] = (c => c.IsGone = true, c => c.IsGone = false),
                ["IsHitTestVisible"] = (c => c.IsHitTestVisible = false, c => c.IsHitTestVisible = true)
            };
            foreach (var (name, change) in changes)
            {
                foreach (var self in new[] { true, false })
                {
                    var button = CreateButton();
                    var panel = CreatePanel(button);
                    var hover = new Counter(button);
                    using var stage = new Stage(panel);
                    var changed = self ? (Control)button : panel;
                    var what = $"{name} of the {(self ? "control" : "parent")}";

                    stage.Point(OnButton);
                    hover.Is(1, 0, $"before {what} changed");
                    change.Off(changed);
                    stage.Tick();
                    hover.Is(1, 1, $"after {what} changed");
                    change.On(changed);
                    stage.Tick(2);
                    hover.Is(2, 1, $"after {what} changed back under a resting pointer");

                    change.Off(changed);
                    stage.Point(Elsewhere);
                    change.On(changed);
                    stage.Tick(2);
                    hover.Is(2, 2, $"after the pointer went away while {what} was changed");
                }
            }
        }

        [TestMethod]
        public void A_change_that_is_taken_back_in_the_same_frame_raises_nothing()
        {
            var button = CreateButton();
            var panel = CreatePanel(button);
            var hover = new Counter(button);
            using var stage = new Stage(panel);
            stage.Point(OnButton);

            panel.IsGone = true;
            panel.IsGone = false;
            button.IsVisible = false;
            button.IsVisible = true;
            stage.Tick(2);

            hover.Is(1, 0, "after the page was hidden and shown at once");
        }

        [TestMethod]
        public void A_control_taken_out_of_the_tree_is_left()
        {
            var ways = new Dictionary<string, Action<Stage, StackPanel, Button>>
            {
                ["Remove"] = (_, panel, button) => panel.Children.Remove(button),
                ["RemoveAt"] = (_, panel, _) => panel.Children.RemoveAt(0),
                ["Clear"] = (_, panel, _) => panel.Children.Clear(),
                ["replace"] = (_, panel, _) => panel.Children[0] = new Border { Width = 10, Height = 10 },
                ["Screen.Content"] = (stage, _, _) => stage.Screen.Content = new Border()
            };
            foreach (var (name, remove) in ways)
            {
                var button = CreateButton();
                var panel = CreatePanel(button);
                var hover = new Counter(button);
                using var stage = new Stage(panel);
                stage.Point(OnButton);

                remove(stage, panel, button);
                stage.Tick();
                hover.Is(1, 1, $"after {name}");
                stage.Point(Elsewhere);
                hover.Is(1, 1, $"after {name} and a move");
            }
        }

        [TestMethod]
        public void A_control_moved_to_another_parent_under_the_pointer_stays_hovered()
        {
            var button = CreateButton();
            var from = CreatePanel(button);
            var to = CreatePanel();
            var root = new Grid();
            root.AddChild(from);
            root.AddChild(to);
            var hover = new Counter(button);
            using var stage = new Stage(root);
            stage.Point(OnButton);

            from.Children.Remove(button);
            to.AddChild(button);
            stage.Tick(2);
            hover.Is(1, 0, "after it changed its parent");
            stage.Point(Elsewhere);
            hover.Is(1, 1, "after the pointer went away");
        }

        [TestMethod]
        public void A_handler_may_change_the_children_when_a_control_is_removed()
        {
            var button = CreateButton();
            var card = new Border { Width = 80, Height = 20 };
            var last = new Border { Width = 80, Height = 20 };
            var panel = CreatePanel(card, button, last);
            button.MouseEnter += (_, _) => card.IsVisible = true;
            button.MouseLeave += (_, _) => panel.Children.Remove(card);
            using var stage = new Stage(panel);
            stage.Point(new PointF(60, 60));
            Assert.IsTrue(button.IsMouseHovering);

            panel.Children.RemoveAt(1);
            stage.Tick();

            CollectionAssert.AreEqual(new Control[] { last }, panel.Children.ToArray(), "the removed button and what its handler removed");
        }

        [TestMethod]
        public void Navigating_away_leaves_what_was_hovered()
        {
            foreach (var overlay in new[] { true, false })
            {
                var button = CreateButton();
                var panel = CreatePanel(button);
                var hover = new Counter(button);
                var outer = new Counter(panel);
                using var stage = new Stage(panel);
                stage.Point(OnButton);
                hover.Is(1, 0, "before");

                var next = new TestScreen { Content = new Border(), InputSource = stage.Input };
                if (overlay)
                    stage.Engine.PushOverlay(next);
                else
                    stage.Engine.NavigateToScreen(next);
                hover.Is(1, 1, $"covered, overlay {overlay}");
                outer.Is(1, 1, $"covered, overlay {overlay}");
                stage.Tick();

                stage.Point(Elsewhere);
                stage.Engine.NavigateBack();
                stage.Tick(2);
                hover.Is(1, 1, $"back with the pointer elsewhere, overlay {overlay}");
            }
        }

        [TestMethod]
        public void A_drag_that_ends_elsewhere_leaves_the_source_and_its_parents()
        {
            var button = CreateButton();
            var panel = CreatePanel(button);
            var hover = new Counter(button);
            var outer = new Counter(panel);
            using var stage = new Stage(panel);
            stage.Point(OnButton);
            stage.Point(OnButton, leftDown: true);
            button.BeginDrag("payload", DragDropEffects.Move);
            stage.Point(new PointF(200, 200), leftDown: true);
            stage.Point(Elsewhere, leftDown: true);
            stage.Point(Elsewhere);
            stage.Tick();

            hover.Is(1, 1, "source, after the drop");
            outer.Is(1, 1, "parent, after the drop");
        }

        [TestMethod]
        public void A_drag_that_ends_where_it_began_hovers_the_source_again()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(button);
            stage.Point(OnButton);
            stage.Point(OnButton, leftDown: true);
            button.BeginDrag("payload", DragDropEffects.Move);
            stage.Point(Elsewhere, leftDown: true);
            stage.Point(OnButton, leftDown: true);
            stage.Point(OnButton);
            stage.Tick();

            hover.Is(2, 1, "after the drop on itself");
        }

        [TestMethod]
        public void A_captured_pointer_released_elsewhere_leaves_the_control()
        {
            var slider = new Slider
            {
                Width = 100,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            var hover = new Counter(slider);
            using var stage = new Stage(slider);
            stage.Point(OnButton);
            stage.Point(OnButton, leftDown: true);
            stage.Point(new PointF(110, 170), leftDown: true);
            stage.Point(Elsewhere, leftDown: true);
            stage.Point(Elsewhere);
            stage.Tick();

            hover.Is(1, 1, "after the release outside");
        }

        [TestMethod]
        public void A_control_that_a_layout_moved_away_is_left_with_the_next_move()
        {
            var button = CreateButton();
            var panel = CreatePanel(button);
            var hover = new Counter(button);
            using var stage = new Stage(panel);
            stage.Point(OnButton);

            panel.Children.Insert(0, new Border { Width = 80, Height = 100 });
            stage.Tick();
            stage.Point(new PointF(62, 42));

            hover.Is(1, 1, "after something was inserted above it");
        }

        [TestMethod]
        public void A_row_cut_off_by_the_edge_of_its_list_is_left_with_the_list()
        {
            var rows = new List<Counter>();
            var stack = new StackPanel();
            for (var i = 0; i < 10; i++)
            {
                var row = new Button { Height = 40, Text = $"Row {i}" };
                rows.Add(new Counter(row));
                stack.AddChild(row);
            }
            var viewer = new ScrollViewer
            {
                Width = 200,
                Height = 100,
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            using var stage = new Stage(viewer);
            stage.Point(new PointF(60, 115));
            rows[2].Is(1, 0, "the third row is half visible");

            stage.Point(new PointF(60, 130));
            rows[2].Is(1, 1, "below the list, still inside the row's own box");
            stage.Point(new PointF(60, 220));
            rows[2].Is(1, 1, "far below the list");
        }

        [TestMethod]
        public void A_handler_that_marks_a_move_as_handled_does_not_swallow_the_leave()
        {
            var first = CreateButton();
            var second = CreateButton();
            var panel = CreatePanel(first, second);
            var hover = new Counter(first);
            second.MouseEnter += (_, args) => args.Handled = true;
            second.MouseMove += (_, args) => args.Handled = true;
            using var stage = new Stage(panel);
            stage.Point(OnButton);
            stage.Point(new PointF(60, 80));
            stage.Point(new PointF(62, 82));

            hover.Is(1, 1, "after the pointer went on to the next button");
        }

        [TestMethod]
        public void A_hovered_control_in_a_closed_popup_is_left()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(new Border());
            stage.Screen.ShowFlyOut(new PointF(100, 100), button, removeOnRelease: false);
            stage.Tick(40);
            stage.Point(new PointF(button.ClippingRect.Left + 20, button.ClippingRect.Top + 20));
            hover.Is(1, 0, "in the popup");

            stage.Screen.ClearFlyOut();
            stage.Tick(60);

            hover.Is(1, 1, "after the popup closed");
        }

        [TestMethod]
        public void Rows_and_what_they_contain_are_left_when_they_scroll_away()
        {
            var enters = 0;
            var leaves = 0;
            var list = new ListBox
            {
                Width = 200,
                Height = 150,
                ItemHeight = 30,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                ItemTemplate = item =>
                {
                    var label = new Border { Width = 150, Height = 24, Content = new TextBlock { Text = item.ToString()! } };
                    label.MouseEnter += (_, _) => enters++;
                    label.MouseLeave += (_, _) => leaves++;
                    return label;
                }
            };
            for (var i = 0; i < 60; i++)
                list.Items.Add($"Row {i}");
            using var stage = new Stage(list);
            stage.Point(new PointF(70, 65));
            Assert.AreEqual(1, enters - leaves, "one row is hovered");

            for (var wheel = 1; wheel <= 12; wheel++)
            {
                stage.Input.SetScrollWheelValue(-120 * wheel);
                stage.Tick(7);
                Assert.IsTrue(enters - leaves is 0 or 1, $"at most one row is hovered while scrolling, was {enters - leaves}");
            }
            stage.Tick(60);
            Assert.AreEqual(1, enters - leaves, "one row is hovered after scrolling");
            Assert.IsTrue(enters > 2, "others were hovered in between");

            stage.Point(Elsewhere);
            Assert.AreEqual(0, enters - leaves, "none after the pointer went away");
        }

        [TestMethod]
        public void Scrolling_does_not_enter_what_takes_no_input()
        {
            var button = new Button { Height = 40, Text = "Disabled", IsEnabled = false };
            var hover = new Counter(button);
            var stack = new StackPanel();
            stack.AddChild(new Border { Height = 100 });
            stack.AddChild(button);
            stack.AddChild(new Border { Height = 400 });
            var viewer = new ScrollViewer
            {
                Width = 200,
                Height = 100,
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            using var stage = new Stage(viewer);
            stage.Point(new PointF(60, 70));

            stage.Input.SetScrollWheelValue(-240);
            stage.Tick(60);

            Assert.IsTrue(button.ClippingRect.Contains(new PointF(60, 70)), $"scrolled under the pointer, was {button.ClippingRect}");
            hover.Is(0, 0, "a disabled button");
        }

        private static ScrollViewer CreateLongList() => new ScrollViewer
        {
            Width = 200,
            Height = 100,
            Content = new Border { Height = 600 },
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };

        [TestMethod]
        public void A_list_entered_over_its_scroll_bar_is_entered_once()
        {
            var viewer = CreateLongList();
            var hover = new Counter(viewer);
            using var stage = new Stage(viewer);
            var thumb = new PointF(Inset + 200 - 2, Inset + 5);

            stage.Point(thumb);
            hover.Is(1, 0, "over the thumb");
            Assert.AreSame(viewer.ScrollBarHoverBrush ?? viewer.ScrollBarBrush, viewer.CurrentScrollBarBrush, "the thumb lights up");
            stage.Point(Elsewhere);
            hover.Is(1, 1, "after the pointer went away");
            Assert.AreSame(viewer.ScrollBarBrush, viewer.CurrentScrollBarBrush);
        }

        [TestMethod]
        public void A_finger_passing_the_scroll_bar_does_not_light_it_up()
        {
            var viewer = CreateLongList();
            viewer.ScrollBarHoverBrush = new Media.SolidColorBrush(Color.Red);
            using var stage = new Stage(viewer);
            void Finger(TouchLocationState state, PointF position)
            {
                stage.Input.SetPointer(position);
                stage.Input.SetTouches(new TouchCollection(new[] { new TouchLocation(1, state, new Vector2(position.X, position.Y)) }));
                stage.Tick();
            }
            var overThumb = new PointF(Inset + 200 - 2, Inset + 20);

            Finger(TouchLocationState.Pressed, new PointF(190, 110));
            Finger(TouchLocationState.Moved, new PointF(205, 70));
            Finger(TouchLocationState.Moved, overThumb);
            Assert.IsTrue(viewer.Offset.Y > 0, "the finger pans the content");
            Assert.AreSame(viewer.ScrollBarBrush, viewer.CurrentScrollBarBrush, "while the finger passes the thumb");
            Finger(TouchLocationState.Released, overThumb);
            stage.Input.SetTouches(new TouchCollection(Array.Empty<TouchLocation>()));
            stage.Tick(5);

            Assert.AreSame(viewer.ScrollBarBrush, viewer.CurrentScrollBarBrush, "after the finger lifted");
        }

        private sealed class Callout : Adorner
        {
        }

        [TestMethod]
        public void An_adorner_gives_the_hover_back_after_the_press()
        {
            var below = CreateButton();
            var above = CreateButton();
            above.Margin = new Thickness(Inset);
            var belowHover = new Counter(below);
            var aboveHover = new Counter(above);
            using var stage = new Stage(below);
            stage.Point(OnButton);
            belowHover.Is(1, 0, "before");
            stage.Screen.Adorners.Add(new Callout { Content = above });
            stage.Tick();

            stage.Point(OnButton, leftDown: true);
            stage.Point(new PointF(62, 42), leftDown: true);
            aboveHover.Is(1, 0, "while the adorner has the pointer");
            stage.Point(new PointF(62, 42));
            stage.Tick(2);

            aboveHover.Is(1, 1, "after the release");
            belowHover.Is(1, 0, "the page, under the pointer all the time");
        }

        [TestMethod]
        public void A_control_in_the_corner_of_a_new_screen_is_not_left_before_it_was_entered()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(button, inset: 0);

            hover.Is(0, 0, "the pointer was never there");
        }

        [TestMethod]
        public void A_finger_raises_no_leave_without_an_enter()
        {
            var button = CreateButton();
            var hover = new Counter(button);
            using var stage = new Stage(button);
            void Finger(TouchLocationState state, PointF position)
            {
                stage.Input.SetPointer(position);
                stage.Input.SetTouches(new TouchCollection(new[] { new TouchLocation(1, state, new Vector2(position.X, position.Y)) }));
                stage.Tick();
            }

            Finger(TouchLocationState.Pressed, OnButton);
            Finger(TouchLocationState.Moved, new PointF(65, 45));
            Finger(TouchLocationState.Moved, new PointF(200, 200));
            Finger(TouchLocationState.Released, new PointF(200, 200));

            hover.Is(0, 0, "after a finger went over it");
        }

        [TestMethod]
        public void Resetting_the_inputs_leaves_a_hovered_control_and_no_other()
        {
            var button = CreateButton();
            var other = CreateButton();
            var hover = new Counter(button);
            var untouched = new Counter(other);
            PointF? position = null;
            button.MouseLeave += (_, args) => position = args.Position;
            using var stage = new Stage(CreatePanel(button, other));
            stage.Point(OnButton);

            button.ResetInputs();
            button.ResetInputs();
            other.ResetInputs();

            hover.Is(1, 1, "after ResetInputs");
            untouched.Is(0, 0, "never hovered");
            Assert.AreEqual(OnButton, position, "the handler hears where the pointer is");
        }
    }
}
