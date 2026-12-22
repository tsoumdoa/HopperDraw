using System;
using System.Drawing;
using System.Windows.Forms;

namespace hopperdraw
{
    // All metrics are logical screen pixels converted to canvas units once, for paint and picking alike.
    internal static class SelectionChrome
    {
        internal static readonly Color Blue = Color.FromArgb(0, 120, 215);
        internal static float Scale(float zoom, float dpi) => Math.Max(1, dpi / 96f) / Math.Max(.01f, zoom);
        internal static float HandleSize(float scale) => 8 * scale;
        internal static float HitRadius(float scale) => 8 * scale;
        internal static float OutlineWidth(float scale) => scale;
        // How far chrome paints past the stroke: padding, half a handle and its outline.
        internal static float Reach(float scale) => 8 * scale;
        internal static RectangleF Bounds(DrawShape shape, float scale, float baseWidth = 8)
        {
            RectangleF bounds = AnnotationGeometry.BoundaryBounds(shape);
            float padding = 3 * scale + (shape.StrokeVisible ? StyleValidation.EffectiveWidth(baseWidth, shape.ThicknessMultiplier) / 2 : 0);
            bounds.Inflate(padding, padding);
            return bounds;
        }
        internal static PointF[] Handles(DrawShape shape, float scale)
        {
            if (shape is TextShape) return TextShape.BoxHandles(Bounds(shape, scale));
            if (shape is FrameShape || shape is EllipseShape)
            {
                var corners = TextShape.BoxHandles(Bounds(shape, scale));
                return new[] { corners[0], corners[1], corners[2], corners[3] };
            }
            // Open/vertex-based geometry retains its editable vertices, including interior vertices.
            return shape.EditHandles;
        }
        internal static Cursor CursorFor(DrawShape shape, int handle)
        {
            if (shape is TextShape && TextShape.IsSideHandle(handle)) return Cursors.SizeWE;
            if ((shape is TextShape || shape is FrameShape || shape is EllipseShape) && handle >= 0 && handle < 4)
                return handle % 2 == 0 ? Cursors.SizeNWSE : Cursors.SizeNESW;
            return Cursors.Cross;
        }
    }
}
