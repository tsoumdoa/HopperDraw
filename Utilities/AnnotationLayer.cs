using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using Grasshopper.Kernel;

namespace hopperdraw
{
    // Paint cache for one canvas's behind-wires shapes. Settled artwork is kept as device-pixel tiles hung off GH's viewport
    // target, which is a whole pixel, so a pan only moves them. Edits always replace a shape's DrawShape instance, so an
    // instance that was not there last frame has changed: it stays live, painted on top of the tiles, together with whatever
    // paints over it. A new zoom starts over, which makes that frame plain direct painting.
    internal sealed class AnnotationLayer : IDisposable
    {
        internal const int TileSize = 256;
        private struct Item { internal DrawShape Shape; internal RectangleF Bounds; }

        // Zero: nothing paints there. A tile is a GDI+ CachedBitmap, which skips empty runs and copies opaque ones.
        private readonly Dictionary<(int x, int y), IntPtr> _tiles = new Dictionary<(int, int), IntPtr>();
        // In document order: all shapes now and last frame, and the settled ones now and as the tiles hold them.
        private List<Item> _shapes = new List<Item>(), _last = new List<Item>(), _settled = new List<Item>(), _tiled = new List<Item>();
        private readonly List<Item> _live = new List<Item>();
        private readonly HashSet<DrawShape> _known = new HashSet<DrawShape>();
        private readonly Action _repaint;
        private float _zoom, _dpi;
        private bool _failed, _blitted;

        internal PointF HatchAnchor { get; private set; }
        internal int LiveCount => _live.Count;
        internal int TileCount => _tiles.Values.Count(tile => tile != IntPtr.Zero);
        internal int Built { get; private set; }
        internal int FailAt; // Tests: which native call from now on to report as failed.

        internal AnnotationLayer(Action repaint) { _repaint = repaint; }

        // False: nothing was painted and the caller paints directly.
        internal bool Paint(IEnumerable<IGH_DocumentObject> objects, Graphics g)
        {
            float[] m; using (var transform = g.Transform) m = transform.Elements;
            int tx = (int)m[4], ty = (int)m[5];
            if (_failed || !(m[0] > 0) || m[3] != m[0] || m[1] != 0 || m[2] != 0 || tx != m[4] || ty != m[5]) return false;
            var clip = g.VisibleClipBounds;
            if (m[0] != _zoom || g.DpiX != _dpi)
            {
                Clear();
                _zoom = m[0]; _dpi = g.DpiX;
                HatchAnchor = new PointF(clip.X + clip.Width / 2, clip.Y + clip.Height / 2);
            }
            _blitted = false;
            try
            {
                Collect(objects);
                if (_shapes.Count == 0) { Clear(); return true; }
                Split(clip);
                DropChangedTiles();
                if (_tiled.Count > 0) PaintTiles(g, clip, tx, ty);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("HopperDraw paint cache off: " + ex);
                _failed = true;
                Clear(); _repaint();
                return _blitted; // A partly tiled frame cannot be finished directly; the repaint replaces it.
            }
            foreach (var item in _live) if (item.Bounds.IntersectsWith(clip)) Paint(g, item);
            (_last, _shapes) = (_shapes, _last);
            return true;
        }

        private void Paint(Graphics g, Item item) => ShapeRenderer.Render(g, item.Shape, Color.Black, 8, HatchAnchor);

