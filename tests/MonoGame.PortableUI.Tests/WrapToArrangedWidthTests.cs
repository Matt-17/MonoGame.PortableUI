using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Text;

namespace MonoGame.PortableUI.Tests
{
    [TestClass]
    [DoNotParallelize]
    public class WrapToArrangedWidthTests
    {
        private sealed class TestScreen : Screen
        {
        }

        [TestMethod]
        public void A_stretched_wrapping_label_measures_its_wrapped_height_in_the_same_layout_pass()
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
            engine.SetScreenSize(200, 600);
            var label = new TextBlock
            {
                Text = "Steady pace along the river, twenty-eight minutes. Two short breaks at the bridges.",
                TextWrapping = TextWrapping.Wrap
            };
            var below = new Border { Height = 10 };
            var stack = new StackPanel { Children = { label, below } };
            var screen = new TestScreen { Content = stack };
            engine.NavigateToScreen(screen);

            screen.PerformLayoutIfDirty();

            var lineHeight = label.CurrentLineHeight;
            Assert.IsTrue(label.ClippingRect.Height > lineHeight * 1.5f,
                $"wrapped lines are measured (height {label.ClippingRect.Height}, line {lineHeight})");
            Assert.AreEqual(label.ClippingRect.Bottom, below.BoundingRect.Top, 0.01f, "the next element moves below the wrapped text");
        }

