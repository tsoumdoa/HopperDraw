using System.Collections.Generic;
using System.Drawing;
using Rhino.Geometry;

namespace hopperdraw
{
    public class PolylineShape : DrawShape
    {
        public List<Point3d> Points { get; set; } = new List<Point3d>();
        public bool Closed { get; set; } = false;

        public PolylineShape() { }
        public PolylineShape(List<Point3d> points, bool closed = false) { Points = points; Closed = closed; }

        protected override int ShapeType => 1;

        public override void Render(Graphics g, Pen pen, float thickness) =>
            AnnotationGeometry.DrawBoundary(this, g, pen);

        public override (bool hit, int pointIndex) HitTest(PointF pt, float tolerance, float thickness) =>
            AnnotationGeometry.HitWithHandles(this, pt, tolerance, thickness);

        public override PointF[] GetPoints() => Points.ToPointFArray();

        public override void Move(double dx, double dy)
        {
            for (int i = 0; i < Points.Count; i++)
                Points[i] = new Point3d(Points[i].X + dx, Points[i].Y + dy, 0);
        }

        public override void MovePoint(int pointIndex, Point3d newPos)
        {
            if (pointIndex >= 0 && pointIndex < Points.Count)
                Points[pointIndex] = newPos;
        }

        public override DrawShape Clone()
        {
            var clone = new PolylineShape(new List<Point3d>(Points), Closed)
            {
                Id = NextId()
            };
            CopyStyleTo(clone);
            CopyArchiveStateTo(clone);
            return clone;
        }
    }
}
