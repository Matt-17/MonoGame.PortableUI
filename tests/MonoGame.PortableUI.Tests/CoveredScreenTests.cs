using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Localization;
using MonoGame.PortableUI.Text;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>#292, #293: a screen that is drawn without being updated - under an overlay, or while a transition still shows
    /// it - follows the window size, the layout scale and everything else that changes for the whole app.</summary>
    [TestClass]
    [DoNotParallelize]
    public class CoveredScreenTests
    {
        private sealed class Page : Screen
        {
        }

        private static readonly FontStashUIFont Font = FontStashUIFont.FromFiles(16, Path.Combine(AppContext.BaseDirectory, "Fonts", "AtkinsonHyperlegible-Regular.ttf"));

        [TestInitialize]
        public void Reset() => ScreenSystem.TotalTime = TimeSpan.FromSeconds(1);

        [TestCleanup]
        public void Cleanup()
        {
            FontManager.DefaultDynamicFont = null;
            FallbackEngine.Reset();
        }

        private static ScreenEngine CreateEngine(Game game, float layoutScale = 1)
        {
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, LayoutScale = layoutScale });
            engine.ApplyViewportSize(400, 300);
            return engine;
        }

        private static void Step(ScreenEngine engine)
            => engine.Update(new GameTime(ScreenSystem.TotalTime + TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(16)));

        private static Border Corner() => new Border
        {
            Width = 40,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        private static void AssertInCorner(Border corner, float right, float bottom, string message)
        {
            Assert.AreEqual(right, corner.ClippingRect.Right, 0.01f, message);
            Assert.AreEqual(bottom, corner.ClippingRect.Bottom, 0.01f, message);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Screens_under_overlays_are_laid_out_for_the_new_size(bool sizedByHand)
        {
            using var game = new Game();
            var engine = CreateEngine(game);
            var hud = new Page { Content = Corner() };
            var pause = new Page { Content = Corner() };
            engine.NavigateToScreen(hud);
            Step(engine);
            engine.PushOverlay(pause, ScreenTransition.None);
            Step(engine);
            engine.PushOverlay(new Page(), ScreenTransition.None);
            Step(engine);

            if (sizedByHand)
                engine.SetScreenSize(800, 600);
            else
                engine.ApplyViewportSize(800, 600);
            Step(engine);
            hud.PerformLayoutIfDirty();
            pause.PerformLayoutIfDirty();

            AssertInCorner((Border)hud.Content, 800, 600, "the screen at the bottom");
            AssertInCorner((Border)pause.Content, 800, 600, "the overlay in between");
        }

        [TestMethod]
        public void Screens_a_transition_still_shows_are_laid_out_for_the_new_size()
        {
            using var game = new Game();
            var engine = CreateEngine(game);
            var first = new Page { Content = Corner() };
            var second = new Page { Content = Corner() };
            engine.NavigateToScreen(first);
            Step(engine);

            engine.NavigateToScreen(second, ScreenTransition.SlideFromRight);
            Step(engine);
            Assert.AreSame(first, engine.CoveredScreen);
            engine.ApplyViewportSize(800, 600);
            first.PerformLayoutIfDirty();
            AssertInCorner((Border)first.Content, 800, 600, "the screen being covered");

            engine.NavigateBack(ScreenTransition.SlideFromRight);
            Step(engine);
            Assert.AreSame(second, engine.LeavingScreen);
            engine.ApplyViewportSize(500, 200);
            second.PerformLayoutIfDirty();
            AssertInCorner((Border)second.Content, 500, 200, "the screen leaving");
        }

        [TestMethod]
        public void A_screen_hidden_during_the_change_is_right_when_it_shows_again_under_its_overlay()
        {
            using var game = new Game();
            var engine = CreateEngine(game);
            var hud = new Page { Content = Corner() };
            engine.NavigateToScreen(hud);
            Step(engine);
            engine.PushOverlay(new Page(), ScreenTransition.None);
            engine.NavigateToScreen(new Page());
            Step(engine);

            engine.ApplyViewportSize(800, 600);
            engine.NavigateBack();
            Step(engine);
            hud.PerformLayoutIfDirty();

            AssertInCorner((Border)hud.Content, 800, 600, "only the overlay became the active screen");
        }

        [TestMethod]
        public void A_toast_moves_to_the_middle_of_the_new_size()
        {
            using var game = new Game();
            var engine = CreateEngine(game);
            engine.NavigateToScreen(new Page());
            engine.Toasts.Show("Saved", ToastDuration.Long);
            Step(engine);
            var toast = engine.Toasts.Layer.Content!;

            engine.ApplyViewportSize(800, 600);
            Step(engine);

            Assert.AreEqual(400, toast.ClippingRect.Left + toast.ClippingRect.Width / 2, 1);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Text_is_measured_again_for_another_layout_scale(bool covered)
        {
            using var game = new Game();
            FontManager.DefaultDynamicFont = Font;
            var engine = CreateEngine(game, 0.667f);
            TextBlock Label() => new TextBlock { Text = "Take your time to look around", TextSize = 13, HorizontalAlignment = HorizontalAlignment.Left };
            var label = Label();
            engine.NavigateToScreen(new Page { Content = label });
            Step(engine);
            if (covered)
            {
                engine.PushOverlay(new Page(), ScreenTransition.None);
                Step(engine);
            }
            var before = label.MeasuredText.X;

            engine.Options.LayoutScale = 1;
            engine.ApplyViewportSize(600, 450);
            Step(engine);
            label.Screen!.PerformLayoutIfDirty();

            var needed = Label().MeasuredText.X;
            Assert.AreNotEqual(before, needed, 0.5f, "whole pixels per glyph make the scales differ");
            Assert.AreEqual(needed, label.MeasuredText.X, 0.01f);
            Assert.IsTrue(label.ClippingRect.Width >= needed - 0.01f, "the last letter would be cut off");
        }

        [TestMethod]
        public void A_screen_built_before_the_window_had_its_scale_measures_its_text_again()
        {
            using var game = new Game();
            FontManager.DefaultDynamicFont = Font;
            var engine = ScreenEngine.Initialize(game, new ScreenEngineOptions { AddComponentToGame = false, LayoutScale = 0.667f });
            var label = new TextBlock { Text = "Take your time to look around", TextSize = 13 };
            engine.NavigateToScreen(new Page { Content = label });

            engine.ApplyViewportSize(400, 300);
            Step(engine);

            Assert.AreEqual(new TextBlock { Text = label.Text, TextSize = 13 }.MeasuredText.X, label.MeasuredText.X, 0.01f);
        }

        [TestMethod]
        public void Theme_language_and_text_size_reach_the_screen_under_an_overlay()
        {
            using var game = new Game();
            var engine = CreateEngine(game);
            var localizer = new Localizer();
            localizer.LoadJson("en", """{ "health": "Health" }""");
            localizer.LoadJson("de", """{ "health": "Gesundheit" }""");
            var label = new TextBlock().Localize((text, words) => text.Text = words["health"], localizer);
            engine.NavigateToScreen(new Page { Content = label });
            Step(engine);
            engine.PushOverlay(new Page(), ScreenTransition.None);
            Step(engine);

            var theme = PortableTheme.CreateDefault();
            theme.TextColor = new Color(22, 23, 24);
            engine.Options.Theme = theme;
            localizer.Language = "de";
            Step(engine);
            Assert.AreEqual(new Color(22, 23, 24), label.TextColor);
            Assert.AreEqual("Gesundheit", label.Text);

            var width = label.MeasuredText.X;
            try
            {
                TextScaling.AppScale = 2;
                Step(engine);
                Assert.AreEqual(width * 2, label.MeasuredText.X, 0.01f);
            }
            finally
            {
                TextScaling.Reset();
            }
        }
    }
}
