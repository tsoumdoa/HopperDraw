using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace hopperdraw
{
    // One normalized monoline path source for menu, cursor and style bar.
    internal static class ToolGlyph
    {
        internal static GraphicsPath Path(int tool)
        {
            var p=new GraphicsPath();
            switch(tool)
            {
                case -1: p.AddPolygon(new[]{new PointF(3,2),new PointF(12,9),new PointF(8,9),new PointF(6,14)}); break;
                case 0: p.AddLine(4,12,12,4); p.StartFigure(); p.AddEllipse(2,10,4,4); p.StartFigure(); p.AddEllipse(10,2,4,4); break;
                case 1: p.AddLines(new[]{new PointF(2,12),new PointF(6,4),new PointF(10,11),new PointF(14,5)}); break;
                case 2: p.AddRectangle(new RectangleF(2,3,12,10)); break;
                case 3: p.AddBezier(2,12,4,-2,11,19,14,3); break;
                case 4:
                    p.AddPolygon(new[]{new PointF(2,14),new PointF(3,10),new PointF(11,2),new PointF(14,5),new PointF(6,13)});
                    p.StartFigure(); p.AddLine(9,4,12,7); break;
                case 5: p.AddLine(3,3,13,3); p.StartFigure(); p.AddLine(8,3,8,14); break;
                case 6: p.AddEllipse(new RectangleF(2,3,12,10)); break;
                case 7:
                    p.AddBezier(3,12,-1,11,0,7,3,6); p.AddBezier(3,6,2,2,6,1,8,3);
                    p.AddBezier(8,3,11,0,15,3,13,6); p.AddBezier(13,6,17,7,16,12,13,12);
                    p.AddBezier(13,12,12,15,8,15,7,13); p.AddBezier(7,13,5,15,2,15,3,12); p.CloseFigure(); break;
                case 8: p.AddLine(3,13,13,3); p.StartFigure(); p.AddLines(new[]{new PointF(6.5f,3),new PointF(13,3),new PointF(13,9.5f)}); break;
                default: throw new ArgumentOutOfRangeException(nameof(tool));
            }
            return p;
        }
        // Padlock on the same 16-unit grid and pen as the tools. Unlocked lifts the shackle clear of the body on one side.
        internal static GraphicsPath LockPath(bool locked)
        {
            var p=new GraphicsPath(); float lift=locked ? 0 : 1.75f;
            p.AddLine(5.25f,locked ? 7.5f : 5.25f,5.25f,5-lift);
            p.AddArc(5.25f,2.25f-lift,5.5f,5.5f,180,180);
            p.AddLine(10.75f,5-lift,10.75f,7.5f);
            p.StartFigure();
            const float l=3,t=7.5f,r=13,b=14.5f,d=3;
            p.AddArc(l,t,d,d,180,90); p.AddArc(r-d,t,d,d,270,90); p.AddArc(r-d,b-d,d,d,0,90); p.AddArc(l,b-d,d,d,90,90);
            p.CloseFigure();
            return p;
        }
        internal static void Draw(Graphics g,int tool,RectangleF box,Color color,float width) { using(var path=Path(tool)) Stroke(g,path,box,color,width); }
        internal static void DrawLock(Graphics g,bool locked,RectangleF box,Color color,float width) { using(var path=LockPath(locked)) Stroke(g,path,box,color,width); }
        private static void Stroke(Graphics g,GraphicsPath path,RectangleF box,Color color,float width)
        {
            using(var matrix=new Matrix(box.Width/16,0,0,box.Height/16,box.X,box.Y))
            using(var pen=new Pen(color,width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            { path.Transform(matrix); g.DrawPath(pen,path); }
        }
        internal static Bitmap Bitmap(int tool,int size)
        {
            var b=new Bitmap(size,size);
            using(var g=Graphics.FromImage(b)) { g.SmoothingMode=SmoothingMode.AntiAlias; Draw(g,tool,new RectangleF(0,0,size,size),Color.FromArgb(48,48,48),Math.Max(1,size/16f)); }
            return b; // Owned by the caller, including menu items.
        }
    }
}
