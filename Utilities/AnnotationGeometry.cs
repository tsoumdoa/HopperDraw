using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using Rhino.Geometry;

namespace hopperdraw
{
    // One source of stroke geometry for picking, window selection and feedback.
    internal static class AnnotationGeometry
    {
        // Flattened strokes are cached per leaf and rebuilt only when its control points/closure change, so hover
        // and picking do not rebuild a GraphicsPath for every shape on every mouse move.
        private sealed class StrokeCache { internal PointF[] Key; internal bool Closed; internal double CloudSize; internal PointF[] Stroke; internal RectangleF Bounds; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DrawShape, StrokeCache> Cache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<DrawShape, StrokeCache>();
        private static StrokeCache Leaf(DrawShape shape)
        {
            bool closed = shape.HasClosedBoundary;
            var cache = Cache.GetValue(shape, _ => new StrokeCache());
            if (cache.Key != null && cache.Closed == closed && cache.CloudSize.Equals(shape.CloudSize) && SamePoints(shape, cache.Key)) return cache;
            var points = BoundaryPoints(shape);
            cache.Key = points; cache.Closed = closed; cache.CloudSize = shape.CloudSize;
            cache.Stroke = points.Length < 2 || !ShapeRenderer.ValidPoints(points) ? null : Flatten(shape);
            cache.Bounds = Bounds(cache.Stroke);
            return cache;
        }
        // Public point lists can be edited in place, so compare their coordinates directly. Cache hits
        // allocate nothing and avoid PointF's boxed Equals used by Enumerable.SequenceEqual.
        private static bool SamePoints(DrawShape shape, PointF[] key)
        {
            bool At(int i, Point3d p) => key[i].X == (float)p.X && key[i].Y == (float)p.Y;
            if (shape is LineShape line) return key.Length == 2 && At(0, line.Start) && At(1, line.End);
            if (shape is FrameShape frame) return key.Length == 4 && At(0, frame.TopLeft) && At(1, frame.TopRight) &&
                At(2, frame.BottomRight) && At(3, frame.BottomLeft);
            if (shape is EllipseShape ellipse) return key.Length == 4 && At(0, ellipse.TopLeft) && At(2, ellipse.BottomRight);
            if (shape is TextShape text)
            {
                var b = text.LayoutBounds;
                return key.Length == 4 && key[0].X == b.Left && key[0].Y == b.Top && key[2].X == b.Right && key[2].Y == b.Bottom;
            }
            var points = shape is PolylineShape poly ? poly.Points : (shape as CurveShape)?.Points;
            if (points == null || key.Length != points.Count) return false;
            for (int i = 0; i < key.Length; i++) if (!At(i, points[i])) return false;
            return true;
        }
        internal static PointF[] BoundaryPoints(DrawShape shape)
        {
            if (!(shape is TextShape)) return shape.GetPoints();
            var b = shape.LayoutBounds;
            return new[] { new PointF(b.Left,b.Top), new PointF(b.Right,b.Top), new PointF(b.Right,b.Bottom), new PointF(b.Left,b.Bottom) };
        }
        private static RectangleF Bounds(PointF[] stroke)
        {
            if (stroke == null || stroke.Length == 0) return RectangleF.Empty;
            float minX = stroke.Min(p => p.X), minY = stroke.Min(p => p.Y), maxX = stroke.Max(p => p.X), maxY = stroke.Max(p => p.Y);
            return RectangleF.FromLTRB(minX, minY, maxX, maxY);
        }
        internal static IEnumerable<PointF[]> Strokes(DrawShape shape)
        {
            if (shape is OpaqueShape) yield break;
            var cached = Leaf(shape).Stroke;
            if (cached != null) yield return cached;
            foreach (var head in Heads(shape)) yield return head;
        }
        // Arrowheads as open chevrons (wing, tip, wing) on the ends of the line, part of its outline for picking and bounds.
        // They scale with the stroke, but take at most half of the segment (or curve) they end.
        internal static IEnumerable<PointF[]> Heads(DrawShape shape)
        {
            if (!shape.HasHeads || !shape.StrokeVisible) yield break;
            var stroke = Leaf(shape).Stroke;
            if (stroke == null) yield break;
            float size = HeadSize(shape);
            foreach (bool end in new[] { false, true })
            {
                if (!(end ? shape.EndHead : shape.StartHead)) continue;
                var head = Head(end ? stroke.Reverse().ToArray() : stroke, size, shape is CurveShape);
                if (head != null) yield return head;
            }
        }
        private static float HeadSize(DrawShape shape) => 8 + 3 * StyleValidation.EffectiveWidth(8, shape.ThicknessMultiplier);
        // The tip is stroke[0].
        private static PointF[] Head(PointF[] stroke, float size, bool curve)
        {
            var tip = stroke[0];
            int next = Array.FindIndex(stroke, p => p != tip);
            if (next < 0) return null;
            var back = stroke[next]; double length = GeometryUtilities.Distance(tip, back);
            if (curve)
            {
                length = 0;
                for (int i = 1; i < stroke.Length; i++) length += GeometryUtilities.Distance(stroke[i - 1], stroke[i]);
                // Aim along the chord under the head: a pen stroke's very last segment can point anywhere.
                double rest = .8 * Math.Min(size, length / 2);
                for (int i = 1; i < stroke.Length; i++)
                {
                    double step = GeometryUtilities.Distance(stroke[i - 1], stroke[i]);
                    if (step >= rest && step > 0)
                    {
                        double t = rest / step;
                        back = new PointF((float)(stroke[i - 1].X + t * (stroke[i].X - stroke[i - 1].X)), (float)(stroke[i - 1].Y + t * (stroke[i].Y - stroke[i - 1].Y)));
                        break;
                    }
                    rest -= step;
                }
            }
            double reach = Math.Min(size, length / 2), angle = Math.Atan2(back.Y - tip.Y, back.X - tip.X);
            PointF Wing(double turn) => new PointF((float)(tip.X + reach * Math.Cos(angle + turn)), (float)(tip.Y + reach * Math.Sin(angle + turn)));
            return new[] { Wing(-.5), tip, Wing(.5) };
        }
        internal static bool Clouded(DrawShape shape) => shape.SupportsCloud && shape.CloudSize > 0;
        internal const int MaxCachedPaths = 64;
        private sealed class PathEntry
        {
            internal PointF[] Key;
            internal bool Closed;
            internal double CloudSize;
            internal GraphicsPath Path;
            internal RectangleF Bounds;
            internal long Stamp;
        }
        private static readonly Dictionary<DrawShape, PathEntry> Paths = new Dictionary<DrawShape, PathEntry>();
        private static long _pathStamp;
        internal static int CachedPathCount => Paths.Count;
        internal static void ClearPathCache()
        {
            foreach (var entry in Paths.Values) entry.Path.Dispose();
            Paths.Clear();
        }
        private static void EvictOldestPath()
        {
            DrawShape lru = null;
            long minStamp = long.MaxValue;
            foreach (var kv in Paths)
            {
                if (kv.Value.Stamp < minStamp) { minStamp = kv.Value.Stamp; lru = kv.Key; }
            }
            if (lru != null) { Paths[lru].Path.Dispose(); Paths.Remove(lru); }
        }
        private static RectangleF SafePathBounds(GraphicsPath path, DrawShape shape)
        {
            if (path.PointCount == 0) return shape.LayoutBounds;
            try { return path.GetBounds(); }
            catch (Exception) { return shape.LayoutBounds; }
        }
        // Cached boundary paths are owned by AnnotationGeometry. Callers must NOT mutate or dispose the returned path.
        internal static GraphicsPath BorrowBoundary(DrawShape shape, out RectangleF bounds)
        {
            bool closed = shape.HasClosedBoundary;
            if (Paths.TryGetValue(shape, out var entry))
            {
                if (entry.Closed == closed && entry.CloudSize.Equals(shape.CloudSize) && SamePoints(shape, entry.Key))
                {
                    entry.Stamp = ++_pathStamp;
                    bounds = entry.Bounds;
                    return entry.Path;
                }
                var rebuilt = BuildBoundary(shape, true, out var key);
                var rebuiltBounds = SafePathBounds(rebuilt, shape);
                entry.Path.Dispose();
                entry.Key = key;
                entry.Closed = closed;
                entry.CloudSize = shape.CloudSize;
                entry.Path = rebuilt;
                entry.Bounds = rebuiltBounds;
                entry.Stamp = ++_pathStamp;
                bounds = rebuiltBounds;
                return rebuilt;
            }
            if (Paths.Count >= MaxCachedPaths) EvictOldestPath();
            var path = BuildBoundary(shape, true, out var points);
            bounds = SafePathBounds(path, shape);
            Paths[shape] = new PathEntry
            {
                Key = points,
                Closed = closed,
                CloudSize = shape.CloudSize,
                Path = path,
                Bounds = bounds,
                Stamp = ++_pathStamp
            };
            return path;
        }
        internal static RectangleF BoundaryBounds(DrawShape shape)
        {
            BorrowBoundary(shape, out var bounds);
            foreach (var head in Heads(shape)) bounds = RectangleF.Union(bounds, Bounds(head));
            return bounds;
        }
        // Every consumer uses the identical GDI+ cardinal spline and winding rule. cloud=false: the base outline
        // under a revision cloud (its real vertices/spline), for membership tests that must ignore the scallops.
        internal static GraphicsPath Boundary(DrawShape shape, bool cloud = true)
        {
            if (!cloud) return BuildBoundary(shape, false, out _);
            var cached = BorrowBoundary(shape, out _);
            return cached.PointCount == 0 ? new GraphicsPath(FillMode.Winding) : (GraphicsPath)cached.Clone();
        }
        private static GraphicsPath BuildBoundary(DrawShape shape, bool cloud, out PointF[] points)
        {
            var path = new GraphicsPath(FillMode.Winding);
            try
            {
                points = BoundaryPoints(shape);
                if (points.Length < 2 || !ShapeRenderer.ValidPoints(points)) return path;
                if (shape is EllipseShape)
                {
                    var box = shape.LayoutBounds;
                    if (box.Width > 0 && box.Height > 0) path.AddEllipse(box);
                    else path.AddLine(points[0], points[2]);
                }
                else if (shape is CurveShape curve)
                {
                    if (curve.Closed && points.Length > 2) path.AddClosedCurve(points, .5f);
                    else path.AddCurve(points, .5f);
                }
                else if (shape.HasClosedBoundary && points.Length > 2) path.AddPolygon(points);
                else path.AddLines(points);
                if (cloud && Clouded(shape))
                {
                    GraphicsPath decorated;
                    if (shape is FrameShape)
                        using (var rounded = RevisionCloud.Rounded(points, shape.CloudSize)) decorated = RevisionCloud.Decorate(rounded, points, shape.CloudSize, true);
                    else decorated = RevisionCloud.Decorate(path, points, shape.CloudSize, shape is CurveShape || shape is EllipseShape);
                    if (decorated != null) { path.Dispose(); return decorated; }
                }
                return path;
            }
            catch
            {
                path.Dispose();
                throw;
            }
        }

