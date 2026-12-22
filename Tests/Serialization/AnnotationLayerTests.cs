using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using GH_IO.Serialization;
using Grasshopper.GUI.Canvas;
using hopperdraw;
using Rhino.Geometry;

// The canvas's double buffer without a canvas: a memory HDC in the state GH leaves it in before wires.
internal sealed class HdcSurface : IDisposable
{
    internal readonly int Width, Height;
    private readonly BufferedGraphicsContext _context;
    private readonly BufferedGraphics _buffer;
    internal Graphics Graphics => _buffer.Graphics;
    internal HdcSurface(int width, int height)
    {
        Width = width; Height = height;
        _context = new BufferedGraphicsContext { MaximumBuffer = new Size(width + 1, height + 1) };
        using (var screen = Graphics.FromHwnd(IntPtr.Zero)) _buffer = _context.Allocate(screen, new Rectangle(0, 0, width, height));
    }
    internal Graphics Project(float zoom, int tx, int ty)
    {
        var g = Graphics;
        g.ResetTransform(); g.TranslateTransform(tx, ty); g.ScaleTransform(zoom, zoom);
        g.SmoothingMode = SmoothingMode.HighQuality; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        return g;
    }
    internal byte[] Pixels(Action paint)
    {
        Graphics.Clear(Color.FromArgb(212, 208, 200)); paint(); Graphics.Flush(FlushIntention.Sync);
        using (var shot = new Bitmap(Width, Height, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(shot)) _buffer.Render(g);
            var data = shot.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var pixels = new byte[data.Stride * Height]; Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            shot.UnlockBits(data); return pixels;
        }
    }
    public void Dispose() { _buffer.Dispose(); _context.Dispose(); }
}

internal static class AnnotationLayerTests
{
    private const int W = 900, H = 700;
    // Blending in the tile first may round each translucent or antialiased pixel differently: up to 3 of 255.
    // GDI+ also rounds curved edges by their device position, so today's painting panned by whole pixels differs from
    // itself on a few edge pixels per frame (measured: typically up to 35 pixels, by up to 26). Allow no more than that kind of noise.
    private const int Tolerance = 3, EdgePixels = 40, EdgeTolerance = 32;

