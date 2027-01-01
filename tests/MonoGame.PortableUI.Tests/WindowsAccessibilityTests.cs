using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Accessibility;
using MonoGame.PortableUI.Accessibility.Windows;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>The UI Automation side of the accessibility tree, without a window: the providers are called directly.</summary>
    [TestClass]
    public class WindowsAccessibilityTests
    {
        private const int ElementNotEnabled = unchecked((int)0x80040200);
        private const int ElementNotAvailable = unchecked((int)0x80040201);

        private sealed class TestScreen : Screen
        {
        }

        [TestInitialize]
        public void Reset() { FallbackEngine.Reset(); }

        private sealed class Fixture
        {
            public Fixture(Game game, Control content, float layoutScale = 1)
            {
                Engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
                Engine.SetScreenSize(400, 600);
                if (layoutScale != 1)
                    Engine.SetNativeRenderScale(layoutScale);
                Screen = new TestScreen { Content = content };
                Engine.NavigateToScreen(Screen);
                // A window at 100,50 whose screen shows twice as many pixels as its process sees.
                Tree = new UiaTree(Engine, () => new WindowPlacement(100, 50, 800, 1200, 2, 2), () => 0);
                Update();
            }

            public ScreenEngine Engine { get; }
            public TestScreen Screen { get; }
            public UiaTree Tree { get; }

            public void Update()
            {
                Engine.Update(new GameTime());
                Tree.Publish(AccessibilityTree.Build(Screen));
            }

            public AccessibilityNode Node(string label) => Tree.Current.Nodes.First(n => n.Label == label);

            public UiaNode this[string label] => Tree.Provider(Node(label));
        }

        private static object? Read(IRawElementProviderSimple provider, int property)
        {
            var value = provider.GetPropertyValue(property);
            try
            {
                return value.ToObject();
            }
            finally
            {
                value.Free();
            }
        }

        private static int ErrorOf(Action action) => Assert.ThrowsExactly<COMException>(action).HResult;

        private static void RequireWindows()
        {
            if (!OperatingSystem.IsWindows())
                Assert.Inconclusive("Needs Windows.");
        }

        [TestMethod]
        public void Roles_map_to_control_types_and_patterns()
        {
            using var game = new Game();
            var heading = new TextBlock { Text = "Options", IsHeading = true };
            heading.Accessibility.HeadingLevel = 2;
            var link = new Button { Text = "Manual" };
            link.Accessibility.Role = AccessibilityRole.Link;
            var sound = new ToggleSwitch();
            sound.Accessibility.Label = "Sound";
            var list = new ListBox { Height = 100, ToolTip = "Saves" };
            list.Items.Add("Slot 1");
            var map = new ComboBox { ToolTip = "Map" };
            map.Items.Add("Valley");
            map.SelectedIndex = 0;
            var f = new Fixture(game, new StackPanel
            {
                Children =
                {
                    heading, new TextBlock { Text = "Hello" }, new Button { Text = "Play" }, link, sound, new CheckBox { Text = "Hints" },
                    new ToggleButton { Text = "Bold" }, new RadioButton { Text = "Easy" }, new Slider { ToolTip = "Volume" },
                    new ProgressBar { ToolTip = "Loading" }, new TextBox { HintText = "Name" }, map, list
                }
            });

            var patterns = new Dictionary<int, string>
            {
                [Uia.InvokePattern] = "invoke", [Uia.TogglePattern] = "toggle", [Uia.SelectionItemPattern] = "select", [Uia.RangeValuePattern] = "range",
                [Uia.ValuePattern] = "value", [Uia.ExpandCollapsePattern] = "expand", [Uia.ScrollItemPattern] = "scroll"
            };
            CollectionAssert.AreEqual(new[]
            {
                "Options 50020 ", "Hello 50020 ", "Play 50000 invoke", "Manual 50005 invoke", "Sound 50000 toggle", "Hints 50002 toggle", "Bold 50000 toggle",
                "Easy 50013 select", "Volume 50015 range,value", "Loading 50012 range,value", "Name 50004 value", "Map 50003 value,expand", "Saves 50008 ",
                "Slot 1 50007 invoke,select,scroll"
            }, f.Tree.Current.Nodes.Select(n => $"{n.Label} {UiaMapping.ControlType(n.Role)} "
                + string.Join(",", patterns.Where(p => UiaMapping.Supports(n, p.Key)).Select(p => p.Value))).ToArray());

            Assert.AreEqual(80052, Read(f["Options"], Uia.HeadingLevelProperty));
            Assert.AreEqual(80050, Read(f["Hello"], Uia.HeadingLevelProperty));
        }

        [TestMethod]
        public void Properties_follow_the_node()
        {
            using var game = new Game();
            var play = new Button { Text = "Play" };
            play.Accessibility.Hint = "Starts a round";
            var score = new TextBlock { Text = "Score 0" };
            score.Accessibility.IsLiveRegion = true;
            var f = new Fixture(game, new StackPanel
            {
                Children = { play, new Button { Text = "Locked", IsEnabled = false }, new TextBox { HintText = "Code", PasswordChar = '*', Text = "abc" }, score }
            });

            Assert.AreEqual("Play", Read(f["Play"], Uia.NameProperty));
            Assert.AreEqual("Starts a round", Read(f["Play"], Uia.HelpTextProperty));
            Assert.AreEqual("PortableUI", Read(f["Play"], Uia.FrameworkIdProperty));
            Assert.AreEqual(f.Node("Play").Id.ToString(), Read(f["Play"], Uia.AutomationIdProperty));
            Assert.AreEqual(true, Read(f["Play"], Uia.IsEnabledProperty));
            Assert.AreEqual(true, Read(f["Play"], Uia.IsKeyboardFocusableProperty));
            Assert.AreEqual(false, Read(f["Locked"], Uia.IsEnabledProperty));
            Assert.AreEqual(false, Read(f["Locked"], Uia.IsKeyboardFocusableProperty));
            Assert.AreEqual(true, Read(f["Code"], Uia.IsPasswordProperty));
            Assert.AreEqual("•••", ((IValueProvider)f["Code"]).GetValue(), "the text itself stays secret");
            Assert.AreEqual(1, Read(f["Score 0"], Uia.LiveSettingProperty));
            Assert.AreEqual(0, Read(f["Play"], Uia.LiveSettingProperty));
            Assert.IsNull(Read(f["Play"], 30001), "what the bridge does not know is left to UI Automation");

            play.Focus();
            f.Update();
            Assert.AreEqual(false, Read(f["Play"], Uia.HasKeyboardFocusProperty), "the focus is in another window");
            f.Tree.WindowHasFocus = true;
            Assert.AreEqual(true, Read(f["Play"], Uia.HasKeyboardFocusProperty));
            Assert.AreSame(f["Play"], f.Tree.Root.GetFocus());
        }

        [TestMethod]
        public void The_focus_of_a_list_is_its_selected_row()
        {
            using var game = new Game();
            var list = new ListBox { Height = 200, ToolTip = "Saves", SelectedIndex = -1 };
            list.Items.Add("Slot 1");
            list.Items.Add("Slot 2");
            var f = new Fixture(game, new StackPanel { Children = { list } });
            f.Tree.WindowHasFocus = true;

            list.Focus();
            f.Update();
            Assert.AreSame(f["Saves"], f.Tree.Root.GetFocus());
            list.SelectedIndex = 1;
            f.Update();
            Assert.AreSame(f["Slot 2"], f.Tree.Root.GetFocus());
            Assert.AreEqual(true, Read(f["Slot 2"], Uia.HasKeyboardFocusProperty));
            Assert.AreEqual(false, Read(f["Saves"], Uia.HasKeyboardFocusProperty));
        }

        [TestMethod]
        public void A_list_opened_by_a_reader_takes_the_focus()
        {
            using var game = new Game();
            var map = new ComboBox { ToolTip = "Map" };
            map.Items.Add("Valley");
            map.Items.Add("Coast");
            map.SelectedIndex = 1;
            var f = new Fixture(game, new StackPanel { Children = { map } });

            Assert.AreEqual("Coast", ((IValueProvider)f["Map"]).GetValue());
            f["Map"].SetFocus();
            f["Map"].Expand();
            f.Update();
            f.Update();
            Assert.AreSame(f["Coast"], f.Tree.Root.GetFocus());
            f["Valley"].Invoke();
            f.Update();
            f.Update();
            Assert.AreEqual(0, map.SelectedIndex);
            Assert.AreSame(f["Map"], f.Tree.Root.GetFocus());
        }

        [TestMethod]
        public void Controls_are_children_of_the_window_in_reading_order()
        {
            using var game = new Game();
            var b = new Button { Text = "B" };
            var f = new Fixture(game, new StackPanel { Children = { new Button { Text = "A" }, b, new Button { Text = "C", TabIndex = 0 } } });

            var names = new List<object?>();
            var element = f.Tree.Root.Navigate(Uia.NavigateFirstChild);
            IRawElementProviderFragment? last = null;
            for (; element != null; element = element.Navigate(Uia.NavigateNextSibling))
            {
                names.Add(Read((IRawElementProviderSimple)element, Uia.NameProperty));
                Assert.AreSame(f.Tree.Root, element.Navigate(Uia.NavigateParent));
                Assert.AreSame(f.Tree.Root, element.GetFragmentRoot());
                Assert.AreSame(last, element.Navigate(Uia.NavigatePreviousSibling));
                Assert.IsNull(element.Navigate(Uia.NavigateFirstChild));
                last = element;
            }
            CollectionAssert.AreEqual(new object[] { "C", "A", "B" }, names);
            Assert.AreSame(last, f.Tree.Root.Navigate(Uia.NavigateLastChild));
            Assert.IsNull(f.Tree.Root.Navigate(Uia.NavigateNextSibling));

            var provider = f["B"];
            f.Update();
            Assert.AreSame(provider, f["B"], "a control keeps its element");
            ((StackPanel)f.Screen.Content!).Children.Remove(b);
            f.Update();
            Assert.AreEqual(ElementNotAvailable, ErrorOf(() => provider.GetPropertyValue(Uia.NameProperty)));
            Assert.IsNull(provider.Navigate(Uia.NavigateNextSibling));
        }

        [TestMethod]
        public void Bounds_and_points_are_in_screen_pixels()
        {
            using var game = new Game();
            var play = new Button { Text = "Play", Width = 100, Height = 40, Margin = new Thickness(10, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            var f = new Fixture(game, new StackPanel { Children = { play } }, layoutScale: 1.5f);

            // Layout units times 1.5 are window pixels, and the screen has two pixels for each of those.
            var bounds = f["Play"].GetBoundingRectangle();
            Assert.AreEqual((100 + 10 * 3.0, 50 + 20 * 3.0, 300.0, 120.0), (bounds.Left, bounds.Top, bounds.Width, bounds.Height));
            Assert.AreSame(f["Play"], f.Tree.Root.ElementProviderFromPoint(131, 111));
            Assert.AreSame(f["Play"], f.Tree.Root.ElementProviderFromPoint(429, 229));
            Assert.AreSame(f.Tree.Root, f.Tree.Root.ElementProviderFromPoint(128, 111));
        }

        [TestMethod]
        public void Rows_scrolled_out_of_view_are_offscreen_and_not_hit()
        {
            using var game = new Game();
            var rows = new StackPanel();
            for (var i = 0; i < 5; i++)
                rows.Children.Add(new Button { Text = "Row " + i, Height = 50 });
            var viewer = new ScrollViewer { Height = 100, Content = rows };
            var below = new Button { Text = "Below", Height = 50 };
            var f = new Fixture(game, new StackPanel { Children = { viewer, below } });

            Assert.AreEqual(false, Read(f["Row 1"], Uia.IsOffscreenProperty));
            Assert.AreEqual(true, Read(f["Row 2"], Uia.IsOffscreenProperty));
            Assert.AreEqual(false, Read(f["Below"], Uia.IsOffscreenProperty));
            var bounds = f["Below"].GetBoundingRectangle();
            Assert.AreSame(f["Below"], f.Tree.Root.ElementProviderFromPoint(bounds.Left + 5, bounds.Top + 5), "Row 2 lies there too, but cut off");

            f["Row 4"].ScrollIntoView();
            f.Update();
            f.Update();
            Assert.AreEqual(false, Read(f["Row 4"], Uia.IsOffscreenProperty));
            Assert.AreEqual(true, Read(f["Row 0"], Uia.IsOffscreenProperty));
        }

        [TestMethod]
        public void Actions_reach_the_control_on_the_next_update()
        {
            using var game = new Game();
            var clicks = 0;
            var play = new Button { Text = "Play" };
            play.Click += (_, _) => clicks++;
            var hints = new CheckBox { Text = "Hints" };
            var easy = new RadioButton { Text = "Easy", RadioGroup = "level", IsChecked = true };
            var hard = new RadioButton { Text = "Hard", RadioGroup = "level" };
            var list = new ListBox { Height = 200, ToolTip = "Saves", SelectedIndex = -1 };
            list.Items.Add("Slot 1");
            list.Items.Add("Slot 2");
            var f = new Fixture(game, new StackPanel { Children = { play, hints, easy, hard, list } });

            f["Play"].Invoke();
            Assert.AreEqual(0, clicks, "UI Automation calls on its own threads, controls belong to the game thread");
            f.Update();
            Assert.AreEqual(1, clicks);

            f["Hints"].Toggle();
            f["Hard"].Select();
            f["Slot 2"].Select();
            f["Play"].SetFocus();
            f.Update();
            Assert.IsTrue(hints.IsChecked);
            Assert.AreEqual(1, f["Hints"].GetToggleState());
            Assert.IsTrue(hard.IsChecked);
            Assert.IsTrue(f["Hard"].GetIsSelected());
            Assert.IsFalse(f["Easy"].GetIsSelected());
            Assert.AreEqual(1, list.SelectedIndex);
            Assert.AreSame(play, f.Engine.FocusedControl);

            f["Hard"].Select();
            f.Update();
            Assert.IsTrue(hard.IsChecked, "selecting what is selected changes nothing");
        }

        [TestMethod]
        public void Sliders_and_text_fields_take_values()
        {
            using var game = new Game();
            var volume = new Slider { Minimum = 0, Maximum = 10, Value = 7, SmallChange = 2, LargeChange = 5, ToolTip = "Volume" };
            var name = new TextBox { HintText = "Name", Text = "Ada" };
            var f = new Fixture(game, new StackPanel
            {
                Children = { volume, name, new TextBox { HintText = "Code", Text = "fixed", IsReadOnly = true }, new ProgressBar { Maximum = 200, Value = 50, ToolTip = "Loading" } }
            });

            IRangeValueProvider range = f["Volume"];
            Assert.AreEqual((7.0, 0.0, 10.0, 2.0, 5.0, false),
                (range.GetValue(), range.GetMinimum(), range.GetMaximum(), range.GetSmallChange(), range.GetLargeChange(), range.GetIsReadOnly()));
            range.SetValue(3);
            IValueProvider text = f["Name"];
            text.SetValue("Grace");
            f.Update();
            Assert.AreEqual(3f, volume.Value);
            Assert.AreEqual(3.0, range.GetValue());
            Assert.AreEqual("Grace", name.Text);
            Assert.AreEqual("Grace", text.GetValue());

            Assert.ThrowsExactly<ArgumentException>(() => range.SetValue(11));
            Assert.ThrowsExactly<ArgumentException>(() => range.SetValue(double.NaN));
            Assert.IsTrue(((IValueProvider)f["Code"]).GetIsReadOnly());
            Assert.ThrowsExactly<InvalidOperationException>(() => ((IValueProvider)f["Code"]).SetValue("x"));
            IRangeValueProvider loading = f["Loading"];
            Assert.AreEqual((50.0, 200.0, true), (loading.GetValue(), loading.GetMaximum(), loading.GetIsReadOnly()));
            Assert.ThrowsExactly<InvalidOperationException>(() => loading.SetValue(60));
            Assert.AreEqual("25 %", ((IValueProvider)f["Loading"]).GetValue());
        }

        [TestMethod]
        public void Disabled_and_covered_controls_refuse_actions()
        {
            using var game = new Game();
            var clicks = 0;
            var locked = new Button { Text = "Locked", IsEnabled = false };
            var play = new Button { Text = "Play" };
            locked.Click += (_, _) => clicks++;
            play.Click += (_, _) => clicks++;
            var f = new Fixture(game, new StackPanel { Children = { locked, play } });

            Assert.AreEqual(ElementNotEnabled, ErrorOf(() => f["Locked"].Invoke()));
            Assert.AreEqual(ElementNotEnabled, ErrorOf(() => f["Locked"].SetFocus()));

            // The reader acts on what it saw; meanwhile a page has opened over it.
            f["Play"].Invoke();
            f.Engine.PushOverlay(new TestScreen { Content = new Button { Text = "Close" } });
            f.Engine.Update(new GameTime());
            Assert.AreEqual(0, clicks);
        }

        [TestMethod]
        public void Nodes_carry_their_runtime_id_as_a_safearray()
        {
            RequireWindows();
            using var game = new Game();
            var f = new Fixture(game, new StackPanel { Children = { new Button { Text = "Play" } } });

            var array = f["Play"].GetRuntimeId();
            try
            {
                Assert.AreEqual(0, SafeArrayGetUBound(array, 1, out var last));
                var values = new int[last + 1];
                for (var i = 0; i <= last; i++)
                    Assert.AreEqual(0, SafeArrayGetElement(array, ref i, out values[i]));
                CollectionAssert.AreEqual(new[] { Uia.AppendRuntimeId, f.Node("Play").Id }, values);
            }
            finally
            {
                SafeArrayDestroy(array);
            }
        }

        [TestMethod]
        public void Bridge_waits_for_a_window_and_is_idle_until_it_is_asked()
        {
            RequireWindows();
            using var game = new Game();
            var f = new Fixture(game, new StackPanel { Children = { new Button { Text = "Play" } } });
            using (var bridge = WindowsAccessibilityBridge.TryAttach(game, f.Engine))
            {
                Assert.IsNotNull(bridge);
                Assert.AreSame(bridge, f.Engine.AccessibilityBridge);
                f.Engine.Update(new GameTime());
                if (!bridge.IsScreenReaderActive) // true where one runs
                    Assert.AreEqual(0, f.Engine.AccessibilityNodes.Count);
            }
            Assert.IsNull(f.Engine.AccessibilityBridge, "a disposed bridge leaves the engine");
        }

        [DllImport("oleaut32.dll")]
        private static extern int SafeArrayGetUBound(nint array, uint dimension, out int bound);

        [DllImport("oleaut32.dll")]
        private static extern int SafeArrayGetElement(nint array, ref int index, out int value);

        [DllImport("oleaut32.dll")]
        private static extern int SafeArrayDestroy(nint array);
    }
}