        internal static void DrawBoundary(DrawShape shape, Graphics graphics, Pen pen)
        {
            var boundary = BorrowBoundary(shape, out _);
            if (boundary.PointCount > 0) graphics.DrawPath(pen, boundary);
        }

        private static PointF[] Flatten(DrawShape shape, bool cloud = true)
        {
            using (var path = Boundary(shape, cloud))
            {
                path.Flatten(null, .2f);
                var stroke = path.PathPoints;
                if (stroke.Length > 0 && (path.PathTypes.Last() & 128) != 0) stroke = stroke.Concat(new[] { stroke[0] }).ToArray();
                return stroke;
            }
        }
        // Non-zero winding over the cached flattened boundary: the same winding rule and geometry as paint,
        // without rebuilding a GraphicsPath on every hover/pick.
        internal static bool Interior(DrawShape shape, PointF point) => (shape is TextShape || shape.VisibleFill) && Interior(Leaf(shape), point);
        private static bool Interior(StrokeCache leaf, PointF p)
        {
            var s = leaf.Stroke; var b = leaf.Bounds;
            if (s == null || s.Length < 3 || p.X < b.Left || p.X > b.Right || p.Y < b.Top || p.Y > b.Bottom) return false;
            int winding = 0;
            for (int i = 0; i < s.Length; i++)
            {
                var a = s[i]; var c = s[(i + 1) % s.Length];
                double cross = (double)(c.X - a.X) * (p.Y - a.Y) - (double)(p.X - a.X) * (c.Y - a.Y);
                if (a.Y <= p.Y) { if (c.Y > p.Y && cross > 0) winding++; }
                else if (c.Y <= p.Y && cross < 0) winding--;
            }
            return winding != 0;
        }
        // interior=false: backdrop layer (DrawOrder 0) is picked by its outline only, so GH window selection can start over it.
        internal static bool Hit(DrawShape shape, PointF point, float tolerance, float width, bool interior = true)
        {
            if (shape is OpaqueShape) return false;
            return HitLeaf(shape,point,tolerance,StyleValidation.EffectiveWidth(width,shape.ThicknessMultiplier),interior);
        }
        internal static (bool hit, int pointIndex) HitWithHandles(DrawShape shape, PointF point, float tolerance, float effectiveWidth)
        {
            var points = shape.GetPoints();
            for (int i = 0; i < points.Length; i++)
                if (GeometryUtilities.Distance(point, points[i]) <= tolerance) return (true, i);
            return (HitLeaf(shape, point, tolerance, effectiveWidth), -1);
        }

