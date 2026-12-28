using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace hopperdraw
{
    // Pure boundary decorator. Null means retain the plain outline. Self intersections deliberately get
    // no topology repair (nor quadratic intersection scan): safe, but not necessarily pretty.
    internal static class RevisionCloud
    {
        internal const int MaxArcs = 4000;
        // Lobe widths relative to their average, cycled along the outline: fixed, so a cloud never changes between paints.
        private static readonly double[] Lobes = { 1, .78, 1.2, .9, 1.28, .74, 1.1 };
        // Lobes grow with the outline as well as the chosen size, so small and large clouds both keep a cloud's
        // proportions. The two exponents sum to one: scaling a drawing scales its lobes.
        internal static double Step(double size, double perimeter) => .345 * Math.Pow(size, .6) * Math.Pow(perimeter, .4);
        // Running share of the side covered by the lobes before each one, the first being lobe number `first`.
        private static double[] Shares(int count, int first)
        {
            var shares = new double[count + 1];
            for (int i = 0; i < count; i++) shares[i + 1] = shares[i] + Lobes[(first + i) % Lobes.Length];
            for (int i = 1; i <= count; i++) shares[i] /= shares[count];
            return shares;
        }
        // The outline a clouded box follows: its corners are rounded away so that lobes turn them smoothly.
        internal static GraphicsPath Rounded(PointF[] corners, double size)
        {
            var path = new GraphicsPath(FillMode.Winding); int n = corners.Length;
            double radius = CornerRadius(corners, size);
            const double k = .5522847;
            for (int i = 0; i < n; i++)
            {
                PointF corner = corners[i], before = corners[(i + n - 1) % n], after = corners[(i + 1) % n];
                double a = Distance(corner, before), b = Distance(corner, after);
                if (a < 1e-7 || b < 1e-7) continue;
                PointF start = Lerp(corner, before, radius / a), end = Lerp(corner, after, radius / b);
                path.AddBezier(start, Lerp(start, corner, k), Lerp(end, corner, k), end); // Sides join on their own.
            }
            if (path.PointCount > 0) path.CloseFigure();
            return path;
        }
        // Limited by the lobe size, so large clouds keep most of their box: components sit in its corners.
        private static double CornerRadius(PointF[] corners, double size) =>
            Math.Min(3 * size, .45 * corners.Select((p, i) => Distance(p, corners[(i + 1) % corners.Length])).Min());
        // How far inside its box a clouded frame can still have outline: rounded corners, and lobes cutting across them.
        internal static float Inset(PointF[] corners, double size) => (float)(.3 * CornerRadius(corners, size) +
            Step(size, corners.Select((p, i) => Distance(p, corners[(i + 1) % corners.Length])).Sum()));
        private static double Distance(PointF a, PointF b) => Math.Sqrt(((double)b.X-a.X)*(b.X-a.X)+((double)b.Y-a.Y)*(b.Y-a.Y));
        private static PointF Lerp(PointF a, PointF b, double t) => new PointF((float)(a.X+((double)b.X-a.X)*t), (float)(a.Y+((double)b.Y-a.Y)*t));
        internal static GraphicsPath Decorate(GraphicsPath plain, PointF[] vertices, double size, bool curve)
        {
            if (double.IsNaN(size) || double.IsInfinity(size) || size <= 0) return null;
            GraphicsPath result = null;
            try
            {
                if (curve) using (var flat = (GraphicsPath)plain.Clone()) { flat.Flatten(null, .2f); vertices = flat.PathPoints; }
                var loop = new List<PointF>();
                foreach (var p in vertices) if (loop.Count == 0 || p != loop[loop.Count-1]) loop.Add(p);
                if (loop.Count > 1 && loop[0] == loop[loop.Count-1]) loop.RemoveAt(loop.Count-1);
                if (loop.Count < 3 || !ShapeRenderer.ValidPoints(loop.ToArray())) return null;
                // Local coordinates avoid cancellation in large, translated drawings.
                double area = 0, extent = 0, perimeter = 0; var origin = loop[0];
                var lengths = new double[loop.Count];
                for (int i=0;i<loop.Count;i++)
                {
                    var a=loop[i]; var b=loop[(i+1)%loop.Count];
                    area += ((double)a.X-origin.X)*((double)b.Y-origin.Y)-((double)b.X-origin.X)*((double)a.Y-origin.Y);
                    extent = Math.Max(extent,Distance(origin,a));
                    perimeter += lengths[i] = Distance(a,b);
                }
                if (Math.Abs(area) <= extent*extent*1e-10 || perimeter <= 1e-7) return null;
                double step = Math.Max(Step(size, perimeter), perimeter/MaxArcs);
                List<PointF> chords = null;
                if (!curve)
                {
                    if (loop.Count > MaxArcs) return null;
                    // Bound doubles before converting to int, even for subnormal requested sizes.
                    while (lengths.Sum(len => Math.Max(1,Math.Round(len/step,MidpointRounding.AwayFromZero))) > MaxArcs) step *= 1.1;
                    chords = new List<PointF>();
                    for (int i=0;i<loop.Count;i++)
                    {
                        int count=(int)Math.Max(1,Math.Round(lengths[i]/step,MidpointRounding.AwayFromZero));
                        var shares = Shares(count, chords.Count);
                        for (int j=0;j<count;j++) chords.Add(Lerp(loop[i],loop[(i+1)%loop.Count],shares[j]));
                    }
                }
                else
                {
                    var cumulative = new double[loop.Count+1];
                    for (int i=0;i<loop.Count;i++) cumulative[i+1]=cumulative[i]+lengths[i];
                    PointF At(double d)
                    {
                        if (d >= perimeter) return loop[0];
                        int index=Array.BinarySearch(cumulative,d);
                        if (index<0) index=~index-1;
                        return Lerp(loop[index],loop[(index+1)%loop.Count],(d-cumulative[index])/lengths[index]);
                    }
                    // A lobe may cut a bend by half its width, but never skip the end of a thin shape.
                    double shortSide=Math.Min(loop.Max(p=>p.X)-loop.Min(p=>p.X),loop.Max(p=>p.Y)-loop.Min(p=>p.Y));
                    double tolerance=Math.Min(step/2,.3*shortSide);
                    // Reflow with a larger effective step if bend subdivisions would exhaust the budget.
                    for (int attempt=0;attempt<64;attempt++,step*=1.5,tolerance*=1.5)
                    {
                        chords=new List<PointF>();
                        int count=(int)Math.Max(6,Math.Min(MaxArcs,Math.Round(perimeter/step,MidpointRounding.AwayFromZero)));
                        var shares=Shares(count,0);
                        bool Add(double start,double end,int depth)
                        {
                            var a=At(start); var b=At(end); double deviation=0;
                            // Test every flattened vertex in this interval, not just its midpoint: an S bend
                            // can cross the chord at the midpoint and still cut far across the base spline.
                            int first=Array.BinarySearch(cumulative,start); if(first<0) first=~first;
                            for(int k=first;k<cumulative.Length && cumulative[k]<end;k++)
                                deviation=Math.Max(deviation,GeometryUtilities.DistanceToSegment(At(cumulative[k]),a,b));
                            if (deviation>tolerance && depth<24)
                            {
                                double mid=(start+end)/2;
                                return Add(start,mid,depth+1) && Add(mid,end,depth+1);
                            }
                            if(chords.Count>=MaxArcs) return false;
                            chords.Add(a); return true;
                        }
                        bool fits=true;
                        for(int i=0;i<count && fits;i++) fits=Add(perimeter*shares[i],perimeter*shares[i+1],0);
                        if(fits) break;
                        chords=null;
                    }
                }
                if (chords == null || chords.Count < 3) return null;
                result=new GraphicsPath(FillMode.Winding);
                for(int i=0;i<chords.Count;i++) Arc(result,chords[i],chords[(i+1)%chords.Count],area>0 ? 1 : -1);
                if(result.PointCount==0) { result.Dispose(); return null; }
                result.CloseFigure(); return result;
            }
            catch (Exception ex)
            {
                result?.Dispose();
                System.Diagnostics.Debug.WriteLine("HopperDraw cloud retained plain boundary: "+ex.Message);
                return null;
            }
        }
        // Fixed 150 degree circular arc, represented by two 75 degree cubics. Positive shoelace area is
        // visually clockwise in Y-down, hence its outward normal is (dy,-dx).
        private static void Arc(GraphicsPath path,PointF a,PointF b,int orientation)
        {
            double length=Distance(a,b); if(length<1e-7) return;
            double ux=((double)b.X-a.X)/length, uy=((double)b.Y-a.Y)/length;
            double nx=uy*orientation, ny=-ux*orientation, angle=75*Math.PI/180;
            double radius=length/(2*Math.Sin(angle)), height=radius*(1-Math.Cos(angle));
            double k=4.0/3*Math.Tan(angle/4)*radius;
            PointF P(double x,double y) => new PointF((float)x,(float)y);
            var apex=P(((double)a.X+b.X)/2+nx*height,((double)a.Y+b.Y)/2+ny*height);
            var c1=P(a.X+k*(ux*Math.Cos(angle)+nx*Math.Sin(angle)),a.Y+k*(uy*Math.Cos(angle)+ny*Math.Sin(angle)));
            var c2=P(apex.X-k*ux,apex.Y-k*uy);
            var c3=P(apex.X+k*ux,apex.Y+k*uy);
            var c4=P(b.X-k*(ux*Math.Cos(angle)-nx*Math.Sin(angle)),b.Y-k*(uy*Math.Cos(angle)-ny*Math.Sin(angle)));
            path.AddBezier(a,c1,c2,apex); path.AddBezier(apex,c3,c4,b);
        }
    }
}
