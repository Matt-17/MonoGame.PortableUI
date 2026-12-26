using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;
using MonoGame.PortableUI.Media;

namespace MonoGame.PortableUI.Tests
{
    /// <summary>Lines stay visible in every layout scale: the rules of <see cref="DevicePixels"/> and <see cref="BorderEdges"/>.</summary>
    [TestClass]
    public class StrokeTests
    {
        private static readonly Rect Box = new Rect(10, 20, 100, 40);

        private sealed class Probe : Control
        {
            public Thickness Stroke(Thickness thickness) => ToRenderStroke(thickness);

            public float Stroke(float width) => ToRenderStroke(width);
        }

        // As SpriteBatch gets them.
        private static Rectangle Pixels(Rect rect) => rect;

        [TestMethod]
        [DataRow(0.3f, 1)]
        [DataRow(0.667f, 1)]
        [DataRow(0.99f, 1)]
        [DataRow(1f, 1)]
        [DataRow(1.25f, 1)]
        [DataRow(1.5f, 2)]
        [DataRow(2.75f, 3)]
        public void All_four_edges_are_whole_pixels_wide_and_lie_flush_with_the_box(float width, int pixels)
        {
            foreach (var radius in new[] { 0f, 4f })
            {
                var edges = BorderEdges.Of(Box, new CornerRadius(radius), new Thickness(width));

                Assert.AreEqual(pixels, Pixels(edges.Top).Height, "top");
                Assert.AreEqual(pixels, Pixels(edges.Left).Width, "left");
                Assert.AreEqual(pixels, Pixels(edges.Right).Width, "right");
                Assert.AreEqual(pixels, Pixels(edges.Bottom).Height, "bottom");
                Assert.AreEqual(20, Pixels(edges.Top).Top, "top");
                Assert.AreEqual(10, Pixels(edges.Left).Left, "left");
                Assert.AreEqual(110, Pixels(edges.Right).Right, "right");
                Assert.AreEqual(60, Pixels(edges.Bottom).Bottom, "bottom");
            }
        }

        [TestMethod]
        public void The_edges_run_between_the_corners()
        {
            var edges = BorderEdges.Of(Box, new CornerRadius(4, 6, 8, 2), new Thickness(1));

            Assert.AreEqual(new Rectangle(14, 20, 90, 1), Pixels(edges.Top));
            Assert.AreEqual(new Rectangle(10, 24, 1, 34), Pixels(edges.Left));
            Assert.AreEqual(new Rectangle(109, 26, 1, 26), Pixels(edges.Right));
            Assert.AreEqual(new Rectangle(12, 59, 90, 1), Pixels(edges.Bottom));
        }

        [TestMethod]
        public void A_side_without_a_width_has_no_edge()
        {
            var edges = BorderEdges.Of(Box, default, new Thickness(0, 0, 0, 0.5f));

            Assert.AreEqual(0, Pixels(edges.Top).Height);
            Assert.AreEqual(0, Pixels(edges.Left).Width);
            Assert.AreEqual(0, Pixels(edges.Right).Width);
            Assert.AreEqual(new Rectangle(10, 59, 100, 1), Pixels(edges.Bottom));
        }

        [TestMethod]
        public void Edges_wider_than_the_box_stay_inside_it()
        {
            var edges = BorderEdges.Of(new Rect(10, 20, 100, 2), default, new Thickness(3));

            Assert.AreEqual(new Rectangle(10, 20, 100, 2), Pixels(edges.Top));
            Assert.AreEqual(new Rectangle(10, 20, 100, 2), Pixels(edges.Bottom));
        }

        [TestMethod]
        [DataRow(0f, 0f, 0f)]
        [DataRow(0.0001f, 0f, 0f)]
        [DataRow(0.4f, 1f, 1f)]
        [DataRow(1.9f, 2f, 1f)]
        [DataRow(1.99995f, 2f, 2f)]
        [DataRow(2.5f, 3f, 2f)]
        public void Whole_pixels_are_rounded_or_cut_but_never_lose_a_visible_line(float length, float rounded, float cut)
        {
            Assert.AreEqual(rounded, DevicePixels.Round(length), "rounded");
            Assert.AreEqual(cut, DevicePixels.Cut(length), "cut");
        }

        [TestMethod]
        public void Borders_ending_at_the_same_edge_end_at_the_same_pixel()
        {
            var wide = DevicePixels.SnapEdges(new Rect(32f, 10.7f, 468.4f, 20.6f));
            var narrow = DevicePixels.SnapEdges(new Rect(450.6f, 10f, 49.8f, 21.3f));

            Assert.AreEqual(new Rectangle(32, 10, 468, 21), Pixels(wide));
            Assert.AreEqual(new Rectangle(450, 10, 50, 21), Pixels(narrow));
            Assert.AreEqual(new Rectangle(450, 10, 49, 21), Pixels(new Rect(450.6f, 10f, 49.8f, 21.3f)), "a fill is cut in its width");
        }

