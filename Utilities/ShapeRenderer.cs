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
                using (var boundary = AnnotationGeometry.Boundary(shape))
                {
                    HatchRenderer.Paint(graphics,shape,boundary);
                    if (shape.StrokeVisible)
                        using (var pen = new Pen(shape.OverrideColor ?? baseColor, width))
                        {
                            pen.DashStyle = StyleValidation.SafeDash(shape.LineType);
                            if (boundary.PointCount > 0) graphics.DrawPath(pen,boundary);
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

        internal static void Ghost(Graphics g, DrawShape shape, Color basis, float scale)
        {
            try
            {
                if (shape is OpaqueShape || Editing(shape) || shape.HasPaint(basis) || !ValidPoints(shape.GetPoints())) return;
                using(var path=AnnotationGeometry.Boundary(shape))
                using(var pen=new Pen(Color.FromArgb(150,100,100,100),scale) { DashStyle=System.Drawing.Drawing2D.DashStyle.Dash })
                    if(path.PointCount>0) g.DrawPath(pen,path);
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
            using(var boundary=AnnotationGeometry.Boundary(shape))
            {
                if(boundary.PointCount==0) return;
                bool ghost=!shape.StrokeVisible && !shape.VisibleFill;
                using(var pen=new Pen(Color.FromArgb(110,30,150,80),(ghost?1:3)*scale))
                {
                    if(ghost) pen.DashStyle=System.Drawing.Drawing2D.DashStyle.Dash;
                    g.DrawPath(pen,boundary);
                }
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
