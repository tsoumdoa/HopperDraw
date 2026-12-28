using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace hopperdraw
{
    internal static class ShapeRenderer
    {
        internal static bool ValidPoints(PointF[] points)
        {
            foreach (var point in points)
                if (!ShapeSerializer.ValidCoordinate(point.X) || !ShapeSerializer.ValidCoordinate(point.Y)) return false;
            return true;
        }

        // Stored texts that are open in the inline editor: the editor and its frame stand in for them, so the
        // old text and its selection outline must not show through around a restyled or shorter edit.
        internal static readonly HashSet<Guid> EditingText = new HashSet<Guid>();
        internal static bool Editing(DrawShape shape) => EditingText.Count > 0 && shape is TextShape && EditingText.Contains(shape.PersistentId);

        // Final shared boundary for persisted and preview paint. Mutable model styles are untrusted.
        internal static void Render(Graphics graphics, DrawShape shape, Color baseColor, float baseWidth, PointF? hatchAnchor = null)
        {
            try
            {
                if (shape is OpaqueShape || Editing(shape)) return;
                if (!ValidPoints(shape.GetPoints())) return;
                float width = StyleValidation.EffectiveWidth(baseWidth, shape.ThicknessMultiplier);
                var boundary = AnnotationGeometry.BorrowBoundary(shape, out var boundaryBounds);
                HatchRenderer.Paint(graphics, shape, boundary, boundaryBounds, hatchAnchor);
                if (shape.StrokeVisible && boundary.PointCount > 0 && StrokeIntersectsClip(graphics, shape, width))
                    using (var pen = new Pen(shape.OverrideColor ?? baseColor, width))
                    {
                        pen.DashStyle = StyleValidation.SafeDash(shape.LineType);
                        if (AnnotationGeometry.Clouded(shape)) pen.LineJoin = LineJoin.Round; // No spikes where lobes meet.
                        graphics.DrawPath(pen, boundary);
                        if (shape.HasHeads)
                        {
                            pen.DashStyle = DashStyle.Solid; pen.LineJoin = LineJoin.Round; pen.StartCap = pen.EndCap = LineCap.Round;
                            foreach (var head in AnnotationGeometry.Heads(shape)) graphics.DrawLines(pen, head);
                        }
                    }
                if (shape is TextShape text) TextLayoutService.Paint(graphics, text, baseColor);
            }
            catch (Exception ex)
            {
                // GDI+ can reject finite degenerate geometry. One annotation must not break GH paint.
                System.Diagnostics.Debug.WriteLine("HopperDraw paint skipped: " + ex.Message);
            }
        }

        // Everything Render can touch, from the outline's bounds and half the stroke width. A mitred join may reach ten
        // times that far (GDI+'s default limit) at any sharp corner, which includes the ends of a long thin ellipse.
        // Glyphs of unwrapped text may overhang their layout as far as TextLayoutService clips them.
        internal static RectangleF PaintBounds(DrawShape shape, RectangleF outline, float half)
        {
            bool sharp = !(AnnotationGeometry.Clouded(shape) || shape is LineShape || TryAxisAlignedRect(shape, out _));
            float reach = sharp ? 10 * half : half;
            if (shape is TextShape text && !text.BoxWidth.HasValue) reach = Math.Max(reach, TextLayoutService.Overhang(text));
            return RectangleF.Inflate(outline, reach, reach);
        }

        private static bool StrokeIntersectsClip(Graphics g, DrawShape shape, float width)
        {
            if (!TryAxisAlignedRect(shape, out var rect)) return true;
            var clip = g.VisibleClipBounds;
            if (float.IsNaN(clip.X) || float.IsInfinity(clip.X) ||
                float.IsNaN(clip.Y) || float.IsInfinity(clip.Y) ||
                float.IsNaN(clip.Width) || float.IsInfinity(clip.Width) ||
                float.IsNaN(clip.Height) || float.IsInfinity(clip.Height))
                return true;
            if (clip.Width <= 0 || clip.Height <= 0) return false;
            // A cloud turns its corners, and dips between lobes, inside the rectangle.
            float inset = AnnotationGeometry.Clouded(shape) ? RevisionCloud.Inset(AnnotationGeometry.BoundaryPoints(shape), shape.CloudSize) : 0;
            float margin = inset + width * 0.5f + 2f / Math.Max(0.01f, HatchRenderer.ScreenScale(g));
            var inner = RectangleF.Inflate(rect, -margin, -margin);
            return !(inner.Width > 0 && inner.Height > 0 && inner.Contains(clip));
        }

        private static bool TryAxisAlignedRect(DrawShape shape, out RectangleF rect)
        {
            if (shape is TextShape)
            {
                rect = shape.LayoutBounds;
                return rect.Width > 0 && rect.Height > 0;
            }
            if (shape is FrameShape frame)
            {
                var p0 = frame.TopLeft.ToPointF();
                var p1 = frame.TopRight.ToPointF();
                var p2 = frame.BottomRight.ToPointF();
                var p3 = frame.BottomLeft.ToPointF();
                bool hv = p0.Y == p1.Y && p1.X == p2.X && p2.Y == p3.Y && p3.X == p0.X;
                bool vh = p0.X == p1.X && p1.Y == p2.Y && p2.X == p3.X && p3.Y == p0.Y;
                if (hv || vh)
                {
                    float left = Math.Min(p0.X, p2.X), right = Math.Max(p0.X, p2.X);
                    float top = Math.Min(p0.Y, p2.Y), bottom = Math.Max(p0.Y, p2.Y);
                    rect = RectangleF.FromLTRB(left, top, right, bottom);
                    return rect.Width > 0 && rect.Height > 0;
                }
            }
            rect = RectangleF.Empty;
            return false;
        }

        internal static void Ghost(Graphics g, DrawShape shape, Color basis, float scale)
        {
            try
            {
                if (shape is OpaqueShape || Editing(shape) || shape.HasPaint(basis) || !ValidPoints(shape.GetPoints())) return;
                var path = AnnotationGeometry.BorrowBoundary(shape, out _);
                if (path.PointCount > 0)
                    using (var pen = new Pen(Color.FromArgb(150, 100, 100, 100), scale) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                        g.DrawPath(pen, path);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw ghost skipped: " + ex.Message); }
        }

        internal static void Outline(Graphics g, DrawShape shape, float scale)
        {
            if (shape is OpaqueShape || Editing(shape)) return;
            var box = SelectionChrome.Bounds(shape, scale);
            using (var pen = new Pen(SelectionChrome.Blue, SelectionChrome.OutlineWidth(scale)))
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
        }

        internal static void Handles(Graphics graphics, DrawShape shape, float scale)
        {
            try
            {
                if (Editing(shape)) return;
                var points = SelectionChrome.Handles(shape, scale);
                if (points.Length == 0 || !ValidPoints(points)) return;
                Outline(graphics, shape, scale);
                using (var matrix = graphics.Transform)
                {
                    float reach = SelectionChrome.Reach(scale);
                    var clip = RectangleF.Inflate(graphics.VisibleClipBounds, reach, reach);
                    points = Array.FindAll(points, clip.Contains);
                    if (points.Length == 0) return;
                    var stamp = HandleStamp((float)Math.Round(scale * HatchRenderer.ScreenScale(graphics), 2));
                    matrix.TransformPoints(points);
                    graphics.ResetTransform();
                    try
                    {
                        foreach (var p in points)
                            graphics.DrawImage(stamp, (int)Math.Round(p.X) - stamp.Width / 2, (int)Math.Round(p.Y) - stamp.Height / 2, stamp.Width, stamp.Height);
                    }
                    finally { graphics.Transform = matrix; }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw handles skipped: " + ex.Message); }
        }

        // One handle, prerendered around the centre pixel at `scale` device pixels per logical pixel. A pen stroke can show
        // hundreds of them, and a stamp costs a fraction of a rounded path.
        private static Bitmap _stamp;
        private static float _stampScale;
        private static Bitmap HandleStamp(float scale)
        {
            if (_stamp != null && _stampScale == scale) return _stamp;
            float half = SelectionChrome.HandleSize(scale) / 2, diameter = 2 * scale;
            int centre = (int)Math.Ceiling(half + scale) + 1;
            var stamp = new Bitmap(2 * centre + 1, 2 * centre + 1, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(stamp))
            using (var path = new GraphicsPath())
            using (var pen = new Pen(SelectionChrome.Blue, SelectionChrome.OutlineWidth(scale)))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.TranslateTransform(centre, centre);
                path.AddArc(-half, -half, diameter, diameter, 180, 90);
                path.AddArc(half - diameter, -half, diameter, diameter, 270, 90);
                path.AddArc(half - diameter, half - diameter, diameter, diameter, 0, 90);
                path.AddArc(-half, half - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                g.FillPath(Brushes.White, path);
                g.DrawPath(pen, path);
            }
            _stamp?.Dispose();
            _stamp = stamp; _stampScale = scale;
            return stamp;
        }
    }
}