        [TestMethod]
        public void A_line_keeps_its_length_but_not_less_than_a_pixel()
        {
            Assert.AreEqual(1f, DevicePixels.AtLeastOne(0.667f));
            Assert.AreEqual(1.5f, DevicePixels.AtLeastOne(1.5f));
            Assert.AreEqual(0f, DevicePixels.AtLeastOne(0f));
        }

        [TestMethod]
        [DataRow(0.667f, 1f)]
        [DataRow(1f, 1f)]
        [DataRow(1.5f, 2f)]
        [DataRow(2.75f, 3f)]
        public void A_controls_border_is_whole_pixels_wide_without_layout_rounding(float scale, float pixels)
        {
            var control = new Probe();
            control.SetRenderState(1, new Vector2(scale), restScale: new Vector2(scale));

            Assert.AreEqual(new Thickness(pixels), control.Stroke(new Thickness(1)));
            Assert.AreEqual(pixels, control.Stroke(1f));
        }

        [TestMethod]
        public void A_scale_animation_scales_the_border_that_shows_at_rest()
        {
            var control = new Probe();
            control.SetRenderState(1, new Vector2(1.5f * 0.9f), moving: true, restScale: new Vector2(1.5f));

            Assert.AreEqual(2 * 0.9f, control.Stroke(1f), 0.0001f);
            Assert.AreEqual(2 * 0.9f, control.Stroke(new Thickness(1)).Right, 0.0001f);
        }

        [TestMethod]
        public void A_ring_lies_around_the_pixels_the_control_covers()
        {
            var rect = new Rect(10.4f, 5.2f, 20.7f, 10.9f);

            Assert.AreEqual(new Rect(10, 5, 20, 10), new Button { UseThemeStyle = false }.SnapFace(rect), "a fill cuts position and size");
            Assert.AreEqual(new Rect(10, 5, 21, 11), new Button { UseThemeStyle = false, BorderThickness = new Thickness(1) }.SnapFace(rect), "a border ends at the edges");
            Assert.AreEqual(new Rect(10, 5, 21, 11), new Button { UseThemeStyle = false, BackgroundBrush = new BevelBrush(Color.Gray, Color.White, Color.Black) }.SnapFace(rect), "a brush with a frame does too");
        }

        [TestMethod]
        public void A_brush_gets_the_shape_of_the_control_in_pixels()
        {
            var button = new Button { CornerRadius = new CornerRadius(8), ChromeInset = new Thickness(4) };
            button.SetRenderState(1, new Vector2(2.75f), restScale: new Vector2(2.75f));

            var overlay = button.GetOverlayContext(new Rect(0, 0, 275, 110), null!);

            Assert.AreEqual(new Rect(11, 11, 253, 88), overlay.Rect, "as large as the visible button");
            Assert.AreEqual(new CornerRadius(22), overlay.Radius, "as round as the visible button");
            Assert.AreEqual(2.75f, overlay.Scale);
        }

        [TestMethod]
        public void An_overlay_covers_the_frame_on_every_side()
        {
            var rect = new Rect(10.4f, 5.2f, 20.7f, 10.9f);
            var button = new Button { UseThemeStyle = false, BorderThickness = new Thickness(1) };

            Assert.AreEqual(new Rect(10, 5, 21, 11), button.GetOverlayContext(rect, null!).Rect, "at rest up to the border's edges");

            button.SetRenderState(1, Vector2.One, moving: true);

            Assert.AreEqual(rect, button.GetOverlayContext(rect, null!).Rect, "in motion where the button is");
        }

        [TestMethod]
        public void A_control_thinner_than_a_pixel_is_drawn_one_pixel_thick()
        {
            Assert.AreEqual(new Rectangle(10, 20, 100, 1), Pixels(DevicePixels.KeepVisible(new Rect(10, 20.3f, 100, 0.667f), 100, 0.667f)));
            Assert.AreEqual(new Rectangle(10, 20, 1, 100), Pixels(DevicePixels.KeepVisible(new Rect(10, 20, 0.4f, 100), 0.4f, 100)));
            Assert.AreEqual(new Rectangle(10, 20, 100, 0), Pixels(DevicePixels.KeepVisible(new Rect(10, 20, 100, 0), 100, 0)), "nothing to see");
        }

        [TestMethod]
        public void A_thin_control_that_shrinks_away_still_does()
        {
            var shrunk = DevicePixels.KeepVisible(new Rect(10, 20, 50, 0.667f * 0.5f), 100, 0.667f);

            Assert.AreEqual(0.5f, shrunk.Height, 0.0001f, "one pixel at rest, half of it now");
            Assert.AreEqual(50f, shrunk.Width);
        }
    }
}
