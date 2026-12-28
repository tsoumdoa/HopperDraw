using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using hopperdraw;
using Rhino.Geometry;

internal static class HatchRenderTests
{
    private static Point3d P(double x, double y) => new Point3d(x, y, 0);

    private static bool SameMatrix(System.Drawing.Drawing2D.Matrix a, System.Drawing.Drawing2D.Matrix b)
    {
        var ea = a.Elements;
        var eb = b.Elements;
        if (ea.Length != eb.Length) return false;
        for (int i = 0; i < ea.Length; i++) if (ea[i] != eb[i]) return false;
        return true;
    }

    private static bool AnyNonWhite(Bitmap bmp, Rectangle rect)
    {
        int white = Color.White.ToArgb();
        int left = Math.Max(0, rect.Left), top = Math.Max(0, rect.Top);
        int right = Math.Min(bmp.Width, rect.Right), bottom = Math.Min(bmp.Height, rect.Bottom);
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (bmp.GetPixel(x, y).ToArgb() != white) return true;
        return false;
    }

    private static (double r, double g, double b, double a) MeanRgba(Bitmap bmp, Rectangle rect)
    {
        long sr = 0, sg = 0, sb = 0, sa = 0, n = 0;
        for (int y = rect.Top; y < rect.Bottom; y++)
            for (int x = rect.Left; x < rect.Right; x++)
            {
                var c = bmp.GetPixel(x, y);
                sr += c.R; sg += c.G; sb += c.B; sa += c.A; n++;
            }
        return (sr / (double)n, sg / (double)n, sb / (double)n, sa / (double)n);
    }

    internal static void Run()
    {
        Program.Test("hatch rendering: all 10 patterns + solid render accurately across zooms, fractional pans, and far coordinates", () =>
        {
            var patterns = (HatchPattern[])Enum.GetValues(typeof(HatchPattern));
            float[] zooms = { 0.1f, 0.25f, 0.30f, 0.37f, 0.5f, 1.0f, 2.0f, 25.0f };
            const float tx = -123456.37f, ty = 65432.89f;

            foreach (float zoom in zooms)
            {
                int size = zoom >= 20f ? 600 : 300;
                int margin = 30;
                double left = (margin - tx) / zoom, top = (margin - ty) / zoom;
                double right = (size - margin - tx) / zoom, bottom = (size - margin - ty) / zoom;

                using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    foreach (var pat in patterns)
                    {
                        var frame = new FrameShape(P(left, top), P(right, top), P(right, bottom), P(left, bottom))
                        {
                            FillColor = Color.FromArgb(200, 0, 90, 180),
                            FillOpacity = 0.75,
                            Hatch = pat,
                            HatchScale = 1.0,
                            StrokeVisible = false
                        };
                        var ellipse = new EllipseShape(P(left, top), P(right, bottom))
                        {
                            FillColor = Color.FromArgb(200, 0, 90, 180),
                            FillOpacity = 0.75,
                            Hatch = pat,
                            HatchScale = 1.0,
                            StrokeVisible = false
                        };

                        foreach (DrawShape shape in new DrawShape[] { frame, ellipse })
                        {
                            g.ResetTransform();
                            g.TranslateTransform(tx, ty);
                            g.ScaleTransform(zoom, zoom);
                            using (var expected = g.Transform)
                            {
                                g.Clear(Color.White);
                                ShapeRenderer.Render(g, shape, Color.Black, 8);
                                using (var actual = g.Transform)
                                    Program.Check(SameMatrix(expected, actual), $"transform altered for {shape.GetType().Name} {pat} at zoom={zoom}");
                            }

                            var inner = new Rectangle(size / 4, size / 4, size / 2, size / 2);
                            Program.Check(AnyNonWhite(bmp, inner), $"no hatch pixels rendered for {shape.GetType().Name} {pat} at zoom={zoom}");

                            if (shape is EllipseShape)
                            {
                                int white = Color.White.ToArgb();
                                Program.Check(
                                    bmp.GetPixel(margin + 2, margin + 2).ToArgb() == white &&
                                    bmp.GetPixel(size - margin - 3, margin + 2).ToArgb() == white &&
                                    bmp.GetPixel(margin + 2, size - margin - 3).ToArgb() == white &&
                                    bmp.GetPixel(size - margin - 3, size - margin - 3).ToArgb() == white,
                                    $"hatch escaped ellipse boundary for {pat} at zoom={zoom}");
                            }
                        }
                    }
                }
            }
        });

