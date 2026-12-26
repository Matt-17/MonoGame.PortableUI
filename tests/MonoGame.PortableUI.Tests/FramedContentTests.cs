using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Media;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>Rows of a list begin behind its frame, pixel by pixel, whether the border or the background brush draws it.</summary>
    [TestClass]
    [DoNotParallelize]
    public class FramedContentTests
    {
        private sealed class TestScreen : Screen
        {
        }

        private static readonly float[] Scales = { 0.4f, 0.667f, 1f, 1.25f, 1.5f, 2.5f, 2.75f };

        // Where a control and the content inside it end up in device pixels.
        private static (Rect Frame, Rect Content) Arrange(Game game, Control list, float scale, float at)
        {
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
            engine.SetNativeRenderScale(scale);
            engine.SetScreenSize(400, 400);
            list.HorizontalAlignment = HorizontalAlignment.Left;
            list.VerticalAlignment = VerticalAlignment.Top;
            list.Margin = new Thickness(at, at, 0, 0);
            list.Width = 200;
            list.Height = 100;
            var screen = new TestScreen { Content = list };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
            Rect Scaled(Rect rect) => new Rect(rect.Left * scale, rect.Top * scale, rect.Width * scale, rect.Height * scale);
            return (Scaled(list.ClippingRect), Scaled(list.GetVisualChild(0).ClippingRect));
        }

        // As SpriteBatch gets them.
        private static Rectangle Fill(Rect rect) => rect;

        // A square border and a brush with a frame reach from edge to edge; a fill, its width cut for itself, may end a pixel earlier.
        private static Rectangle SquareFrame(Rect rect)
        {
            static int Cut(float value) => (int)MathF.Floor(value + 0.001f);
            return new Rectangle(Cut(rect.Left), Cut(rect.Top), Cut(rect.Right) - Cut(rect.Left), Cut(rect.Bottom) - Cut(rect.Top));
        }

        private static void AssertInside(Func<Control> create, Func<Rect, Rectangle> pixelsOfFrame, Func<float, int> widthOfFrame)
        {
            using var game = new Game();
            foreach (var scale in Scales)
                foreach (var at in new[] { 10f, 10.3f, 10.5f, 10.7f })
                {
                    var (rect, content) = Arrange(game, create(), scale, at);
                    var frame = pixelsOfFrame(rect);
                    var width = widthOfFrame(scale);

                    Assert.AreEqual(new Rectangle(frame.X + width, frame.Y + width, frame.Width - 2 * width, frame.Height - 2 * width), Fill(content), $"at {at}, scale {scale}");
                }
        }

        private static ListBox List()
        {
            var list = new ListBox { BorderThickness = new Thickness(0) };
            for (var i = 0; i < 20; i++)
                list.Items.Add($"Row {i}");
            return list;
        }

        // Whole pixels, at least one, half a pixel up.
        private static int Line(float width) => Math.Max(1, (int)MathF.Floor(width + 0.5f));

        [TestMethod]
        [DataRow(0f)]
        [DataRow(4f)]
        public void Rows_leave_the_border_free(float radius)
        {
            AssertInside(() =>
            {
                var list = List();
                list.BorderThickness = new Thickness(1);
                list.BorderBrush = new SolidColorBrush(Color.Red);
                list.CornerRadius = new CornerRadius(radius);
                return list;
            }, radius > 0 ? Fill : SquareFrame, Line);
        }

        [TestMethod]
        public void Rows_leave_the_frame_of_the_background_free()
        {
            var bevel = new BevelBrush(Color.White, Color.White, Color.LightGray, Color.Gray, Color.Black);
            AssertInside(() =>
            {
                var list = List();
                list.BackgroundBrush = bevel;
                return list;
            }, SquareFrame, scale => 2 * Line(scale));

            var rings = new FrameBrush(Color.White, new FrameRing(Color.Black, 1), new FrameRing(Color.White, 1), new FrameRing(Color.Black, 2));
            AssertInside(() =>
            {
                var list = List();
                list.BackgroundBrush = rings;
                return list;
            }, SquareFrame, scale => 2 * Line(scale) + Line(2 * scale));

            var chamfer = new ChamferBrush(Color.White, Color.Black, borderThickness: 2);
            AssertInside(() =>
            {
                var list = List();
                list.BackgroundBrush = chamfer;
                return list;
            }, SquareFrame, scale => Line(2 * scale));
        }

        [TestMethod]
        public void The_table_leaves_the_frame_of_its_background_free()
        {
            AssertInside(() => new DataGrid
            {
                BorderThickness = new Thickness(0),
                BackgroundBrush = new BevelBrush(Color.White, Color.White, Color.LightGray, Color.Gray, Color.Black)
            }, SquareFrame, scale => 2 * Line(scale));
        }

        private static void AssertNothingToScroll(ScrollViewer rows, string what)
        {
            Assert.AreEqual(rows.Extent.Height, rows.Viewport.Height, 0.01f, $"{what}: all rows are in view");
            Assert.AreEqual(rows.Extent.Width, rows.Viewport.Width, 0.01f, $"{what}: all columns are in view");
        }

        [TestMethod]
        [DataRow(0.667f, false)]
        [DataRow(1f, false)]
        [DataRow(1.5f, false)]
        [DataRow(2.75f, true)]
        public void A_list_as_high_as_its_rows_has_nothing_to_scroll(float scale, bool rounding)
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, UseLayoutRounding = rounding });
            engine.SetNativeRenderScale(scale);
            engine.SetScreenSize(400, 400);
            var bevel = new BevelBrush(Color.White, Color.White, Color.LightGray, Color.Gray, Color.Black);
            foreach (var background in new Brush[] { new SolidColorBrush(Color.White), bevel })
            {
                var list = new ListBox { BorderThickness = new Thickness(1), BackgroundBrush = background, ItemHeight = 20, VerticalAlignment = VerticalAlignment.Top };
                var table = new DataGrid { BorderThickness = new Thickness(1), BackgroundBrush = background, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
                table.Columns.Add(new DataGridColumn { Header = "Name", Width = new GridLength(120) });
                for (var i = 0; i < 3; i++)
                {
                    list.Items.Add($"Row {i}");
                    table.Items.Add($"Row {i}");
                }
                var screen = new TestScreen { Content = new StackPanel { Children = { list, table } } };
                engine.NavigateToScreen(screen);
                screen.PerformLayoutIfDirty();

                AssertNothingToScroll((ScrollViewer)list.GetVisualChild(0), "list");
                AssertNothingToScroll((ScrollViewer)table.GetVisualChild(0), "table");
            }
        }

        [TestMethod]
        public void A_dropdown_with_a_frame_shows_all_its_rows()
        {
            using var game = new Game();
            var theme = PortableTheme.CreateDefault();
            theme.ListBox.Normal.BorderThickness = new Thickness(1);
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, Theme = theme });
            engine.SetScreenSize(400, 600);
            var combo = new ComboBox { Width = 200, Height = 30, ItemHeight = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            for (var i = 0; i < 4; i++)
                combo.Items.Add($"Row {i}");
            var screen = new TestScreen { Content = combo };
            engine.NavigateToScreen(screen);
            screen.PerformLayoutIfDirty();
            combo.OnClick();
            screen.PerformLayoutIfDirty();
            var list = Find<ListBox>(screen.FlyOutContent!)!;

            Assert.AreEqual(1, list.BorderThickness.Top, "the theme frames the list");
            AssertNothingToScroll((ScrollViewer)list.GetVisualChild(0), "dropdown");
        }

        private static T? Find<T>(Control root) where T : Control
        {
            if (root is T found)
                return found;
            for (var i = 0; i < root.VisualChildCount; i++)
            {
                if (Find<T>(root.GetVisualChild(i)) is { } inside)
                    return inside;
            }
            return null;
        }

        [TestMethod]
        public void Without_a_frame_the_rows_fill_the_list()
        {
            using var game = new Game();
            var list = List();
            list.BackgroundBrush = new SolidColorBrush(Color.White);
            Arrange(game, list, 1.25f, 10.3f);

            Assert.AreEqual(list.ClippingRect, list.GetVisualChild(0).ClippingRect);
        }
    }
}