        private void Collect(IEnumerable<IGH_DocumentObject> objects)
        {
            float scale = SelectionChrome.Scale(_zoom, _dpi);
            _shapes.Clear();
            foreach (var shape in objects.OfType<NativeShapeObject>())
            {
                try
                {
                    var attributes = (NativeShapeAttributes)shape.Attributes;
                    if (attributes.ReadyBehindWires(scale) && !ShapeRenderer.Editing(shape.Shape))
                        _shapes.Add(new Item { Shape = shape.Shape, Bounds = attributes.PaintBounds(_zoom) });
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw background paint skipped: " + ex); }
            }
        }

        private void Split(RectangleF clip)
        {
            bool same = _shapes.Count == _last.Count;
            for (int i = 0; same && i < _shapes.Count; i++) same = _shapes[i].Shape == _last[i].Shape;
            _settled.Clear(); _live.Clear(); _known.Clear();
            if (!same) foreach (var item in _last) _known.Add(item.Shape);
            // A change out of view goes in neither list: it paints nothing now, so what covers it may stay settled.
            foreach (var item in _shapes)
                if (same || _known.Contains(item.Shape) && !OverLive(item.Bounds)) _settled.Add(item);
                else if (item.Bounds.IntersectsWith(clip)) _live.Add(item);
            // The hatch brush is faster than blending its cached pixels, unless there is a cloud to stroke as well.
            if (_settled.TrueForAll(item => item.Shape.Hatch != HatchPattern.None && item.Shape.VisibleFill && !AnnotationGeometry.Clouded(item.Shape)))
            { _settled.Clear(); _live.Clear(); _live.AddRange(_shapes); }
        }
        private bool OverLive(RectangleF bounds)
        {
            foreach (var item in _live) if (item.Bounds.IntersectsWith(bounds)) return true;
            return false;
        }

        // Drops what the shapes between the common start and end of the old and new settled lists touch.
        private void DropChangedTiles()
        {
            int start = 0, was = _tiled.Count, now = _settled.Count;
            while (start < was && start < now && _tiled[start].Shape == _settled[start].Shape) start++;
            while (was > start && now > start && _tiled[was - 1].Shape == _settled[now - 1].Shape) { was--; now--; }
            if (was > start || now > start)
                foreach (var key in _tiles.Keys.ToArray())
                    if (Touches(_tiled, start, was, key) || Touches(_settled, start, now, key)) Drop(key);
            (_tiled, _settled) = (_settled, _tiled);
        }
        private bool Touches(List<Item> items, int from, int to, (int x, int y) key)
        {
            float size = TileSize / _zoom;
            var cell = new RectangleF(key.x * size, key.y * size, size, size);
            for (int i = from; i < to; i++) if (items[i].Bounds.IntersectsWith(cell)) return true;
            return false;
        }

        private void PaintTiles(Graphics g, RectangleF clip, int tx, int ty)
        {
            int Cell(float canvas) => (int)Math.Floor(canvas * _zoom / TileSize);
            var view = Rectangle.FromLTRB(Cell(clip.Left), Cell(clip.Top), Cell(clip.Right) + 1, Cell(clip.Bottom) + 1);
            var missing = Missing(view);
            using (var scratch = missing.IsEmpty ? null : new Bitmap(missing.Width * TileSize, missing.Height * TileSize, PixelFormat.Format32bppPArgb))
            {
                if (scratch != null) Render(scratch, missing, g.SmoothingMode);
                var native = IntPtr.Zero;
                var hdc = g.GetHdc(); // Nothing may use g until it is released.
                try
                {
                    Check(GdipCreateFromHDC(hdc, out native));
                    if (scratch != null) Encode(scratch, missing, native);
                    for (int y = view.Top; y < view.Bottom; y++)
                        for (int x = view.Left; x < view.Right; x++)
                        {
                            var tile = _tiles[(x, y)];
                            if (tile == IntPtr.Zero) continue;
                            int status = GdipDrawCachedBitmap(native, tile, x * TileSize + tx, y * TileSize + ty);
                            _blitted |= status == 0;
                            Check(status);
                        }
                }
                finally
                {
                    if (native != IntPtr.Zero) GdipDeleteGraphics(native);
                    g.ReleaseHdc(hdc);
                }
            }
        }

        // The cells to render, as one block. Cells without artwork are settled here, and tiles far out of view go.
        private Rectangle Missing(Rectangle view)
        {
            var missing = Rectangle.Empty; int count = _tiles.Count;
            for (int y = view.Top; y < view.Bottom; y++)
                for (int x = view.Left; x < view.Right; x++)
                {
                    if (_tiles.ContainsKey((x, y))) continue;
                    var cell = new Rectangle(x, y, 1, 1);
                    if (!Touches(_tiled, 0, _tiled.Count, (x, y))) _tiles[(x, y)] = IntPtr.Zero;
                    else missing = missing.IsEmpty ? cell : Rectangle.Union(missing, cell);
                }
            if (_tiles.Count == count && missing.IsEmpty) return missing;
            view.Inflate(1, 1);
            foreach (var key in _tiles.Keys.ToArray()) if (!view.Contains(key.x, key.y)) Drop(key);
            return missing;
        }

        private void Render(Bitmap scratch, Rectangle cells, SmoothingMode smoothing)
        {
            using (var g = Graphics.FromImage(scratch))
            {
                g.SmoothingMode = smoothing;
                g.TranslateTransform(-cells.X * TileSize, -cells.Y * TileSize);
                g.ScaleTransform(_zoom, _zoom);
                var clip = g.VisibleClipBounds;
                foreach (var item in _tiled) if (item.Bounds.IntersectsWith(clip)) Paint(g, item);
            }
        }

        private void Encode(Bitmap scratch, Rectangle cells, IntPtr native)
        {
            // Each source image only borrows the locked pixels, so it goes before the lock does.
            var data = scratch.LockBits(new Rectangle(Point.Empty, scratch.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = cells.Top; y < cells.Bottom; y++)
                    for (int x = cells.Left; x < cells.Right; x++)
                    {
                        if (_tiles.ContainsKey((x, y))) continue;
                        var pixels = IntPtr.Add(data.Scan0, (y - cells.Y) * TileSize * data.Stride + (x - cells.X) * TileSize * 4);
                        var image = IntPtr.Zero;
                        try
                        {
                            Check(GdipCreateBitmapFromScan0(TileSize, TileSize, data.Stride, (int)PixelFormat.Format32bppPArgb, pixels, out image));
                            int status = GdipCreateCachedBitmap(image, native, out var tile);
                            _tiles[(x, y)] = tile; Built++;
                            Check(status);
                        }
                        finally { if (image != IntPtr.Zero) GdipDisposeImage(image); }
                    }
            }
            finally { scratch.UnlockBits(data); }
        }

        private void Check(int status)
        {
            if (status != 0 || FailAt > 0 && --FailAt == 0) throw new InvalidOperationException("GDI+ status " + status);
        }
        private void Drop((int x, int y) key)
        {
            if (_tiles[key] != IntPtr.Zero) GdipDeleteCachedBitmap(_tiles[key]);
            _tiles.Remove(key);
        }
        internal void Clear()
        {
            foreach (var tile in _tiles.Values) if (tile != IntPtr.Zero) GdipDeleteCachedBitmap(tile);
            _tiles.Clear(); _shapes.Clear(); _last.Clear(); _settled.Clear(); _tiled.Clear(); _live.Clear(); _known.Clear();
        }
        public void Dispose() => Clear();

        [DllImport("gdiplus.dll")] private static extern int GdipCreateFromHDC(IntPtr hdc, out IntPtr graphics);
        [DllImport("gdiplus.dll")] private static extern int GdipDeleteGraphics(IntPtr graphics);
        [DllImport("gdiplus.dll")] private static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, IntPtr scan0, out IntPtr bitmap);
        [DllImport("gdiplus.dll")] private static extern int GdipDisposeImage(IntPtr image);
        [DllImport("gdiplus.dll")] private static extern int GdipCreateCachedBitmap(IntPtr bitmap, IntPtr graphics, out IntPtr cached);
        [DllImport("gdiplus.dll")] private static extern int GdipDeleteCachedBitmap(IntPtr cached);
        [DllImport("gdiplus.dll")] private static extern int GdipDrawCachedBitmap(IntPtr graphics, IntPtr cached, int x, int y);
    }
}