        [TestMethod]
        public void A_left_aligned_wrapping_label_keeps_wrapping_at_its_slot_width()
        {
            // With layout rounding the aligned rect of a left-aligned label can end a fraction of a pixel short
            // of its longest line; wrapping to that rect would push the line's last word down.
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = true });
            engine.SetNativeRenderScale(2.75f);
            engine.SetScreenSize(200, 600);
            var label = new TextBlock
            {
                Text = "Steady pace along the river, twenty-eight minutes. Two short breaks at the bridges.",
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var screen = new TestScreen { Content = new StackPanel { Children = { label } } };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
            var height = label.ClippingRect.Height;

            // Further passes must not narrow the wrap width to the longest line and push words down.
            for (var i = 0; i < 3; i++)
            {
                label.InvalidateLayout(true);
                screen.PerformLayoutIfDirty();
            }

            Assert.AreEqual(height, label.ClippingRect.Height, 0.01f);
        }

        [TestMethod]
        public void A_trimmed_label_that_fits_its_box_draws_untrimmed_on_a_narrower_rect()
        {
            // A left-aligned label in a horizontal stack ends at its text; a rounded or flying rect a fraction
            // narrower than the text cut it with an ellipsis although the layout gave it room.
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = true });
            engine.SetScreenSize(400, 600);
            var label = new TextBlock { Text = "Softdrinks & Wasser", TextTrimming = TextTrimming.Ellipsis, HorizontalAlignment = HorizontalAlignment.Left };
            var screen = new TestScreen { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { label } } };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();

            var textWidth = label.MeasuredText.X;
            var narrower = new Rect(0, 0, textWidth - 0.4f, label.ClippingRect.Height);

            Assert.IsTrue(label.DrawTrimWidth(narrower) >= textWidth, "trims to the box layout gave the text");
        }

        [TestMethod]
        public void A_trimmed_label_narrower_than_its_text_still_trims()
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
            engine.SetScreenSize(400, 600);
            var label = new TextBlock { Text = "Softdrinks & Wasser", TextTrimming = TextTrimming.Ellipsis, Width = 40 };
            var screen = new TestScreen { Content = new StackPanel { Children = { label } } };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();

            Assert.AreEqual(40f, label.DrawTrimWidth(label.ClippingRect), 0.01f);
        }

        [TestMethod]
        public void Drawing_wraps_at_the_laid_out_width_not_at_a_rounded_rect()
        {
            // A left-aligned label is arranged as wide as its line; rounded to pixels that rect can be a
            // fraction narrower than the line, and wrapping to it moved the last word into a clipped line.
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = true });
            engine.SetScreenSize(400, 600);
            var label = new TextBlock { Text = "to Ben", TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left };
            var screen = new TestScreen { Content = new StackPanel { Children = { label } } };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();

            var lineWidth = label.MeasuredText.X;
            var narrower = new Rect(0, 0, lineWidth - 0.3f, label.ClippingRect.Height);

            Assert.IsTrue(label.DrawWrapWidth(narrower) >= lineWidth, "draws on the line layout measured");
        }

        private static TestScreen Show(Game game, float scale, Control content)
        {
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = true });
            engine.SetNativeRenderScale(scale);
            engine.SetScreenSize(800, 4000);
            var screen = new TestScreen { Content = content };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
            return screen;
        }

        /// <summary>Letters of a real typeface are no whole pixels wide.</summary>
        private sealed class NarrowLetters : ITextMeasurer
        {
            public Vector2 MeasureString(string text) => new Vector2(text.Length * 7.3f, 18);
        }

        private static Button Wrapped(TextBlock label) => new Button { Content = label, Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Left };

        [TestMethod]
        [DataRow(0.667f)]
        [DataRow(1f)]
        [DataRow(1.25f)]
        [DataRow(2.75f)]
        public void A_label_whose_parent_is_sized_to_it_keeps_its_line(float scale)
        {
            // The button is as wide as its label, rounded to whole pixels: a fraction short of the text it is no
            // reason to wrap, and wrapped once the label got narrower with every pass.
            using var game = new Game();
            var labels = Enumerable.Range(1, 40).Select(length => new TextBlock
            {
                Text = "to the " + new string('x', length), TextMeasurer = new NarrowLetters(), TextWrapping = TextWrapping.Wrap, MaxWidth = 500
            }).ToArray();
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var label in labels)
                stack.Children.Add(new Border { Padding = new Thickness(3.7f), Content = Wrapped(label), HorizontalAlignment = HorizontalAlignment.Left });
            var screen = Show(game, scale, stack);

            for (var i = 0; i < 3; i++)
            {
                stack.InvalidateLayout(true);
                screen.PerformLayoutIfDirty();
            }

            foreach (var label in labels)
                Assert.AreEqual(1, label.WrappedLinesAt(label.DrawWrapWidth(label.ClippingRect)).Count, $"'{label.Text}' is {label.MeasuredText.X} wide and got {label.ClippingRect.Width}");
        }

        [TestMethod]
        public void A_label_whose_parent_is_sized_to_it_can_grow()
        {
            using var game = new Game();
            var label = new TextBlock { Text = "Short", TextWrapping = TextWrapping.Wrap, MaxWidth = 500 };
            var button = Wrapped(label);
            var screen = Show(game, 1, new StackPanel { Children = { button } });
            var width = button.ClippingRect.Width;

            label.Text = "A text that needs more room";
            screen.PerformLayoutIfDirty();

            Assert.AreEqual(1, label.WrappedLinesAt(label.DrawWrapWidth(label.ClippingRect)).Count);
            Assert.IsTrue(button.ClippingRect.Width > width * 2, $"the button grows from {width} to {button.ClippingRect.Width}");
        }

        [TestMethod]
        public void A_label_wraps_at_its_maximum_width_in_a_parent_sized_to_it()
        {
            using var game = new Game();
            var label = new TextBlock
            {
                Text = "Steady pace along the river, twenty-eight minutes. Two short breaks at the bridges.",
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 200
            };
            var screen = Show(game, 0.667f, new StackPanel { Children = { Wrapped(label) } });
            var lines = label.WrappedLinesAt(200).Count;

            for (var i = 0; i < 3; i++)
            {
                label.InvalidateLayout(true);
                screen.PerformLayoutIfDirty();
            }

            Assert.IsTrue(lines > 1);
            Assert.AreEqual(lines, label.WrappedLinesAt(label.DrawWrapWidth(label.ClippingRect)).Count);
        }

        [TestMethod]
        public void A_label_without_a_limit_draws_on_the_line_it_was_measured_on()
        {
            using var game = new Game();
            var label = new TextBlock { Text = "to Ben", TextWrapping = TextWrapping.Wrap };
            Show(game, 1, new StackPanel { Orientation = Orientation.Horizontal, Children = { label } });

            var narrower = new Rect(0, 0, label.MeasuredText.X - 0.4f, label.ClippingRect.Height);

            Assert.IsTrue(label.DrawWrapWidth(narrower) >= label.MeasuredText.X);
        }

        [TestMethod]
        public void A_label_that_fits_on_one_line_needs_no_second_pass()
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
            engine.SetScreenSize(400, 600);
            var label = new TextBlock { Text = "Short", TextWrapping = TextWrapping.Wrap };
            var screen = new TestScreen { Content = new StackPanel { Children = { label } } };
            engine.NavigateToScreen(screen);
            engine.Update(new GameTime(System.TimeSpan.FromMilliseconds(16), System.TimeSpan.FromMilliseconds(16)));

            Assert.AreEqual(1, engine.LayoutPassesThisFrame);
        }
    }
}