    private static Point3d P(double x, double y) => new Point3d(x, y, 0);
    private static FrameShape Frame(double x, double y, double w, double h) => new FrameShape(P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h));
    private static NativeShapeObject Native(DrawShape shape) => new NativeShapeObject(shape, Color.Black, 8);
    private static NativeShapeAttributes Attr(NativeShapeObject shape) => (NativeShapeAttributes)shape.Attributes;
    private static void Move(NativeShapeObject shape, float dx, float dy)
    {
        var a = shape.Attributes; a.Pivot = new PointF(a.Pivot.X + dx, a.Pivot.Y + dy); a.ExpireLayout();
    }
    private static void Edit(NativeShapeObject shape, Action<DrawShape> edit)
    {
        var copy = ShapeSnapshot.Clone(shape.Shape); edit(copy); shape.ReplaceShape(copy, false);
    }

    private const float Zoom = .73f;
    private static List<NativeShapeObject> Scene()
    {
        var shapes = new List<DrawShape>
        {
            new PolylineShape(new List<Point3d> { P(60, 40), P(320, 60), P(60, 80) }) { ThicknessMultiplier = 1.5f },
            new TextShape { Text = "Italic fjord\nsecond line", Anchor = P(30, 130), Italic = true, StylePreset = TextStylePreset.Subtitle },
            new TextShape { Text = "Boxed note that wraps over several lines", Anchor = P(30, 260), BoxWidth = 230, StrokeVisible = true, FillColor = Color.LightYellow, ThicknessMultiplier = .3f },
            new TextShape { Text = "Facade panels", Anchor = P(560, 110), StylePreset = TextStylePreset.Title, Bold = true, TextColorOverride = Color.FromArgb(180, Color.DarkRed) },
            new EllipseShape(P(420, 480), P(700, 640)) { LineType = DashStyle.Dash, ThicknessMultiplier = .5f },
            new CurveShape(Enumerable.Range(0, 40).Select(i => P(700 + i * 9, 520 + 60 * Math.Sin(i * .4))).ToList()),
            Frame(760, 640, 330, 200),
        };
        shapes[6].CloudSize = 24; shapes[6].FillColor = Color.FromArgb(120, Color.SteelBlue);
        for (int i = 0; i < 3; i++)
        {
            var glass = Frame(330 + i * 70, 200 + i * 45, 260, 180);
            glass.FillColor = new[] { Color.Tomato, Color.SeaGreen, Color.RoyalBlue }[i]; glass.FillOpacity = .4; glass.ThicknessMultiplier = .5f;
            shapes.Add(glass);
        }
        for (int i = 1; i <= 10; i++)
        {
            var hatch = Frame(40 + (i - 1) % 5 * 230, 700 + (i - 1) / 5 * 130, 210, 110);
            hatch.Hatch = (HatchPattern)i; hatch.FillColor = Color.DarkSlateBlue; hatch.ThicknessMultiplier = .3f;
            if (i % 3 == 0) hatch.HatchBackground = Color.FromArgb(150, Color.Khaki);
            shapes.Add(hatch);
        }
        return shapes.Select(Native).ToList();
    }

    // Today's painting, with the layer's hatch phase.
    private static void Direct(List<NativeShapeObject> shapes, Graphics g, PointF anchor)
    {
        float zoom = g.Transform.Elements[0];
        foreach (var shape in shapes)
            if (Attr(shape).ReadyBehindWires(1) && g.IsVisible(Attr(shape).PaintBounds(zoom))) ShapeRenderer.Render(g, shape.Shape, Color.Black, 8, anchor);
    }
    private static (int max, int over) Difference(byte[] a, byte[] b, Rectangle? within = null, int width = W)
    {
        var box = within ?? new Rectangle(0, 0, width, a.Length / 4 / width); int max = 0, over = 0;
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                int i = (y * width + x) * 4, d = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
                max = Math.Max(max, d); if (d > Tolerance) over++;
            }
        return (max, over);
    }

    private static void Same((int max, int over) d, string step) =>
        Program.Check(d.max <= EdgeTolerance && d.over <= EdgePixels, $"{step}: {d.over} pixels differ by more than {Tolerance}, up to {d.max}");

    internal static void Run()
    {
        Program.Test("paint layer: one warm layer matches direct painting after every step", MatchesDirect);
        Program.Test("paint layer: paint that only just reaches another tile is not cut off", TileEdges);
        Program.Test("hatches keep their phase through whole-pixel pans, even at a rounding tie", HatchPhase);
        Program.Test("paint layer: partial repaints, resizes and two canvases on one document match direct painting", OtherViews);
        Program.Test("paint layer: only changed shapes and what paints over them are live; other tiles stay", LiveSet);
        Program.Test("paint layer: transforms other than GH's canvas projection are left to direct painting", Transforms);
        Program.Test("paint layer: a native failure falls back to direct painting and frees every handle", Failures);
        Program.Test("paint layer: a shape whose layout throws is skipped and the others stay cached", BrokenLayout);
        Program.Test("text paints with smooth edges and restores the caller's hint", TextHint);
        Program.Test("selection chrome: nothing off screen, and stamped handles match the drawn ones within half a pixel", Chrome);
    }

    private static void MatchesDirect()
    {
        var shapes = Scene(); var other = new List<NativeShapeObject> { Native(Frame(100, 100, 500, 300)), Native(new EllipseShape(P(50, 50), P(400, 500))) };
        float zoom = Zoom; int tx = 0, ty = 0, max = 0, over = 0, most = 0, frames = 0;
        using (var surface = new HdcSurface(W, H))
        using (var layer = new AnnotationLayer(() => throw new Exception("layer failed")))
        {
            void Step(string name, Action change = null)
            {
                change?.Invoke();
                // The change itself, the repaint that settles it, and a still frame.
                for (int i = 0; i < 3; i++)
                {
                    var cached = surface.Pixels(() => Program.Check(layer.Paint(shapes, surface.Project(zoom, tx, ty)), "layer declined"));
                    var direct = surface.Pixels(() => Direct(shapes, surface.Project(zoom, tx, ty), layer.HatchAnchor));
                    var d = Difference(cached, direct);
                    frames++; over += d.over; most = Math.Max(most, d.over); max = Math.Max(max, d.max);
                    Same(d, name + ", frame " + i);
                }
                Program.Check(layer.LiveCount == 0 && layer.TileCount > 0, "nothing was cached after: " + name);
            }
            void Pan(int dx, int dy) { tx += dx; ty += dy; }

            var first = surface.Pixels(() => layer.Paint(shapes, surface.Project(zoom, tx, ty)));
            var today = surface.Pixels(() => NativeAnnotationPainter.Draw(shapes, surface.Project(zoom, tx, ty), zoom));
            Program.Check(first.SequenceEqual(today), "first frame at a zoom is not today's direct frame");

            Step("repaint");
            Step("pan right", () => Pan(-130, 0)); Step("pan down", () => Pan(0, -190)); Step("pan diagonally", () => Pan(-150, -140));
            Step("pan back left", () => Pan(300, 0)); Step("pan back up", () => Pan(0, 350)); Step("pan past the origin", () => Pan(133, 77));
            for (int i = 0; i < 12; i++) Step("slow pan " + i, () => Pan(-7, -5));
            Step("drag", () => Move(shapes[0], 31.5f, 12.25f)); Step("drag over others", () => Move(shapes[8], -120, 60));
            Step("handle edit", () => Edit(shapes[4], s => s.MovePoint(2, P(760, 610))));
            Step("style", () => Edit(shapes[2], s => { s.FillColor = Color.FromArgb(90, Color.Orange); s.ThicknessMultiplier = 1; }));
            Step("edit out of view, then pan to it", () =>
            {
                void Paint() => layer.Paint(shapes, surface.Project(zoom, tx, ty));
                Pan(-500, 0); Paint(); Move(shapes[0], 40, 30); Paint(); Pan(500, 0);
            });
            Step("reorder", () => { var s = shapes[7]; shapes.RemoveAt(7); shapes.Add(s); });
            NativeShapeObject removed = shapes[3];
            Step("delete", () => shapes.RemoveAt(3)); Step("re-add", () => shapes.Add(removed));
            var text = shapes[1].Shape.PersistentId;
            Step("open the text editor", () => ShapeRenderer.EditingText.Add(text)); Step("cancel the text editor", () => ShapeRenderer.EditingText.Remove(text));
            Step("zoom out", () => zoom = .41f); Step("pan at the new zoom", () => Pan(-210, -90)); Step("zoom in", () => { zoom = 1.37f; Pan(-400, -300); });
            var document = shapes;
            Step("other document", () => { zoom = 1; tx = ty = 5; shapes = other; }); Step("back again", () => { shapes = document; zoom = Zoom; });

            layer.Paint(new List<NativeShapeObject>(), surface.Project(zoom, tx, ty));
            Program.Check(layer.TileCount == 0, "empty document kept tiles");
        }
        Console.WriteLine($"  PIXELS {frames} frames of {W}x{H}: largest difference {max}; {over} pixels over {Tolerance}, at most {most} in one frame");
    }

    private static void TileEdges()
    {
        // Each outline ends inside one tile; only its mitre, minimum pen width or glyph ink reaches the next one, which is
        // built later, when a pan brings it into view.
        var tip = Native(new PolylineShape(new List<Point3d> { P(60, 80), P(230, 100), P(60, 120) }) { ThicknessMultiplier = 1.5f });
        var hairline = Native(new LineShape(P(255.6, 40), P(255.6, 200)) { ThicknessMultiplier = .01f });
        NativeShapeObject Accents(float em, float y, int count) => Native(new TextShape { Text = "Z" + new string('\u0301', count), Anchor = P(40, y), SizeMultiplier = em / 16 });
        NativeShapeObject Italic(float em)
        {
            var f = new TextShape { Text = "f", Italic = true, SizeMultiplier = em / 16 };
            f.Anchor = P(255 - f.Layout.Padding - f.Layout.Runs[0][0].Width, 20); return Native(f);
        }
        using (var surface = new HdcSurface(W, H))
        {
            foreach (var (name, shape, across) in new[] { ("mitre", tip, true), ("hairline", hairline, true),
                ("italic 28", Italic(28), true), ("italic 48", Italic(48), true), ("italic 96", Italic(96), true),
                ("accents 28", Accents(28, 257, 6), false), ("accents 48", Accents(48, 257, 6), false), ("accents 96", Accents(96, 257, 6), false) })
                using (var layer = new AnnotationLayer(null))
                {
                    var shapes = new List<NativeShapeObject> { shape };
                    var blank = surface.Pixels(() => { }); byte[] cached = null;
                    for (int i = 0; i < 2; i++) layer.Paint(shapes, across ? surface.Project(1, W - 255, 0) : surface.Project(1, 0, -256));
                    int own = layer.TileCount; cached = surface.Pixels(() => layer.Paint(shapes, surface.Project(1, 0, 0)));
                    Program.Check(own > 0 && layer.TileCount > own, name + " was not built in two steps");
                    var beyond = across ? new Rectangle(256, 0, 256, 256) : new Rectangle(0, 0, 256, 256);
                    Program.Check(Difference(cached, blank, beyond).max > 20, name + " was cut off at the tile edge");
                    Same(Difference(cached, surface.Pixels(() => Direct(shapes, surface.Project(1, 0, 0), layer.HatchAnchor))), name);
                }
            Program.Check(!surface.Pixels(() => NativeAnnotationPainter.Draw(new[] { hairline }, surface.Project(1, 0, 0), 1)).SequenceEqual(surface.Pixels(() => { })), "direct painting culled a hairline");
            // Tile column 1 comes into view alone, wholly inside a cloud whose inward cusps reach into it from the right.
            var cloud = Frame(-1000, -1000, 1526, 4000); cloud.CloudSize = 24; cloud.ThicknessMultiplier = 2;
            using (var layer = new AnnotationLayer(null))
            {
                var shapes = new List<NativeShapeObject> { Native(cloud) }; byte[] cached = null;
                foreach (int tx in new[] { -520, -520, -300 }) cached = surface.Pixels(() => layer.Paint(shapes, surface.Project(1, tx, 0)));
                Same(Difference(cached, surface.Pixels(() => Direct(shapes, surface.Project(1, -300, 0), layer.HatchAnchor))), "cloud cusps");
            }
            // A stack of accents taller than the paint bound must not leave ink where a deletion does not look for it.
            var paper = Frame(1, 1, 209, 429); paper.FillColor = Color.White;
            using (var layer = new AnnotationLayer(null))
            {
                var shapes = new List<NativeShapeObject> { Native(paper), Accents(48, 283, 8) };
                for (int i = 0; i < 2; i++) layer.Paint(shapes, surface.Project(1, 0, 0));
                shapes.RemoveAt(1);
                Same(Difference(surface.Pixels(() => layer.Paint(shapes, surface.Project(1, 0, 0))), surface.Pixels(() => Direct(shapes, surface.Project(1, 0, 0), layer.HatchAnchor))), "deleted accents");
            }
        }
    }

    private static void HatchPhase()
    {
        // Seven 12-unit cells are 61 1/32 px here, so the phase at the anchor, 16 periods out, ends in exactly one half.
        const float zoom = 93 / 128f; var anchor = new PointF(1344, 1344); const int size = 200;
        using (var surface = new HdcSurface(size, size))
            for (int i = 1; i <= 10; i++)
            {
                var hatch = Frame(0, 0, 3000, 3000); hatch.Hatch = (HatchPattern)i; hatch.FillColor = Color.Black; hatch.StrokeVisible = false;
                byte[] At(int tx) => surface.Pixels(() => ShapeRenderer.Render(surface.Project(zoom, tx, tx), hatch, Color.Black, 8, anchor));
                var a = At(-900); var b = At(-901);
                for (int y = 0; y < size - 1; y++)
                    for (int x = 0; x < size - 1; x++)
                        Program.Check(a[((y + 1) * size + x + 1) * 4] == b[(y * size + x) * 4], hatch.Hatch + " slipped against the canvas");
            }
    }

    private static void OtherViews()
    {
        var shapes = Scene();
        using (var small = new HdcSurface(400, 300))
        using (var surface = new HdcSurface(W, H))
        using (var layer = new AnnotationLayer(null))
        using (var second = new AnnotationLayer(null))
        {
            void Check(string name, HdcSurface on, AnnotationLayer by, float zoom, int tx, int ty, Rectangle? clip = null)
            {
                Graphics Begin()
                {
                    var g = on.Project(zoom, tx, ty);
                    // WinForms clips the buffer to the invalid rectangle before OnPaint.
                    if (clip.HasValue) { g.ResetTransform(); g.SetClip(clip.Value); on.Project(zoom, tx, ty); }
                    return g;
                }
                var cached = on.Pixels(() => { by.Paint(shapes, Begin()); on.Graphics.ResetClip(); });
                var direct = on.Pixels(() => { Direct(shapes, Begin(), by.HatchAnchor); on.Graphics.ResetClip(); });
                Same(Difference(cached, direct, clip, on.Width), name);
            }
            for (int i = 0; i < 2; i++) Check("full", surface, layer, Zoom, 0, 0);
            int built = layer.Built;
            Check("partial, still", surface, layer, Zoom, 0, 0, new Rectangle(200, 180, 300, 90));
            Program.Check(layer.Built == built, "partial repaint rebuilt tiles");
            Check("partial, panned", surface, layer, Zoom, -170, -200, new Rectangle(600, 400, 300, 300));
            Check("full after partial", surface, layer, Zoom, -170, -200);
            Check("smaller window", small, layer, Zoom, -170, -200);
            Check("larger window", surface, layer, Zoom, -170, -200);
            for (int i = 0; i < 2; i++) { Check("first canvas", surface, layer, Zoom, -170, -200); Check("second canvas", surface, second, .5f, 40, 20); }
            Move(shapes[5], 20, 20);
            for (int i = 0; i < 2; i++) { Check("first canvas after a drag", surface, layer, Zoom, -170, -200); Check("second canvas after a drag", surface, second, .5f, 40, 20); }
        }
    }

    private static void LiveSet()
    {
        // Under, then a chain where each paints over the one before, then two apart (one beneath nothing, one far off).
        var under = Native(Frame(0, 0, 200, 200)); var a = Native(Frame(150, 150, 100, 100)); var b = Native(Frame(240, 240, 100, 100));
        var c = Native(Frame(330, 330, 100, 100)); var apart = Native(Frame(600, 20, 100, 100)); var far = Native(Frame(700, 550, 60, 60));
        var shapes = new List<NativeShapeObject> { under, a, b, c, apart, far };
        using (var surface = new HdcSurface(W, H))
        using (var layer = new AnnotationLayer(null))
        {
            int Built() { int before = layer.Built; layer.Paint(shapes, surface.Project(1, 0, 0)); return layer.Built - before; }
            Built(); Program.Check(layer.LiveCount == 6 && layer.TileCount == 0, "a new zoom must paint everything directly");
            Program.Check(Built() == layer.TileCount && layer.LiveCount == 0, "repaint did not settle");
            Program.Check(Built() == 0, "still repaint rebuilt tiles");

            Move(a, 2, 0); Built();
            Program.Check(layer.LiveCount == 3, "a moved shape and the chain painted over it must be live, not what it covers");
            Move(a, 2, 0); Program.Check(Built() == 0 && layer.LiveCount == 3, "next drag frame rebuilt tiles");
            Built(); Program.Check(layer.LiveCount == 0, "drag end did not settle");

            Move(far, 5, 0); int lifted = Built(), settled = Built();
            // `far` lies in tile 2..3,2: only the tiles it touches may be rebuilt.
            Program.Check(layer.LiveCount == 0 && lifted + settled <= 2, $"unrelated tiles rebuilt: {lifted} + {settled}");

            var instances = shapes.Select(s => s.Shape).ToArray();
            foreach (var shape in shapes) { Program.Check(shape.Write(new GH_LooseChunk("Save")), "write failed"); shape.Attributes.ExpireLayout(); }
            Program.Check(Built() == 0 && layer.LiveCount == 0 && shapes.Select(s => s.Shape).SequenceEqual(instances), "saving rebuilt tiles");

            layer.Paint(shapes, surface.Project(1, -5000, 0)); Program.Check(layer.TileCount == 0, "tiles far out of view were kept");
            Built();

            shapes.Remove(b); Built(); Program.Check(layer.LiveCount == 0, "a deletion is not a changed shape");
            foreach (var shape in shapes) shape.OnTop = true;
            Built(); Program.Check(layer.TileCount == 0 && layer.LiveCount == 0, "on-top shapes were painted behind wires");

            var hatches = Enumerable.Range(0, 4).Select(i => { var f = Frame(i * 150, 0, 120, 120); f.Hatch = HatchPattern.Brick; f.FillColor = Color.Gray; f.StrokeVisible = false; return Native(f); }).ToList();
            shapes = hatches; Built(); Built(); Program.Check(layer.TileCount == 0 && layer.LiveCount == 4, "hatches alone must paint directly");
            foreach (var hatch in hatches) Edit(hatch, s => s.CloudSize = 24);
            Built(); Built(); Program.Check(layer.TileCount > 0 && layer.LiveCount == 0, "clouded hatches must be cached");

            Built(); layer.Clear(); // One frame more, so that both of the lists it swaps hold shapes.
            foreach (var field in typeof(AnnotationLayer).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                Program.Check(!(field.GetValue(layer) is IEnumerable items) || !items.Cast<object>().Any(), field.Name + " survived Clear");
        }
    }

    private static void Transforms()
    {
        var shapes = Scene();
        using (var surface = new HdcSurface(W, H))
        using (var layer = new AnnotationLayer(null))
        {
            var g = surface.Project(1, 0, 0);
            void Declined(string name, Action<Graphics> transform)
            {
                g.ResetTransform(); transform(g);
                Program.Check(!layer.Paint(shapes, g) && layer.TileCount == 0, name + " was cached");
            }
            Declined("fractional target", t => t.TranslateTransform(.5f, 0));
            Declined("rotation", t => t.RotateTransform(10));
            Declined("uneven scale", t => t.ScaleTransform(1, 1.1f));
            Declined("mirroring", t => t.ScaleTransform(-1, -1));
            g.ResetTransform(); Program.Check(layer.Paint(shapes, g), "canvas projection declined");
        }
    }

    private static void Failures()
    {
        var shapes = Scene().Take(10).ToList();
        using (var surface = new HdcSurface(W, H))
        {
            var direct = surface.Pixels(() => NativeAnnotationPainter.Draw(shapes, surface.Project(Zoom, 0, 0), Zoom));
            // frame 1 builds and blits, frame 2 only blits. Fails each native call in turn until a frame needs no more.
            void FailEach(int frame, bool pixels)
            {
                bool before = false, after = false;
                for (int call = 1; ; call++)
                {
                    int repaints = 0;
                    using (var layer = new AnnotationLayer(() => repaints++))
                    {
                        for (int i = 0; i < frame; i++) layer.Paint(shapes, surface.Project(Zoom, 0, 0));
                        layer.FailAt = call;
                        bool painted = false;
                        void Frame()
                        {
                            painted = layer.Paint(shapes, surface.Project(Zoom, 0, 0));
                            if (!painted) NativeAnnotationPainter.Draw(shapes, surface.Graphics, Zoom);
                        }
                        var result = pixels ? surface.Pixels(Frame) : null; if (!pixels) Frame();
                        if (repaints == 0) { Program.Check(layer.FailAt > 0 && before && after, "did not fail on both sides of the first blit"); return; }
                        before |= !painted; after |= painted;
                        Program.Check(repaints == 1 && layer.TileCount == 0, "failure kept tiles or asked for more than one repaint");
                        if (pixels)
                        {
                            Program.Check(painted || result.SequenceEqual(direct), "failure before the first blit did not paint directly");
                            Program.Check(surface.Pixels(Frame).SequenceEqual(direct) && !painted && repaints == 1, "canvas did not stay on direct painting");
                        }
                    }
                }
            }
            FailEach(1, true); FailEach(2, true);
            // GDI+ has no handle count: leaked tiles, images or graphics show up as memory.
            FailEach(1, false);
            long Memory() { GC.Collect(); GC.WaitForPendingFinalizers(); using (var p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 >> 20; }
            long start = Memory();
            for (int i = 0; i < 40; i++) { FailEach(1, false); FailEach(2, false); }
            // The native Graphics is small and created first, so it needs many more rounds of its own to show.
            shapes = shapes.Take(1).ToList();
            for (int i = 0; i < 12000; i++)
                using (var layer = new AnnotationLayer(() => { }))
                {
                    layer.Paint(shapes, surface.Project(.1f, 0, 0)); layer.FailAt = 1; layer.Paint(shapes, surface.Project(.1f, 0, 0));
                }
            long grown = Memory() - start;
            Console.WriteLine($"  MEMORY {grown} MB after repeated native failures");
            Program.Check(grown < 8, $"native failures leaked {grown} MB");
        }
    }

    private sealed class Unmovable : LineShape
    {
        internal Unmovable(Point3d start, Point3d end) : base(start, end) { }
        public override void Move(double dx, double dy) => throw new InvalidOperationException("cannot move");
        public override DrawShape Clone() => new Unmovable(Start, End);
    }
    private static void BrokenLayout()
    {
        var shapes = Scene().Take(10).ToList(); var broken = Native(new Unmovable(P(40, 40), P(800, 700))); shapes.Insert(4, broken);
        using (var surface = new HdcSurface(W, H))
        using (var layer = new AnnotationLayer(() => throw new Exception("layer failed")))
        {
            for (int i = 0; i < 2; i++) layer.Paint(shapes, surface.Project(Zoom, 0, 0));
            for (int i = 0; i < 3; i++)
            {
                Move(broken, 5, 0); bool painted = false; // Expires the layout, which then throws once.
                var cached = surface.Pixels(() => painted = layer.Paint(shapes, surface.Project(Zoom, 0, 0)));
                Program.Check(painted && layer.TileCount > 0, "one broken shape turned the cache off");
                broken.Attributes.ExpireLayout();
                Same(Difference(cached, surface.Pixels(() => NativeAnnotationPainter.Draw(shapes, surface.Project(Zoom, 0, 0), Zoom))), "broken shape");
            }
            Program.Check(layer.LiveCount == 0, "the other shapes did not stay cached");
        }
    }

    private static void TextHint()
    {
        using (var surface = new HdcSurface(300, 80))
        {
            var text = new TextShape { Text = "Smooth", Anchor = P(5, 5), StylePreset = TextStylePreset.Subtitle }; var g = surface.Project(1, 0, 0);
            var pixels = surface.Pixels(() => ShapeRenderer.Render(g, text, Color.Black, 8));
            Program.Check(g.TextRenderingHint == TextRenderingHint.ClearTypeGridFit, "text hint not restored");
            // ClearType edges are tinted; greyscale ones keep the backdrop's channel order (212, 208, 200).
            bool ink = false;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                ink |= pixels[i] < 40;
                Program.Check(pixels[i + 2] >= pixels[i + 1] && pixels[i + 1] >= pixels[i], "text edges are tinted");
            }
            Program.Check(ink, "no text painted");
        }
    }

    // The handle as drawn before stamping: a path per handle at its exact place.
    private static void DrawnHandle(Graphics g, PointF p, float scale)
    {
        float size = 8 * scale, d = 2 * scale; var box = new RectangleF(p.X - size / 2, p.Y - size / 2, size, size);
        using (var path = new GraphicsPath())
        using (var pen = new Pen(SelectionChrome.Blue, scale))
        {
            path.AddArc(box.Left, box.Top, d, d, 180, 90); path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90); path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90); path.CloseFigure();
            g.FillPath(Brushes.White, path); g.DrawPath(pen, path);
        }
    }
    private static void Chrome()
    {
        foreach (float dpi in new[] { 96f, 144f, 192f })
        foreach (float zoom in new[] { .37f, 1f, 2f })
        foreach (var offset in new[] { new PointF(0, 0), new PointF(.3f, -.4f) })
            using (var stamped = new Bitmap(160, 160, PixelFormat.Format32bppPArgb))
            using (var drawn = new Bitmap(160, 160, PixelFormat.Format32bppPArgb))
            {
                stamped.SetResolution(dpi, dpi); drawn.SetResolution(dpi, dpi);
                // A line has one handle on each end; the far one is off the bitmap.
                var line = Native(new LineShape(P((80 + offset.X) / zoom, (80 + offset.Y) / zoom), P(9000, 80 / zoom)) { StrokeVisible = false });
                line.Attributes.Selected = true; float scale = SelectionChrome.Scale(zoom, dpi);
                using (var a = Graphics.FromImage(stamped))
                using (var b = Graphics.FromImage(drawn))
                {
                    foreach (var g in new[] { a, b }) { g.SmoothingMode = SmoothingMode.HighQuality; g.ScaleTransform(zoom, zoom); }
                    var before = a.Transform.Elements;
                    ShapeRenderer.Handles(a, line.Shape, scale);
                    Program.Check(a.Transform.Elements.SequenceEqual(before), "handles changed the transform");
                    ShapeRenderer.Outline(b, line.Shape, scale); DrawnHandle(b, line.Shape.GetPoints()[0], scale);
                }
                int max = 0; double ax = 0, ay = 0, an = 0, bx = 0, by = 0, bn = 0;
                // Around the handle only, and clear of the selection box's own lines through it.
                int r = (int)Math.Ceiling(5 * dpi / 96) + 1;
                for (int y = 80 - r; y <= 80 + r; y++)
                    for (int x = 80 - r; x <= 80 + r; x++)
                    {
                        var p = stamped.GetPixel(x, y); var q = drawn.GetPixel(x, y);
                        max = Math.Max(max, Math.Max(Math.Abs(p.A - q.A), Math.Max(Math.Abs(p.R - q.R), Math.Abs(p.G - q.G))));
                        double w = p.R, v = q.R; // Red: the white face, which the blue lines do not carry.
                        ax += w * x; ay += w * y; an += w; bx += v * x; by += v * y; bn += v;
                    }
                Program.Check(an > 0 && bn > 0, "handle missing");
                Program.Check(Math.Abs(ax / an - bx / bn) <= .51 && Math.Abs(ay / an - by / bn) <= .51, $"handle more than half a pixel off at {dpi} dpi, zoom {zoom}");
                if (offset.IsEmpty) Program.Check(max <= 2, $"handle looks different at {dpi} dpi, zoom {zoom}: {max}");
            }

        using (var surface = new HdcSurface(W, H))
        {
            byte[] Paint(NativeShapeObject shape, bool edit) => surface.Pixels(() => Attr(shape).Draw(surface.Project(1, 0, 0), GH_CanvasChannel.Overlay, 1, edit));
            var blank = surface.Pixels(() => { });
            var strokes = FreehandStroke.Process(Enumerable.Range(0, 300).Select(i => P(i * 6, 300 + 200 * Math.Sin(i * .1))).ToList(), 1, SmoothingLevel.Low, 1);
            foreach (bool edit in new[] { false, true })
            {
                var shape = Native(ShapeSnapshot.Clone(strokes)); shape.Attributes.Selected = true;
                Program.Check(!Paint(shape, edit).SequenceEqual(blank), "visible selection painted nothing");
                Move(shape, W + 40, 0); Program.Check(Paint(shape, edit).SequenceEqual(blank), "selection right of the view painted");
                Move(shape, 0, -5000); Program.Check(Paint(shape, edit).SequenceEqual(blank), "selection above the view painted");
                Move(shape, 0, 5000); shape.Attributes.Selected = false; Move(shape, -W - 40, 0);
                Program.Check(Paint(shape, edit).SequenceEqual(blank), "unselected behind-wires shape painted in the overlay");
            }
        }
    }
}
