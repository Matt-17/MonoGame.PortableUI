using System;
using Microsoft.Xna.Framework;

namespace MonoGame.PortableUI.Common
{
    /// <summary>
    ///     Lengths in render space as whole device pixels. A face may lose its fraction of a pixel, a line must not: cut
    ///     like a face, 1 dp is nothing at every layout scale below 1. A visible length is at least one pixel here.
    /// </summary>
    internal static class DevicePixels
    {
        // Rounded layout times a scale is off by about as much; a line that thin is nothing to see.
        private const float Noise = 0.002f;

        public static bool IsWhole(float length) => MathF.Abs(length - MathF.Round(length)) < Noise;

        /// <summary>Visible, but thinner than a pixel.</summary>
        public static bool IsThin(float length) => length is > Noise and < 1;

        /// <summary>
        ///     The nearest pixel, from halfway always the next one: what lies whole pixels apart does so afterwards too.
        ///     MathF.Round goes to the even one, a line of 1 px from 6.5 to 7.5 would be 2 px thick and one from 7.5 to
        ///     8.5 gone.
        /// </summary>
        public static float Nearest(float position) => Floor(position + 0.5f);

        /// <summary>Rounded half up to whole pixels, at least one.</summary>
        public static float Round(float length) => length > Noise ? Math.Max(1, Nearest(length)) : 0;

        /// <summary>Cut to whole pixels as a face is, but at least one.</summary>
        public static float Cut(float length) => length > Noise ? Math.Max(1, Floor(length)) : 0;

        /// <summary>The next lower whole number; a hair below one counts as that number.</summary>
        public static float Floor(float length) => MathF.Floor(length + Noise);

        /// <summary>The whole pixels something of that length needs to show completely.</summary>
        public static float Ceiling(float length) => MathF.Ceiling(length - Noise);

        /// <summary>The length as it is, but at least one pixel.</summary>
        public static float AtLeastOne(float length) => IsThin(length) ? 1 : length;

        /// <summary>The whole pixels that a fill of <paramref name="rect"/> covers: position and size are cut each.</summary>
        public static Rect Snap(Rect rect)
        {
            Rectangle pixels = rect;
            return new Rect(pixels.X, pixels.Y, Math.Max(0, pixels.Width), Math.Max(0, pixels.Height));
        }

        /// <summary>
        ///     The whole pixels between the cut edges of <paramref name="rect"/>, so that everything ending at the same edge
        ///     ends at the same pixel. A fill of it may end one pixel earlier.
        /// </summary>
        public static Rect SnapEdges(Rect rect)
        {
            var left = Rect.Whole(rect.Left);
            var top = Rect.Whole(rect.Top);
            return new Rect(left, top, Math.Max(0, Rect.Whole(rect.Right) - left), Math.Max(0, Rect.Whole(rect.Bottom) - top));
        }

        /// <summary>
        ///     Where a control is drawn that is thinner than a pixel at rest (a rule of 1 dp at a layout scale below 1): one
        ///     pixel thick. In motion that pixel is scaled like every other size, so a control shrinking away still does.
        /// </summary>
        public static Rect KeepVisible(Rect rect, float restWidth, float restHeight)
            => new Rect(rect.Left, rect.Top, rect.Width * Growth(restWidth), rect.Height * Growth(restHeight));

        private static float Growth(float length) => IsThin(length) ? 1 / length : 1;
    }
}
