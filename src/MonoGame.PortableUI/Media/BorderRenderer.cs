using Microsoft.Xna.Framework.Graphics;
using MonoGame.PortableUI.Common;

namespace MonoGame.PortableUI.Media
{
    /// <summary>
    /// Shared square border drawing (four edge rects with a brush), previously duplicated across
    /// Control, CheckBox and Slider. Rounded borders go through <see cref="RoundedRectRenderer.DrawBorder"/>.
    /// </summary>
    internal static class BorderRenderer
    {
        public static void Draw(SpriteBatch spriteBatch, Rect rect, Thickness thickness, Brush brush, float opacity = 1f)
        {
            var edges = BorderEdges.Of(DevicePixels.SnapEdges(rect), default, thickness);
            DrawEdge(spriteBatch, edges.Top, brush, opacity);
            DrawEdge(spriteBatch, edges.Left, brush, opacity);
            DrawEdge(spriteBatch, edges.Right, brush, opacity);
            DrawEdge(spriteBatch, edges.Bottom, brush, opacity);
        }

        public static void Draw(SpriteBatch spriteBatch, Rect rect, float width, Brush brush, float opacity = 1f)
        {
            Draw(spriteBatch, rect, new Thickness(width), brush, opacity);
        }

        private static void DrawEdge(SpriteBatch spriteBatch, Rect edge, Brush brush, float opacity)
        {
            if (edge.Width > 0 && edge.Height > 0)
                brush.Draw(spriteBatch, edge, opacity);
        }
    }
}
