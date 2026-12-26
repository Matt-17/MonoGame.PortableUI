using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Text;

namespace MonoGame.PortableUI.Tests
{
    [TestClass]
    [DoNotParallelize]
    public class DensityScalingTests
    {
        private sealed class Page : Screen
        {
        }

        private static readonly FontStashUIFont Font = FontStashUIFont.FromFiles(16, Path.Combine(AppContext.BaseDirectory, "Fonts", "AtkinsonHyperlegible-Regular.ttf"));

        [TestCleanup]
        public void Cleanup()
        {
            TextScaling.Reset();
            FontManager.DefaultDynamicFont = null;
            FallbackEngine.Reset();
        }

        private static void Step(ScreenEngine engine)
            => engine.Update(new GameTime(ScreenSystem.TotalTime + TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(16)));

        private static TextBlock Label(string text) => new TextBlock { Text = text, TextSize = 13, HorizontalAlignment = HorizontalAlignment.Left };

        private static void AssertMeasuredAsDrawn(ScreenEngine engine, TextBlock label)
        {
            var drawn = 0f;
            engine.DrawAs(() => drawn = Label(label.Text).MeasuredText.X);
            Assert.AreEqual(drawn, label.MeasuredText.X, 0.01f, label.Text);
        }

        [TestMethod]
        [DataRow(0.667f)]
        [DataRow(1.333f)]
        [DataRow(1.5f)]
        public void Text_in_a_reference_size_is_measured_as_it_is_drawn(float scale)
        {
            using var game = new Game();
            FontManager.DefaultDynamicFont = Font;
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, ReferenceSize = new PointF(400, 300) });
            engine.ApplyViewportSize((int)(400 * scale), (int)(300 * scale));
            var label = Label("Take your time to look around");
            engine.NavigateToScreen(new Page { Content = label });
            Step(engine);

            AssertMeasuredAsDrawn(engine, label);
        }

        [TestMethod]
        [DataRow(1f, 1.25f)]
        [DataRow(1.5f, 1f)]
        [DataRow(1.5f, 0.667f)]
        public void Text_on_a_surface_is_measured_as_the_surface_draws_it(float windowScale, float surfaceScale)
        {
            using var game = new Game();
            FontManager.DefaultDynamicFont = Font;
            ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, LayoutScale = windowScale }).ApplyViewportSize(600, 450);
            using var surface = ScreenEngine.CreateSurfaceEngine(game, new ScreenEngineOptions { AddComponentToGame = false });
            surface.SetScreenSize(400, 300);
            surface.SetNativeRenderScale(surfaceScale);
            var label = Label("Level 12");
            var panel = new StackPanel();
            panel.AddChild(label);
            surface.NavigateToScreen(new Page { Content = panel });
            Step(surface);
            AssertMeasuredAsDrawn(surface, label);

            label.Text = "Take your time to look around";
            AssertMeasuredAsDrawn(surface, label);

            var later = Label("Settings saved");
            panel.AddChild(later);
            Step(surface);
            AssertMeasuredAsDrawn(surface, later);

            surface.SetNativeRenderScale(2);
            Step(surface);
            AssertMeasuredAsDrawn(surface, label);
            AssertMeasuredAsDrawn(surface, later);
        }

        [TestMethod]
        public void The_caret_of_a_text_box_on_a_surface_stands_where_the_text_is_drawn()
        {
            using var game = new Game();
            FontManager.DefaultDynamicFont = Font;
            ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false });
            using var surface = ScreenEngine.CreateSurfaceEngine(game, new ScreenEngineOptions { AddComponentToGame = false });
            surface.SetScreenSize(400, 300);
            surface.SetNativeRenderScale(1.333f);
            var box = new TextBox { Text = "Take your time", TextSize = 13 };
            surface.NavigateToScreen(new Page { Content = box });
            Step(surface);

            var drawn = 0f;
            surface.DrawAs(() =>
            {
                foreach (var character in box.Text)
                    drawn += Font.MeasureString(character.ToString(), 13).X;
            });

            Assert.IsTrue(box.TryGetCaretPoint(0, out var start, out _));
            Assert.IsTrue(box.TryGetCaretPoint(box.Text.Length, out var end, out _));
            Assert.AreEqual(drawn, end.X - start.X, 0.01f);
        }

        [TestMethod]
        public void Layout_scale_lays_out_in_density_independent_units()
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, LayoutScale = 2.75f });

            Assert.IsTrue(engine.ApplyViewportSize(1080, 2200));
            Assert.AreEqual(1080 / 2.75f, engine.ScreenRect.Width, 0.01f);
            Assert.AreEqual(2.75f, engine.RenderScale);
            Assert.IsTrue(engine.ScalesNatively, "drawn through the transform, not a scaled render target");
            Assert.AreEqual(new Rect(275, 550, 110, 55), engine.LayoutToWindow(new Rect(100, 200, 40, 20)));
        }

        [TestMethod]
        public void Reference_size_still_uses_the_render_target_path()
        {
            using var game = new Game();
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, ReferenceSize = new PointF(400, 300), LayoutScale = 2 });

            engine.ApplyViewportSize(800, 600);
            Assert.AreEqual(400, engine.ScreenRect.Width);
            Assert.IsFalse(engine.ScalesNatively);
        }

        [TestMethod]
        public void List_rows_grow_with_scaled_text_but_keep_item_height_as_minimum()
        {
            var list = new ListBox { ItemHeight = 20 };
            list.Items.Add("Apple");
            list.UpdateLayout(new Rect(0, 0, 200, 400));
            var normal = list.ItemButtons[0].ClippingRect.Height;
            Assert.IsTrue(normal >= 20);

            TextScaling.AppScale = 2f;
            var scaled = new ListBox { ItemHeight = 20 };
            scaled.Items.Add("Apple");
            scaled.UpdateLayout(new Rect(0, 0, 200, 400));

            Assert.IsTrue(scaled.ItemButtons[0].ClippingRect.Height > normal, "rows fit twice-as-large text");
        }

        [TestMethod]
        public void Data_grid_rows_are_at_least_one_text_line_tall()
        {
            var grid = new DataGrid { RowHeight = 10, HeaderHeight = 10 };
            Assert.IsTrue(grid.EffectiveRowHeight > 10);
            Assert.IsTrue(grid.EffectiveHeaderHeight > 10);

            var tall = new DataGrid { RowHeight = 200, HeaderHeight = 0 };
            Assert.AreEqual(200, tall.EffectiveRowHeight, "a larger RowHeight is kept");
            Assert.AreEqual(0, tall.EffectiveHeaderHeight, "a hidden header stays hidden");
        }

        [TestMethod]
        public void Single_line_text_box_grows_only_from_the_theme_height()
        {
            TextScaling.AppScale = 2f;
            var themed = new TextBox { Text = "Hello" };
            var explicitHeight = new TextBox { Text = "Hello", Height = 12 };

            Assert.IsTrue(themed.MeasureLayout().Height > PortableTheme.ResolveCurrent().TextBoxHeight);
            Assert.AreEqual(12, explicitHeight.MeasureLayout().Height, "an explicit height is respected");
        }
    }
}