        // Public shape HitTest receives an already-effective width; controller picking receives a base width.
        internal static bool HitLeaf(DrawShape shape, PointF point, float tolerance, float effectiveWidth, bool interior = true)
        {
            var leaf = Leaf(shape);
            if (leaf.Stroke == null) return false;
            float reach = tolerance + (shape.StrokeVisible ? effectiveWidth / 2 : 0);
            var b = leaf.Bounds; float far = reach + (shape.HasHeads ? HeadSize(shape) : 0);
            if (point.X < b.Left - far || point.X > b.Right + far || point.Y < b.Top - far || point.Y > b.Bottom + far) return false;
            foreach (var head in Heads(shape)) if (Near(head, point, reach)) return true;
            return interior && (shape is TextShape || shape.VisibleFill) && Interior(leaf, point) || Near(leaf.Stroke, point, reach);
        }
        private static bool Near(PointF[] s, PointF point, float reach)
        {
            for (int i = 1; i < s.Length; i++)
                if (GeometryUtilities.DistanceToSegment(point, s[i - 1], s[i]) <= reach) return true;
            return false;
        }
        // cloud=false tests the base outline of clouded shapes (GH group membership: a cloud drawn around components
        // follows their group even when its scallops reach past the group's edge). Only meaningful for windows.
        internal static bool InRectangle(DrawShape shape, RectangleF rect, bool crossing, float baseWidth = 0, bool interior = true, bool cloud = true)
        {
            float half=baseWidth<=0 || !shape.StrokeVisible ? 0 : StyleValidation.EffectiveWidth(baseWidth,shape.ThicknessMultiplier)/2;
            if (shape is TextShape && !(cloud && Clouded(shape)))
            {
                var bounds = shape.LayoutBounds; bounds.Inflate(half, half);
                if (!crossing) return rect.Contains(bounds);
                if (!rect.IntersectsWith(bounds) && !rect.Contains(bounds)) return false;
                // Backdrop layer: a crossing window lying wholly inside the box does not touch its edges.
                return interior || !(rect.Left > bounds.Left && rect.Right < bounds.Right && rect.Top > bounds.Top && rect.Bottom < bounds.Bottom);
            }
            if (!crossing && (rect.Width<2*half || rect.Height<2*half)) return false;
            if (crossing && interior && new[] { new PointF(rect.Left,rect.Top), new PointF(rect.Right,rect.Top), new PointF(rect.Right,rect.Bottom), new PointF(rect.Left,rect.Bottom) }.Any(p => Interior(shape,p))) return true;
            rect.Inflate(crossing?half:-half,crossing?half:-half);
            var strokes = cloud || !Clouded(shape) ? Strokes(shape).ToArray() : PlainStroke(shape);
            if (strokes.Length == 0) return false;
            if (!crossing) return strokes.All(s => s.All(p => Inside(rect, p)));
            return strokes.Any(s => s.Any(p => Inside(rect, p)) || Enumerable.Range(1, s.Length - 1).Any(i => Intersects(rect, s[i - 1], s[i])));
        }
        private static PointF[][] PlainStroke(DrawShape shape)
        {
            var points = BoundaryPoints(shape);
            return points.Length < 2 || !ShapeRenderer.ValidPoints(points) ? new PointF[0][] : new[] { Flatten(shape, false) };
        }
        private static bool Inside(RectangleF r, PointF p) => p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom;
        private static bool Intersects(RectangleF r, PointF a, PointF b)
        {
            float lo = 0, hi = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            return Clip(-dx, a.X-r.Left, ref lo, ref hi) && Clip(dx, r.Right-a.X, ref lo, ref hi) &&
                Clip(-dy, a.Y-r.Top, ref lo, ref hi) && Clip(dy, r.Bottom-a.Y, ref lo, ref hi);
        }
        private static bool Clip(float p, float q, ref float lo, ref float hi)
        {
            if (p == 0) return q >= 0;
            float t = q / p;
            if (p < 0) lo = Math.Max(lo, t); else hi = Math.Min(hi, t);
            return lo <= hi;
        }
    }
}
