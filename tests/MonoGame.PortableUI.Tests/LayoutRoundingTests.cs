using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;

namespace MonoGame.PortableUI.Tests
{
    [TestClass]
    [DoNotParallelize]
    public class LayoutRoundingTests
    {
        private sealed class TestScreen : Screen
        {
        }

        private const float Density = 2.75f;

        private static (Border Line, Border Below) Layout(Game game, bool rounding)
        {
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = rounding });
            engine.SetNativeRenderScale(Density);
            engine.SetScreenSize(392, 800);
            var line = new Border { Height = 1 };
            var below = new Border { Height = 20 };
            var screen = new TestScreen
            {
                Content = new StackPanel { Margin = new Thickness(0, 163.3f, 0, 0), Children = { line, below } }
            };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
            return (line, below);
        }

        private static bool IsWholePixel(float layoutUnits) => Math.Abs(layoutUnits * Density - MathF.Round(layoutUnits * Density)) < 0.001f;

        [TestMethod]
        public void A_one_dp_line_is_three_pixels_at_density_2_75()
        {
            using var game = new Game();
            var (line, below) = Layout(game, rounding: true);

            Assert.AreEqual(3f, line.ClippingRect.Height * Density, 0.001f);
            Assert.IsTrue(IsWholePixel(line.ClippingRect.Top) && IsWholePixel(below.ClippingRect.Top), "edges on whole pixels");
            Assert.AreEqual(line.ClippingRect.Bottom, below.ClippingRect.Top, 0.001f, "neighbours keep sharing their edge");
            Assert.AreEqual(55f, below.ClippingRect.Height * Density, 0.001f);
        }

        [TestMethod]
        public void Without_rounding_layout_stays_fractional()
        {
            using var game = new Game();
            var (line, _) = Layout(game, rounding: false);

            Assert.AreEqual(2.75f, line.ClippingRect.Height * Density, 0.001f);
        }

        private static void Arrange(Game game, float scale, Control content)
        {
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = true });
            engine.SetNativeRenderScale(scale);
            engine.SetScreenSize(392, 800);
            var screen = new TestScreen { Content = content };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
        }

        private static float PixelsOfLine(Game game, float scale, Control content, Control line)
        {
            Arrange(game, scale, content);
            return line.ClippingRect.Height * scale;
        }

        [TestMethod]
        [DataRow(0.5f, 1f)]
        [DataRow(1f, 1f)]
        [DataRow(2.75f, 3f)]
        public void A_centred_line_is_equally_thick_in_rows_of_any_height(float scale, float pixels)
        {
            using var game = new Game();
            for (var height = 20; height < 28; height++)
            {
                var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
                var row = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Top, Children = { line } };

                Assert.AreEqual(pixels, PixelsOfLine(game, scale, row, line), 0.001f, $"row of {height}");
            }
        }

        [TestMethod]
        [DataRow(0.3f, 1f)]
        [DataRow(0.4f, 1f)]
        [DataRow(0.667f, 1f)]
        [DataRow(1f, 1f)]
        [DataRow(1.25f, 1f)]
        [DataRow(1.5f, 2f)]
        [DataRow(2.75f, 3f)]
        public void A_line_is_equally_thick_with_every_margin(float scale, float pixels)
        {
            using var game = new Game();
            foreach (var padding in new[] { 0f, 2f, 3.3f, 10f })
                for (var tenths = 0; tenths < 60; tenths += 3)
                    foreach (var below in new[] { 0f, 2f, 4.7f })
                    {
                        var line = new Border { Height = 1, Margin = new Thickness(0, tenths / 10f, 0, below) };
                        var page = new StackPanel { Padding = new Thickness(padding), Children = { line } };

                        Assert.AreEqual(pixels, PixelsOfLine(game, scale, page, line), 0.001f, $"margin {tenths / 10f} and {below} in a padding of {padding}");
                    }
        }

        [TestMethod]
        [DataRow(0.667f)]
        [DataRow(1f)]
        [DataRow(1.5f)]
        [DataRow(2.75f)]
        public void Rows_of_one_height_look_alike_and_touch_each_other(float scale)
        {
            using var game = new Game();
            foreach (var padding in new[] { 0f, 0.5f, 2f, 3.3f, 10f })
                foreach (var height in new[] { 7f, 20f, 20.5f, 21f, 33.3f })
                {
                    var page = new StackPanel { Padding = new Thickness(padding) };
                    for (var i = 0; i < 6; i++)
                        page.AddChild(new Border { Height = height });
                    Arrange(game, scale, page);

                    for (var i = 1; i < 6; i++)
                    {
                        var above = page.Children[i - 1].ClippingRect;
                        var row = page.Children[i].ClippingRect;
                        Assert.AreEqual(above.Bottom * scale, row.Top * scale, 0.002f, $"row {i} of {height} in a padding of {padding} touches the one above");
                        Assert.AreEqual(above.Height * scale, row.Height * scale, 0.002f, $"row {i} of {height} in a padding of {padding} is as high as the one above");
                    }
                }
        }

        [TestMethod]
        public void A_line_that_fills_a_row_of_the_grid_never_vanishes()
        {
            using var game = new Game();
            for (var tenths = 0; tenths < 30; tenths++)
            {
                var line = new Border();
                var grid = new Grid { RowDefinitions = { new RowDefinition { Height = new GridLength(20 + tenths / 10f, GridLengthUnit.Absolute) }, new RowDefinition { Height = new GridLength(1, GridLengthUnit.Absolute) } } };
                grid.AddChild(line, row: 1);

                Assert.AreEqual(1f, PixelsOfLine(game, 0.4f, grid, line), 0.001f, $"below a row of {20 + tenths / 10f}");
            }
        }

        [TestMethod]
        public void Nothing_stays_nothing()
        {
            using var game = new Game();
            var line = new Border { Height = 0, Margin = new Thickness(0, 2.5f, 0, 2.5f), VerticalAlignment = VerticalAlignment.Top };

            Assert.AreEqual(0f, PixelsOfLine(game, 1, new Grid { Children = { line } }, line));
        }

        [TestMethod]
        public void A_rect_a_hair_below_a_whole_pixel_converts_to_that_pixel()
        {
            Rectangle pixels = new Rect(448.9999f, 10.25f, 2.99997f, 2.5f);

            Assert.AreEqual(new Rectangle(449, 10, 3, 2), pixels);
        }
    }
}
