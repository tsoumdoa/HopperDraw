using System;
using System.Drawing;
using Rhino.Geometry;

namespace hopperdraw
{
    // Axis-aligned ellipse: two opposite corners define its box; the four edit handles resize it.
    public sealed class EllipseShape : DrawShape
    {
        public Point3d TopLeft { get; private set; }
        public Point3d BottomRight { get; private set; }

        public EllipseShape() { }
        public EllipseShape(Point3d a, Point3d b) { SetBounds(a,b); }
        protected override int ShapeType => 6;

        private void SetBounds(Point3d a, Point3d b)
        {
            TopLeft = new Point3d(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),0);
            BottomRight = new Point3d(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y),0);
        }
        public override PointF[] GetPoints() => new[] { TopLeft.ToPointF(), new PointF((float)BottomRight.X,(float)TopLeft.Y),
            BottomRight.ToPointF(), new PointF((float)TopLeft.X,(float)BottomRight.Y) };
        public override void Render(Graphics g, Pen pen, float thickness)
        {
            using (var boundary = AnnotationGeometry.Boundary(this))
                if (boundary.PointCount > 0) g.DrawPath(pen,boundary);
        }
        public override (bool hit, int pointIndex) HitTest(PointF pt, float tolerance, float thickness)
        {
            var points = GetPoints();
            for (int i=0;i<points.Length;i++) if (GeometryUtilities.Distance(pt,points[i]) <= tolerance) return (true,i);
            return (AnnotationGeometry.HitLeaf(this,pt,tolerance,thickness),-1);
        }
        public override void Move(double dx, double dy) => SetBounds(new Point3d(TopLeft.X+dx,TopLeft.Y+dy,0),
            new Point3d(BottomRight.X+dx,BottomRight.Y+dy,0));
        public override void MovePoint(int pointIndex, Point3d newPos)
        {
            if (pointIndex<0 || pointIndex>3) return;
            // Keep the opposite corner fixed, including when dragging across it. Use doubles for that anchor.
            var opposite = pointIndex==0 ? BottomRight : pointIndex==1 ? new Point3d(TopLeft.X,BottomRight.Y,0) :
                pointIndex==2 ? TopLeft : new Point3d(BottomRight.X,TopLeft.Y,0);
            SetBounds(opposite,newPos);
        }
        public override DrawShape Clone()
        {
            var clone = new EllipseShape(TopLeft,BottomRight) { Id = NextId() };
            CopyStyleTo(clone); CopyArchiveStateTo(clone); return clone;
        }
    }
}
