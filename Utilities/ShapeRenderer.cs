using System;
using System.Collections.Generic;
using System.Drawing;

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
        private static bool Editing(DrawShape shape) => EditingText.Count > 0 && shape is TextShape && EditingText.Contains(shape.PersistentId);

        // Final shared boundary for persisted and preview paint. Mutable model styles are untrusted.
        internal static void Render(Graphics graphics, DrawShape shape, Color baseColor, float baseWidth)
        {
            try
            {
                if (shape is OpaqueShape || Editing(shape)) return;
                if (!ValidPoints(shape.GetPoints())) return;
                float width = StyleValidation.EffectiveWidth(baseWidth, shape.ThicknessMultiplier);
                var boundary = AnnotationGeometry.BorrowBoundary(shape, out var boundaryBounds);
                HatchRenderer.Paint(graphics, shape, boundary, boundaryBounds);
                if (shape.StrokeVisible && boundary.PointCount > 0 && StrokeIntersectsClip(graphics, shape, width))
                    using (var pen = new Pen(shape.OverrideColor ?? baseColor, width))
                    {
                        pen.DashStyle = StyleValidation.SafeDash(shape.LineType);
                        graphics.DrawPath(pen, boundary);
                    }
                if (shape is TextShape text) TextLayoutService.Paint(graphics, text, baseColor);
            }
            catch (Exception ex)
            {
                // GDI+ can reject finite degenerate geometry. One annotation must not break GH paint.
                System.Diagnostics.Debug.WriteLine("HopperDraw paint skipped: " + ex.Message);
            }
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
            float margin = width * 0.5f + 2f / Math.Max(0.01f, HatchRenderer.ScreenScale(g));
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

        internal static void Outline(Graphics g, DrawShape shape, bool selected, float scale)
        {
            if (shape is OpaqueShape || Editing(shape)) return;
            if (selected)
            {
                var box = SelectionChrome.Bounds(shape,scale);
                using(var pen=new Pen(SelectionChrome.Blue,SelectionChrome.OutlineWidth(scale)))
                    g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);
                return;
            }
            var boundary = AnnotationGeometry.BorrowBoundary(shape, out _);
            if (boundary.PointCount == 0) return;
            bool ghost = !shape.StrokeVisible && !shape.VisibleFill;
            using (var pen = new Pen(Color.FromArgb(110, 30, 150, 80), (ghost ? 1 : 3) * scale))
            {
                if (ghost) pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                g.DrawPath(pen, boundary);
            }
        }

        internal static void Handles(Graphics graphics, DrawShape shape, int hoveredPoint, bool selected, float scale, bool drawOutline = true)
        {
            try
            {
                if (Editing(shape)) return;
                var points = SelectionChrome.Handles(shape,scale);
                if (!ValidPoints(points)) return;
                if (drawOutline) Outline(graphics,shape,selected,scale);
                float size = SelectionChrome.HandleSize(scale);
                using (var brush = new SolidBrush(selected ? Color.White : Color.FromArgb(100, 0, 120, 215)))
                using (var pen = new Pen(SelectionChrome.Blue, SelectionChrome.OutlineWidth(scale)))
                {
                    for (int i = 0; i < points.Length; i++)
                    {
                        if (!selected && i != hoveredPoint) continue;
                        var pt = points[i];
                        using(var path=RoundedHandle(new RectangleF(pt.X-size/2,pt.Y-size/2,size,size),2*scale))
                        {
                            graphics.FillPath(brush,path);
                            graphics.DrawPath(pen,path);
                        }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw handles skipped: " + ex.Message); }
        }
        private static System.Drawing.Drawing2D.GraphicsPath RoundedHandle(RectangleF box,float diameter)
        {
            var path=new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(box.Left,box.Top,diameter,diameter,180,90);
            path.AddArc(box.Right-diameter,box.Top,diameter,diameter,270,90);
            path.AddArc(box.Right-diameter,box.Bottom-diameter,diameter,diameter,0,90);
            path.AddArc(box.Left,box.Bottom-diameter,diameter,diameter,90,90);
            path.CloseFigure(); return path;
        }
    }
}
