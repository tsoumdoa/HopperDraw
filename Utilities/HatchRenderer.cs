using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;

namespace hopperdraw
{
    // Cached unit-cell and super-tile motifs. Coordinates and phase belong to the canvas, never the viewport.
    internal static class HatchRenderer
    {
        private sealed class Motif
        {
            internal readonly List<PointF[]> Lines = new List<PointF[]>();
            internal readonly List<PointF> Dots = new List<PointF>();
            internal void Line(float x, float y, float u, float v) => Lines.Add(new[] { new PointF(x, y), new PointF(u, v) });
        }

        internal const float LineWidth = .75f, DotRadius = .65f;

        // Tint alpha = mean alpha of exactly what is displayed just above the threshold, measured with the real ink
        // (opacity and overlap compositing included) and smoothing mode: the threshold tile for cell motifs, and the
        // span-line pattern averaged over sub-pixel phases for line motifs. The tint keeps this tone further out.
        private static readonly Dictionary<(int pattern, long scale, SmoothingMode mode, int argb), int> TintCache =
            new Dictionary<(int, long, SmoothingMode, int), int>();

        internal static int TintAlpha(HatchPattern pattern, double scale, SmoothingMode mode, Color ink)
        {
            int index = (int)pattern;
            if (index < 1 || index >= Motifs.Length || !(scale > 0) || double.IsInfinity(scale)) return 0;
            if (mode == SmoothingMode.Invalid) mode = SmoothingMode.Default;
            var key = (index, BitConverter.DoubleToInt64Bits(scale), mode, ink.ToArgb());
            if (TintCache.TryGetValue(key, out int cached)) return cached;
            if (TintCache.Count >= 256) TintCache.Clear();
            double cell = 12 * scale;
            long sum = 0, count = 0;
            if (SpanPattern(index))
            {
                const int cells = 32;
                float zoom = (float)(MinScreenCell / cell);
                int size = (int)Math.Round(cells * MinScreenCell);
                foreach (float phase in new[] { 0f, .25f, .5f, .75f })
                    using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bitmap))
                        using (var pen = new Pen(ink, LineWidth))
                        {
                            g.Clear(Color.Transparent);
                            g.SmoothingMode = mode;
                            g.TranslateTransform(phase, phase);
                            g.ScaleTransform(zoom, zoom);
                            SpanLines(g, index, pen, new RectangleF(0, 0, (float)(cells * cell), (float)(cells * cell)), cell);
                        }
                        sum += AlphaSum(bitmap);
                        count += (long)size * size;
                    }
            }
            else
            {
                var image = TileFor(index, 1, (int)Math.Round(MinScreenCell), ink, Color.Empty, scale, mode).Image;
                sum = AlphaSum(image);
                count = (long)image.Width * image.Height;
            }
            int alpha = count == 0 ? 0 : (int)Math.Round(sum / (double)count);
            TintCache[key] = alpha;
            return alpha;
        }

        private static long AlphaSum(Bitmap bitmap)
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                long sum = 0;
                var row = new byte[bitmap.Width * 4];
                for (int y = 0; y < bitmap.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                    for (int x = 0; x < bitmap.Width; x++) sum += row[x * 4 + 3];
                }
                return sum;
            }
            finally { bitmap.UnlockBits(data); }
        }

        private static bool SpanPattern(int index) => index == 1 || index == 2 || index == 7 || index == 9 || index == 10;

        private static void SpanLines(Graphics g, int index, Pen pen, RectangleF bounds, double cell)
        {
            if (index == 7 || index == 9)
                for (double y = Math.Floor(bounds.Top / cell) * cell; y <= bounds.Bottom; y += cell)
                    g.DrawLine(pen, bounds.Left, (float)y, bounds.Right, (float)y);
            if (index == 7 || index == 10)
                for (double x = Math.Floor(bounds.Left / cell) * cell; x <= bounds.Right; x += cell)
                    g.DrawLine(pen, (float)x, bounds.Top, (float)x, bounds.Bottom);
            if (index == 1 || index == 2)
                for (double k = Math.Floor((bounds.Left + bounds.Top) / cell) * cell; k <= bounds.Right + bounds.Bottom; k += cell)
                    g.DrawLine(pen, bounds.Left, (float)(k - bounds.Left), bounds.Right, (float)(k - bounds.Right));
            if (index == 2)
                for (double k = Math.Floor((bounds.Left - bounds.Bottom) / cell) * cell; k <= bounds.Right - bounds.Top; k += cell)
                    g.DrawLine(pen, bounds.Left, (float)(bounds.Left - k), bounds.Right, (float)(bounds.Right - k));
        }

        private static readonly Motif[] Motifs = Build();

        private static Motif[] Build()
        {
            var all = new Motif[11];
            for (int i = 0; i < all.Length; i++) all[i] = new Motif();
            all[1].Line(0, 12, 12, 0);
            all[2].Line(0, 12, 12, 0); all[2].Line(0, 0, 12, 12);
            all[3].Dots.AddRange(new[] { new PointF(2, 2), new PointF(9, 7), new PointF(4, 10) });
            all[3].Lines.Add(new[] { new PointF(5, 3), new PointF(8, 4), new PointF(6, 6), new PointF(5, 3) });
            for (int i = 0; i < 3; i++) all[4].Line(1 + i * 2, 8, 5 + i * 2, 4);
            all[5].Lines.Add(new[] { new PointF(0, 6), new PointF(3, 0), new PointF(6, 6), new PointF(9, 12), new PointF(12, 6) });
            all[6].Line(0, 0, 12, 0); all[6].Line(0, 6, 12, 6); all[6].Line(0, 0, 0, 6); all[6].Line(6, 6, 6, 12);
            all[7].Line(0, 0, 12, 0); all[7].Line(0, 0, 0, 12);
            all[8].Dots.Add(new PointF(6, 6));
            all[9].Line(0, 0, 12, 0); all[10].Line(0, 0, 0, 12);
            return all;
        }

        // Rendering strategy depends on on-screen density only, so a view never changes tone with region size:
        // cells below MinScreenCell px read as a tone (measured tint); between MinScreenCell and MaxTile px under
        // axis-aligned screen transforms, all 10 patterns fill via a cached 1:1 device-space TextureBrush super-tile
        // aligned to integer pixels so GDI+ hits its direct scanline blitter instead of per-pixel resampling; above
        // MaxTile px (or under rotated/skewed transforms), span patterns draw full-span lines and cell motifs draw vectors.
        internal const float MinScreenCell = 3f;
        internal const int LineBudget = 20000, MaxTile = 256, MaxCachedTiles = 64;
        private const int MinBitmapSize = 32, MaxSpanCells = 24, MaxMotifCells = 10;

        private sealed class Tile
        {
            internal Bitmap Image;
            internal TextureBrush Brush;
            internal int Period;
            internal long Stamp;
        }

        private static readonly Dictionary<(int pattern, int cells, int period, int inkArgb, int bgArgb, long scale, SmoothingMode mode), Tile> Tiles =
            new Dictionary<(int, int, int, int, int, long, SmoothingMode), Tile>();
        private static long _tileStamp;

        internal static int CachedTileCount => Tiles.Count;

        internal static Color Ink(Color color, double opacity) =>
            Color.FromArgb((int)Math.Round(color.A * Math.Max(0, Math.Min(1, opacity))), color);

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool FiniteRect(RectangleF r) => IsFinite(r.X) && IsFinite(r.Y) && IsFinite(r.Width) && IsFinite(r.Height);

        internal static float ScreenScale(Graphics g)
        {
            using (var m = g.Transform) return ScaleFromMatrix(m);
        }

        private static float ScaleFromMatrix(Matrix m)
        {
            var e = m.Elements;
            double det = Math.Abs((double)e[0] * e[3] - (double)e[1] * e[2]);
            return det > 0 && !double.IsInfinity(det) ? (float)Math.Sqrt(det) : 1f;
        }

        private static bool TryDeviceTransform(Graphics g, Matrix matrix, out float zoom, out float tx, out float ty)
        {
            zoom = 1f; tx = 0f; ty = 0f;
            if ((g.PageUnit != GraphicsUnit.Display && g.PageUnit != GraphicsUnit.Pixel) || g.PageScale != 1f) return false;
            var e = matrix.Elements;
            for (int i = 0; i < e.Length; i++) if (!IsFinite(e[i])) return false;
            if (e[1] != 0f || e[2] != 0f || !(e[0] > 0f) || !(e[3] > 0f)) return false;
            if (Math.Abs(e[0] - e[3]) > 1e-4f * Math.Max(e[0], e[3])) return false;
            zoom = e[0]; tx = e[4]; ty = e[5];
            return true;
        }

        private static void ChoosePeriod(double screenCell, int maxCells, out int cells, out int period)
        {
            cells = 1;
            period = Math.Max(1, Math.Min(MaxTile, (int)Math.Round(screenCell)));
            double bestErr = double.PositiveInfinity;
            int limit = Math.Min(maxCells, (int)Math.Floor(MaxTile / screenCell));
            if (limit < 1) limit = 1;
            for (int n = 1; n <= limit; n++)
            {
                int s = (int)Math.Round(n * screenCell);
                if (s < 1 || s > MaxTile) continue;
                double err = Math.Abs(s / (double)n - screenCell);
                if (err < bestErr - 1e-9)
                {
                    bestErr = err;
                    cells = n;
                    period = s;
                    if (err / screenCell <= 0.002 && err <= 0.03) break;
                }
            }
        }

        private static int PosMod(long value, int period)
        {
            int r = (int)(value % period);
            return r < 0 ? r + period : r;
        }

        internal static void Paint(Graphics g, DrawShape shape, GraphicsPath boundary) => Paint(g, shape, boundary, null);

        // anchor: the canvas point that keeps the exact phase. Regions painted apart must share one to line up;
        // without it the centre of the visible clip is used.
        internal static void Paint(Graphics g, DrawShape shape, GraphicsPath boundary, RectangleF? knownBounds, PointF? anchor = null)
        {
            if (!shape.VisibleFill || boundary.PointCount == 0) return;
            var inkColor = Ink(shape.FillColor.Value, shape.FillOpacity);
            if (shape.Hatch == HatchPattern.None)
            {
                if (inkColor.A > 0) FillSolid(g, inkColor, boundary);
                return;
            }

            Color bgColor = shape.HatchBackground.HasValue ? Ink(shape.HatchBackground.Value, shape.FillOpacity) : Color.Empty;
            if (inkColor.A == 0)
            {
                if (bgColor.A > 0) FillSolid(g, bgColor, boundary);
                return;
            }

            double scale = shape.HatchScale;
            if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0) return;
            int index = (int)shape.Hatch;
            if (index < 1 || index >= Motifs.Length) return;

            var viewClip = g.VisibleClipBounds;
            var pathBounds = knownBounds ?? boundary.GetBounds();
            var bounds = RectangleF.Intersect(pathBounds, viewClip);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            using (var matrix = g.Transform)
            {
                bool deviceAligned = TryDeviceTransform(g, matrix, out float zoom, out float tx, out float ty);
                float scaleFactor = deviceAligned ? zoom : ScaleFromMatrix(matrix);
                double cell = 12 * scale;
                double screenCell = cell * scaleFactor;

                if (!(screenCell >= MinScreenCell))
                {
                    int alpha = TintAlpha(shape.Hatch, scale, g.SmoothingMode, inkColor);
                    var tintColor = Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), inkColor);
                    if (bgColor.A > 0 && g.CompositingMode == CompositingMode.SourceOver)
                    {
                        var combined = Over(tintColor, bgColor);
                        if (combined.A > 0) FillSolid(g, combined, boundary);
                    }
                    else
                    {
                        if (bgColor.A > 0) FillSolid(g, bgColor, boundary);
                        if (tintColor.A > 0) FillSolid(g, tintColor, boundary);
                    }
                    return;
                }

                if (deviceAligned && screenCell <= MaxTile)
                {
                    bool bakeBg = bgColor.A > 0 && g.CompositingMode == CompositingMode.SourceOver;
                    if (bgColor.A > 0 && !bakeBg) FillSolid(g, bgColor, boundary);

                    ChoosePeriod(screenCell, SpanPattern(index) ? MaxSpanCells : MaxMotifCells, out int cells, out int period);
                    var tile = TileFor(index, cells, period, inkColor, bakeBg ? bgColor : Color.Empty, scale, g.SmoothingMode);

                    var anchorRect = FiniteRect(viewClip) && viewClip.Width <= 1e8f && viewClip.Height <= 1e8f ? viewClip : bounds;
                    double tileCanvas = cells * cell;
                    double cx = anchor?.X ?? anchorRect.Left + anchorRect.Width * 0.5, cy = anchor?.Y ?? anchorRect.Top + anchorRect.Height * 0.5;
                    double ax = Math.Round(cx / tileCanvas) * tileCanvas, ay = Math.Round(cy / tileCanvas) * tileCanvas;
                    int ox = index == 9 ? 0 : AnchorPhase(ax * zoom + tx, tile.Period);
                    int oy = index == 10 ? 0 : AnchorPhase(ay * zoom + ty, tile.Period);

                    tile.Brush.ResetTransform();
                    tile.Brush.TranslateTransform(ox, oy);

                    using (var devicePath = (GraphicsPath)boundary.Clone())
                    {
                        devicePath.Transform(matrix);
                        g.ResetTransform();
                        try { g.FillPath(tile.Brush, devicePath); }
                        finally { g.Transform = matrix; }
                    }
                    return;
                }

                if (bgColor.A > 0) FillSolid(g, bgColor, boundary);

                if (SpanPattern(index))
                {
                    double count = (bounds.Width + bounds.Height) / cell * 2 + 8;
                    if (count > LineBudget)
                    {
                        Tinted(g, TintAlpha(shape.Hatch, scale, g.SmoothingMode, inkColor), inkColor, boundary);
                        return;
                    }
                    var state = g.Save();
                    try
                    {
                        g.SetClip(boundary, CombineMode.Intersect);
                        using (var pen = new Pen(inkColor, LineWidth)) SpanLines(g, index, pen, bounds, cell);
                    }
                    finally { g.Restore(state); }
                    return;
                }

                if (screenCell > MaxTile)
                {
                    double columns = Math.Ceiling(bounds.Width / cell) + 2, rows = Math.Ceiling(bounds.Height / cell) + 2;
                    var state = g.Save();
                    try
                    {
                        g.SetClip(boundary, CombineMode.Intersect);
                        Vectors(g, Motifs[index], inkColor, bounds, cell, scale, columns, rows);
                    }
                    finally { g.Restore(state); }
                    return;
                }

                // Rotated or non-uniform transform fallback inside tile regime.
                var rotatedTile = TileFor(index, 1, (int)Math.Round(screenCell), inkColor, Color.Empty, scale, g.SmoothingMode);
                rotatedTile.Brush.ResetTransform();
                float unit = (float)(cell / rotatedTile.Period);
                rotatedTile.Brush.ScaleTransform(unit, unit);
                g.FillPath(rotatedTile.Brush, boundary);
            }
        }

        private static int AnchorPhase(double devicePos, int period)
        {
            if (double.IsNaN(devicePos) || double.IsInfinity(devicePos)) return 0;
            double rem = devicePos - Math.Floor(devicePos / period) * period;
            return PosMod((long)Math.Floor(rem + .5), period); // Not Math.Round: its ties would shift with the parity of a pan.
        }

        private static void FillSolid(Graphics g, Color color, GraphicsPath boundary)
        {
            using (var brush = new SolidBrush(color)) g.FillPath(brush, boundary);
        }

        private static Color Over(Color top, Color bottom)
        {
            if (top.A == 0) return bottom;
            if (bottom.A == 0 || top.A == 255) return top;
            double sa = top.A / 255.0;
            double da = bottom.A / 255.0;
            double outA = sa + da * (1.0 - sa);
            if (outA <= 0) return Color.Transparent;
            int r = (int)Math.Round((top.R * sa + bottom.R * da * (1.0 - sa)) / outA);
            int g = (int)Math.Round((top.G * sa + bottom.G * da * (1.0 - sa)) / outA);
            int b = (int)Math.Round((top.B * sa + bottom.B * da * (1.0 - sa)) / outA);
            int a = (int)Math.Round(outA * 255.0);
            return Color.FromArgb(ClampByte(a), ClampByte(r), ClampByte(g), ClampByte(b));
        }

        private static int ClampByte(int value) => Math.Max(0, Math.Min(255, value));

        private static void Tinted(Graphics g, int alpha, Color inkColor, GraphicsPath boundary)
        {
            using (var tint = new SolidBrush(Color.FromArgb(ClampByte(alpha), inkColor))) g.FillPath(tint, boundary);
        }

        // One batched path per primitive kind; motif buffers are reused (GraphicsPath copies them).
        private static void Vectors(Graphics g, Motif motif, Color inkColor, RectangleF bounds, double cell, double scale, double columns, double rows)
        {
            var buffers = motif.Lines.Select(l => new PointF[l.Length]).ToArray();
            using (var lines = new GraphicsPath())
            using (var dots = new GraphicsPath(FillMode.Winding))
            {
                double x0 = Math.Floor(bounds.Left / cell) * cell, y0 = Math.Floor(bounds.Top / cell) * cell;
                for (int y = 0; y < (int)rows; y++)
                    for (int x = 0; x < (int)columns; x++)
                    {
                        double ox = x0 + x * cell, oy = y0 + y * cell;
                        for (int l = 0; l < motif.Lines.Count; l++)
                        {
                            var line = motif.Lines[l]; var pts = buffers[l];
                            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF((float)(ox + line[i].X * scale), (float)(oy + line[i].Y * scale));
                            lines.StartFigure(); lines.AddLines(pts);
                        }
                        foreach (var dot in motif.Dots) dots.AddEllipse((float)(ox + dot.X * scale - DotRadius), (float)(oy + dot.Y * scale - DotRadius), 2 * DotRadius, 2 * DotRadius);
                    }
                if (lines.PointCount > 0) using (var pen = new Pen(inkColor, LineWidth)) g.DrawPath(pen, lines);
                if (dots.PointCount > 0) using (var brush = new SolidBrush(inkColor)) g.FillPath(brush, dots);
            }
        }

        // A seamless 1:1 device-pixel super-tile. Period integer-approximates `cells * screenCell`, and primitives are
        // sized in device pixels (`cellPx / (12 * scale)`) so after Brush.TranslateTransform(ox, oy) they blit 1:1
        // without per-pixel resampling while staying canvas-anchored across pan and zoom.
        private static Tile TileFor(int index, int cells, int period, Color inkColor, Color bgColor, double scale, SmoothingMode mode)
        {
            period = Math.Max(1, Math.Min(MaxTile, period));
            cells = Math.Max(1, cells);
            if (mode == SmoothingMode.Invalid) mode = SmoothingMode.Default;
            int bgArgb = bgColor.A > 0 ? bgColor.ToArgb() : 0;
            var key = (index, cells, period, inkColor.ToArgb(), bgArgb, BitConverter.DoubleToInt64Bits(scale), mode);
            if (Tiles.TryGetValue(key, out var tile))
            {
                tile.Stamp = ++_tileStamp;
                return tile;
            }

            if (Tiles.Count >= MaxCachedTiles) EvictOldestTile(); // Paint is single-threaded: no brush is in use here.

            double cellPx = period / (double)cells;
            float perUnit = (float)(cellPx / (12.0 * scale));
            float penWidth = LineWidth * perUnit;
            int unitW = index == 9 ? 64 : period;
            int unitH = index == 10 ? 64 : period;

            var unit = new Bitmap(unitW, unitH, PixelFormat.Format32bppPArgb);
            using (var tg = Graphics.FromImage(unit))
            using (var pen = new Pen(inkColor, penWidth))
            using (var brush = new SolidBrush(inkColor))
            {
                tg.Clear(bgColor.A > 0 ? bgColor : Color.Transparent);
                tg.SmoothingMode = mode; // same rasterization as the vector path and TintAlpha()
                if (SpanPattern(index))
                {
                    float pad = Math.Max(4f, penWidth * 2f);
                    int extra = (int)Math.Ceiling(pad / cellPx) + 1;
                    if (index == 7 || index == 9)
                        for (int k = -extra; k <= cells + extra; k++)
                        {
                            float y = (float)(k * cellPx);
                            tg.DrawLine(pen, -pad, y, unitW + pad, y);
                        }
                    if (index == 7 || index == 10)
                        for (int k = -extra; k <= cells + extra; k++)
                        {
                            float x = (float)(k * cellPx);
                            tg.DrawLine(pen, x, -pad, x, unitH + pad);
                        }
                    if (index == 1 || index == 2)
                        for (int k = -extra; k <= 2 * cells + extra; k++)
                        {
                            double v = k * cellPx;
                            tg.DrawLine(pen, -pad, (float)(v + pad), period + pad, (float)(v - period - pad));
                        }
                    if (index == 2)
                        for (int k = -cells - extra; k <= cells + extra; k++)
                        {
                            double v = k * cellPx;
                            tg.DrawLine(pen, -pad, (float)(-pad - v), period + pad, (float)(period + pad - v));
                        }
                }
                else
                {
                    var motif = Motifs[index];
                    float k = (float)(cellPx / 12.0), r = DotRadius * perUnit;
                    int margin = Math.Max(1, Math.Min(4, (int)Math.Ceiling(Math.Max(penWidth, 2f * r) / cellPx)));
                    var buffers = new PointF[motif.Lines.Count][];
                    for (int i = 0; i < motif.Lines.Count; i++) buffers[i] = new PointF[motif.Lines[i].Length];
                    using (var lines = new GraphicsPath())
                    using (var dots = new GraphicsPath(FillMode.Winding))
                    {
                        for (int cy = -margin; cy < cells + margin; cy++)
                        {
                            double oy = cy * cellPx;
                            for (int cx = -margin; cx < cells + margin; cx++)
                            {
                                double ox = cx * cellPx;
                                for (int l = 0; l < motif.Lines.Count; l++)
                                {
                                    var line = motif.Lines[l]; var pts = buffers[l];
                                    for (int i = 0; i < pts.Length; i++)
                                        pts[i] = new PointF((float)(ox + line[i].X * k), (float)(oy + line[i].Y * k));
                                    lines.StartFigure(); lines.AddLines(pts);
                                }
                                foreach (var dot in motif.Dots)
                                    dots.AddEllipse((float)(ox + dot.X * k - r), (float)(oy + dot.Y * k - r), 2 * r, 2 * r);
                            }
                        }
                        if (lines.PointCount > 0) tg.DrawPath(pen, lines);
                        if (dots.PointCount > 0) tg.FillPath(brush, dots);
                    }
                }
            }

            int repX = index == 9 ? 1 : (unitW < MinBitmapSize ? (MinBitmapSize + unitW - 1) / unitW : 1);
            int repY = index == 10 ? 1 : (unitH < MinBitmapSize ? (MinBitmapSize + unitH - 1) / unitH : 1);
            Bitmap image = unit;
            if (repX > 1 || repY > 1)
            {
                image = new Bitmap(unitW * repX, unitH * repY, PixelFormat.Format32bppPArgb);
                image.SetResolution(unit.HorizontalResolution, unit.VerticalResolution);
                using (var tg = Graphics.FromImage(image))
                {
                    tg.CompositingMode = CompositingMode.SourceCopy;
                    for (int y = 0; y < repY; y++)
                        for (int x = 0; x < repX; x++)
                            tg.DrawImageUnscaled(unit, x * unitW, y * unitH);
                }
                unit.Dispose();
            }

            tile = new Tile { Image = image, Brush = new TextureBrush(image, WrapMode.Tile), Period = period, Stamp = ++_tileStamp };
            Tiles[key] = tile;
            return tile;
        }

        private static void EvictOldestTile()
        {
            var lruKey = default((int, int, int, int, int, long, SmoothingMode));
            long minStamp = long.MaxValue;
            bool found = false;
            foreach (var kv in Tiles)
            {
                if (kv.Value.Stamp < minStamp)
                {
                    minStamp = kv.Value.Stamp;
                    lruKey = kv.Key;
                    found = true;
                }
            }
            if (found)
            {
                Tiles[lruKey].Brush.Dispose();
                Tiles[lruKey].Image.Dispose();
                Tiles.Remove(lruKey);
            }
        }

        internal static void ClearTiles()
        {
            foreach (var tile in Tiles.Values) { tile.Brush.Dispose(); tile.Image.Dispose(); }
            Tiles.Clear();
        }
    }
}