        Program.Test("hatch rendering: baked HatchBackground matches two-pass compositing and handles transparent ink", () =>
        {
            var testPatterns = new[]
            {
                HatchPattern.Diagonal, HatchPattern.CrossHatch, HatchPattern.Concrete,
                HatchPattern.Brick, HatchPattern.Grid, HatchPattern.Dots,
                HatchPattern.Horizontal, HatchPattern.Vertical
            };
            var backgrounds = new[] { Color.LightYellow, Color.FromArgb(140, 240, 210, 120) };

            foreach (float zoom in new[] { 0.1f, 0.37f, 1.0f })
            foreach (var bg in backgrounds)
            foreach (var pat in testPatterns)
            {
                using (var bakedBmp = new Bitmap(200, 200, PixelFormat.Format32bppPArgb))
                using (var twoPassBmp = new Bitmap(200, 200, PixelFormat.Format32bppPArgb))
                using (var gb = Graphics.FromImage(bakedBmp))
                using (var gt = Graphics.FromImage(twoPassBmp))
                {
                    gb.SmoothingMode = gt.SmoothingMode = SmoothingMode.AntiAlias;
                    gb.TranslateTransform(12.3f, -7.6f); gb.ScaleTransform(zoom, zoom);
                    gt.TranslateTransform(12.3f, -7.6f); gt.ScaleTransform(zoom, zoom);

                    double l = -12.3 / zoom, t = 7.6 / zoom, r = (200 - 12.3) / zoom, b = (200 + 7.6) / zoom;
                    var bakedShape = new FrameShape(P(l, t), P(r, t), P(r, b), P(l, b))
                    {
                        FillColor = Color.FromArgb(180, 20, 80, 160),
                        FillOpacity = 0.7,
                        Hatch = pat,
                        HatchBackground = bg,
                        StrokeVisible = false
                    };
                    var bgOnly = new FrameShape(P(l, t), P(r, t), P(r, b), P(l, b))
                    {
                        FillColor = bg,
                        FillOpacity = 0.7,
                        Hatch = HatchPattern.None,
                        StrokeVisible = false
                    };
                    var fgOnly = new FrameShape(P(l, t), P(r, t), P(r, b), P(l, b))
                    {
                        FillColor = Color.FromArgb(180, 20, 80, 160),
                        FillOpacity = 0.7,
                        Hatch = pat,
                        StrokeVisible = false
                    };

                    gb.Clear(Color.Transparent);
                    gt.Clear(Color.Transparent);
                    ShapeRenderer.Render(gb, bakedShape, Color.Black, 8);
                    ShapeRenderer.Render(gt, bgOnly, Color.Black, 8);
                    ShapeRenderer.Render(gt, fgOnly, Color.Black, 8);

                    var sampleRect = new Rectangle(20, 20, 160, 160);
                    var m1 = MeanRgba(bakedBmp, sampleRect);
                    var m2 = MeanRgba(twoPassBmp, sampleRect);
                    Program.Check(
                        Math.Abs(m1.r - m2.r) <= 4.0 && Math.Abs(m1.g - m2.g) <= 4.0 &&
                        Math.Abs(m1.b - m2.b) <= 4.0 && Math.Abs(m1.a - m2.a) <= 4.0,
                        $"baked background diverged for {pat} zoom={zoom} bgA={bg.A}: baked=({m1.r:F1},{m1.g:F1},{m1.b:F1},{m1.a:F1}) vs twoPass=({m2.r:F1},{m2.g:F1},{m2.b:F1},{m2.a:F1})");
                }
            }

            using (var bmp = new Bitmap(100, 100, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                var zeroInk = new FrameShape(P(10, 10), P(90, 10), P(90, 90), P(10, 90))
                {
                    FillColor = Color.FromArgb(0, Color.Black),
                    FillOpacity = 1.0,
                    Hatch = HatchPattern.CrossHatch,
                    HatchBackground = Color.LightYellow,
                    StrokeVisible = false
                };
                g.Clear(Color.White);
                ShapeRenderer.Render(g, zeroInk, Color.Black, 8);
                Program.Check(bmp.GetPixel(50, 50).ToArgb() == Color.LightYellow.ToArgb(), "transparent ink with HatchBackground did not paint background");
            }
        });

        Program.Test("hatch rendering: canvas-anchored alignment across seams, export clip, and rotated transforms", () =>
        {
            // 1. Canvas-anchored alignment across a seam at fractional zoom/pan
            using (var split = new Bitmap(300, 200, PixelFormat.Format32bppPArgb))
            using (var whole = new Bitmap(300, 200, PixelFormat.Format32bppPArgb))
            using (var gs = Graphics.FromImage(split))
            using (var gw = Graphics.FromImage(whole))
            {
                foreach (var pat in new[] { HatchPattern.CrossHatch, HatchPattern.Brick })
                {
                    gs.SmoothingMode = gw.SmoothingMode = SmoothingMode.HighQuality;
                    gs.ResetTransform(); gs.TranslateTransform(-317.43f, 219.27f); gs.ScaleTransform(0.37f, 0.37f);
                    gw.ResetTransform(); gw.TranslateTransform(-317.43f, 219.27f); gw.ScaleTransform(0.37f, 0.37f);

                    double x0 = 900, xMid = 1260, x1 = 1620, y0 = -560, y1 = -80;
                    var leftFrame = new FrameShape(P(x0, y0), P(xMid, y0), P(xMid, y1), P(x0, y1))
                    { FillColor = Color.DarkBlue, Hatch = pat, StrokeVisible = false };
                    var rightFrame = new FrameShape(P(xMid, y0), P(x1, y0), P(x1, y1), P(xMid, y1))
                    { FillColor = Color.DarkBlue, Hatch = pat, StrokeVisible = false };
                    var mergedFrame = new FrameShape(P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1))
                    { FillColor = Color.DarkBlue, Hatch = pat, StrokeVisible = false };

                    gs.Clear(Color.White); gw.Clear(Color.White);
                    ShapeRenderer.Render(gs, leftFrame, Color.Black, 8);
                    ShapeRenderer.Render(gs, rightFrame, Color.Black, 8);
                    ShapeRenderer.Render(gw, mergedFrame, Color.Black, 8);

                    int seamX = (int)Math.Round(xMid * 0.37f - 317.43f);
                    int mismatches = 0;
                    for (int y = 20; y < 180; y++)
                        for (int x = 20; x < 280; x++)
                        {
                            if (Math.Abs(x - seamX) <= 1) continue;
                            if (split.GetPixel(x, y).ToArgb() != whole.GetPixel(x, y).ToArgb()) mismatches++;
                        }
                    Program.Check(mismatches == 0, $"hatch phase mismatch across seam for {pat}: {mismatches} pixels differed");
                }
            }

            // 2. Export clip preservation
            using (var bmp = new Bitmap(400, 400, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(2f, 2f);
                using (var expected = g.Transform)
                {
                    foreach (var pat in new[] { HatchPattern.CrossHatch, HatchPattern.Brick })
                    {
                        var frame = new FrameShape(P(0, 0), P(200, 0), P(200, 200), P(0, 200))
                        { FillColor = Color.DarkBlue, Hatch = pat, StrokeVisible = false };
                        g.ResetClip();
                        g.Clear(Color.White);
                        g.SetClip(new RectangleF(50, 50, 100, 100)); // device pixels [100..300, 100..300]
                        ShapeRenderer.Render(g, frame, Color.Black, 8);
                        using (var actual = g.Transform) Program.Check(SameMatrix(expected, actual), "export clip path altered transform");
                        Program.Check(AnyNonWhite(bmp, new Rectangle(110, 110, 180, 180)), $"export clip clipped interior for {pat}");
                        int white = Color.White.ToArgb();
                        Program.Check(bmp.GetPixel(50, 50).ToArgb() == white && bmp.GetPixel(350, 350).ToArgb() == white, $"export clip leaked outside for {pat}");
                    }
                }
            }

            // 3. Rotated transform fallback
            using (var bmp = new Bitmap(300, 300, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(150, 150);
                g.RotateTransform(25f);
                g.ScaleTransform(0.8f, 0.8f);
                using (var expected = g.Transform)
                {
                    foreach (var pat in new[] { HatchPattern.CrossHatch, HatchPattern.Concrete })
                    {
                        var frame = new FrameShape(P(-100, -100), P(100, -100), P(100, 100), P(-100, 100))
                        { FillColor = Color.DarkBlue, Hatch = pat, StrokeVisible = false };
                        g.Clear(Color.White);
                        ShapeRenderer.Render(g, frame, Color.Black, 8);
                        using (var actual = g.Transform) Program.Check(SameMatrix(expected, actual), "rotated fallback altered transform");
                        Program.Check(AnyNonWhite(bmp, new Rectangle(110, 110, 80, 80)), $"rotated fallback failed to paint {pat}");
                    }
                }
            }
        });

        Program.Test("caches: tile LRU and path LRU stay bounded and invalidate on in-place mutation", () =>
        {
            HatchRenderer.ClearTiles();
            AnnotationGeometry.ClearPathCache();
            Program.Check(HatchRenderer.CachedTileCount == 0 && AnnotationGeometry.CachedPathCount == 0, "caches did not clear");

            using (var bmp = new Bitmap(120, 120, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                for (int i = 0; i < HatchRenderer.MaxCachedTiles + 20; i++)
                {
                    var shape = new FrameShape(P(0, 0), P(100, 0), P(100, 100), P(0, 100))
                    {
                        FillColor = Color.FromArgb(255, i % 250, (i * 7) % 250, 180),
                        Hatch = HatchPattern.Concrete,
                        HatchScale = 1.0 + i * 0.01,
                        StrokeVisible = false
                    };
                    ShapeRenderer.Render(g, shape, Color.Black, 8);
                }
                Program.Check(HatchRenderer.CachedTileCount > 0 && HatchRenderer.CachedTileCount <= HatchRenderer.MaxCachedTiles,
                    $"tile cache exceeded bound: {HatchRenderer.CachedTileCount}");
                Program.Check(AnnotationGeometry.CachedPathCount > 0 && AnnotationGeometry.CachedPathCount <= AnnotationGeometry.MaxCachedPaths,
                    $"path cache exceeded bound: {AnnotationGeometry.CachedPathCount}");
            }

            // In-place mutation invalidation on FrameShape and EllipseShape
            var mutableFrame = new FrameShape(P(10, 10), P(80, 10), P(80, 80), P(10, 80)) { FillColor = Color.Blue, StrokeVisible = false };
            var mutableEllipse = new EllipseShape(P(10, 10), P(80, 80)) { FillColor = Color.Red, StrokeVisible = false };
            using (var bmp = new Bitmap(300, 300, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                ShapeRenderer.Render(g, mutableFrame, Color.Black, 8);
                mutableFrame.Move(120, 0);
                var fb = AnnotationGeometry.BoundaryBounds(mutableFrame);
                Program.Check(Math.Abs(fb.Left - 130) < 0.01f, "cached FrameShape bounds stale after Move");
                g.Clear(Color.White); ShapeRenderer.Render(g, mutableFrame, Color.Black, 8);
                Program.Check(bmp.GetPixel(40, 40).ToArgb() == Color.White.ToArgb() && bmp.GetPixel(160, 40).ToArgb() == Color.Blue.ToArgb(),
                    "cached FrameShape render stale after Move");

                mutableFrame.CloudSize = 24;
                var cloudBounds = AnnotationGeometry.BoundaryBounds(mutableFrame);
                Program.Check(cloudBounds.Width > fb.Width, "cached FrameShape bounds stale after CloudSize change");

                ShapeRenderer.Render(g, mutableEllipse, Color.Black, 8);
                mutableEllipse.MovePoint(2, P(220, 220));
                var eb = AnnotationGeometry.BoundaryBounds(mutableEllipse);
                Program.Check(Math.Abs(eb.Right - 220) < 0.01f, "cached EllipseShape bounds stale after MovePoint");
                g.Clear(Color.White); ShapeRenderer.Render(g, mutableEllipse, Color.Black, 8);
                Program.Check(bmp.GetPixel(150, 150).ToArgb() == Color.Red.ToArgb(), "cached EllipseShape render stale after MovePoint");
            }

            HatchRenderer.ClearTiles();
            AnnotationGeometry.ClearPathCache();
            Program.Check(HatchRenderer.CachedTileCount == 0 && AnnotationGeometry.CachedPathCount == 0, "ClearTiles/ClearPathCache did not empty caches");
        });

        Program.Test("stroke culling: skips deep interior of axis-aligned rects/clouds; preserves edge graze, skewed, and bowtie frames", () =>
        {
            var clouded = new FrameShape(P(0, 0), P(10000, 0), P(10000, 10000), P(0, 10000))
            {
                FillColor = Color.LightBlue,
                OverrideColor = Color.Red,
                ThicknessMultiplier = 2f, // effectiveWidth = 16, half = 8
                CloudSize = 48
            };
            var reversed = new FrameShape(P(10000, 10000), P(0, 10000), P(0, 0), P(10000, 0))
            {
                FillColor = Color.LightBlue,
                OverrideColor = Color.Red,
                ThicknessMultiplier = 2f,
                CloudSize = 48
            };
            using (var bmp = new Bitmap(500, 500, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                foreach (var frame in new[] { clouded, reversed })
                {
                    // Deep interior [4000..4500, 4000..4500]: stroke must be culled, fill must render
                    g.ResetTransform(); g.TranslateTransform(-4000, -4000);
                    g.Clear(Color.White);
                    ShapeRenderer.Render(g, frame, Color.Black, 8);
                    Program.Check(bmp.GetPixel(250, 250).ToArgb() == Color.LightBlue.ToArgb(), "deep interior fill missing");
                    bool anyRed = false;
                    for (int y = 0; y < 500 && !anyRed; y += 5)
                        for (int x = 0; x < 500; x += 5)
                            if (bmp.GetPixel(x, y).R > 200 && bmp.GetPixel(x, y).B < 100) { anyRed = true; break; }
                    Program.Check(!anyRed, "stroke leaked into deep interior");

                    // Outer stroke graze: viewport covers y in [-6..-2] above the middle of the top edge y=0,
                    // clear of the cloud's rounded corners (stroke half=8 reaches y=-8)
                    g.ResetTransform(); g.TranslateTransform(-4700, 6);
                    g.Clear(Color.White);
                    g.SetClip(new RectangleF(4700, -6, 500, 4));
                    ShapeRenderer.Render(g, frame, Color.Black, 8);
                    g.ResetClip();
                    bool sawStroke = false;
                    for (int y = 0; y < 4 && !sawStroke; y++)
                        for (int x = 0; x < 500; x++)
                            if (bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) { sawStroke = true; break; }
                    Program.Check(sawStroke, "outer stroke graze near top edge was wrongly culled");
                }

                // Skewed and bowtie FrameShapes must NEVER cull stroke
                var skewed = new FrameShape(P(0, 0), P(500, 80), P(480, 500), P(-20, 420))
                { OverrideColor = Color.Red, ThicknessMultiplier = 2f };
                var bowtie = new FrameShape(P(0, 0), P(500, 500), P(500, 0), P(0, 500))
                { OverrideColor = Color.Red, ThicknessMultiplier = 2f };
                foreach (var weird in new[] { skewed, bowtie })
                {
                    g.ResetTransform();
                    g.Clear(Color.White);
                    ShapeRenderer.Render(g, weird, Color.Black, 8);
                    Program.Check(AnyNonWhite(bmp, new Rectangle(0, 0, 500, 500)), "non-axis-aligned frame stroke was wrongly culled");
                }
            }
        });

        Program.Test("performance: large hatched EllipseShape (6000x4000) renders quickly at zoom=0.30 with fractional pan", () =>
        {
            using (var bmp = new Bitmap(1920, 1080, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TranslateTransform(-123.45f, 67.89f);
                g.ScaleTransform(0.30f, 0.30f);

                foreach (var pat in new[] { HatchPattern.CrossHatch, HatchPattern.Concrete })
                {
                    var ellipse = new EllipseShape(P(0, 0), P(6000, 4000))
                    {
                        FillColor = Color.FromArgb(180, 0, 100, 200),
                        FillOpacity = 0.5,
                        Hatch = pat,
                        HatchScale = 1.0
                    };
                    ShapeRenderer.Render(g, ellipse, Color.Black, 8); // warmup
                    var sw = Stopwatch.StartNew();
                    const int iters = 5;
                    for (int i = 0; i < iters; i++) ShapeRenderer.Render(g, ellipse, Color.Black, 8);
                    sw.Stop();
                    double avgMs = sw.Elapsed.TotalMilliseconds / iters;
                    Console.WriteLine($"  PERF Ellipse 6000x4000 {pat} (1920x1080, zoom=0.30): {avgMs:F2} ms");
                    Program.Check(avgMs < 25.0, $"large hatched ellipse too slow for {pat}: {avgMs:F2} ms");
                }
            }
        });
    }
}
