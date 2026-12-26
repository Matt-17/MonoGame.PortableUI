using System;
using MonoGame.PortableUI.Common;

namespace MonoGame.PortableUI.Media
{
    /// <summary>
    ///     The four edges of a border in render space, between its rounded corners. They are whole pixels wide, at least one,
    ///     and flush with the sides of the rect. Cut like a face, an edge of 1 dp would vanish at a layout scale below 1,
    ///     and at 1.25 the right and the bottom one would lie a pixel inside.
    /// </summary>
    internal readonly record struct BorderEdges(Rect Top, Rect Left, Rect Right, Rect Bottom)
    {
        public static BorderEdges Of(Rect rect, CornerRadius radius, Thickness thickness)
        {
            var top = Math.Min(DevicePixels.Round(thickness.Top), rect.Height);
            var left = Math.Min(DevicePixels.Round(thickness.Left), rect.Width);
            var right = Math.Min(DevicePixels.Round(thickness.Right), rect.Width);
            var bottom = Math.Min(DevicePixels.Round(thickness.Bottom), rect.Height);
            return new BorderEdges(
                new Rect(rect.Left + radius.TopLeft, rect.Top, Math.Max(0, rect.Width - radius.TopLeft - radius.TopRight), top),
                new Rect(rect.Left, rect.Top + radius.TopLeft, left, Math.Max(0, rect.Height - radius.TopLeft - radius.BottomLeft)),
                new Rect(rect.Right - right, rect.Top + radius.TopRight, right, Math.Max(0, rect.Height - radius.TopRight - radius.BottomRight)),
                new Rect(rect.Left + radius.BottomLeft, rect.Bottom - bottom, Math.Max(0, rect.Width - radius.BottomLeft - radius.BottomRight), bottom));
        }
    }
}
