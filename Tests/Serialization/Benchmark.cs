using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using Grasshopper.GUI.Canvas;
using hopperdraw;
using Rhino.Geometry;

// dotnet run --project Tests/Serialization -c Release -- --bench [scene name]
// Annotation cost of one 1920x1080 canvas repaint in ms, direct / layer. The two alternate, because the CPU clock drifts
// far more between runs than between neighbouring rounds.
internal static class Benchmark
{
    private const int Rounds = 5, Frames = 15, Warm = 3;
    private static readonly GH_CanvasChannel[] Channels = { GH_CanvasChannel.First, GH_CanvasChannel.Wires, GH_CanvasChannel.Objects, GH_CanvasChannel.Overlay };

    private static Point3d P(double x, double y) => new Point3d(x, y, 0);
    private static FrameShape Frame(double x, double y, double w = 300, double h = 200) => new FrameShape(P(x, y), P(x + w, y), P(x + w, y + h), P(x, y + h));
    private static T With<T>(T shape, Action<T> style) { style(shape); return shape; }
    private static CurveShape Pen(int seed, double x, double y, int samples)
    {
        var random = new Random(seed); var raw = new List<Point3d>(); double angle = random.NextDouble() * 6;
        for (int i = 0; i < samples; i++) { angle += (random.NextDouble() - .5) * .8; x += Math.Cos(angle) * 5; y += Math.Sin(angle) * 5; raw.Add(P(x, y)); }
        return FreehandStroke.Process(raw, 1, SmoothingLevel.Medium, 1);
    }
    private static TextShape Text(double x, double y, int k, bool box = false)
    {
        var text = new TextShape { Text = k % 3 == 0 ? "Facade panels" : "Note " + k + ": check the offset distance here\nthen rebuild the surface", Anchor = P(x, y) };
        text.SetPreset(k % 3 == 0 ? TextStylePreset.Title : k % 3 == 1 ? TextStylePreset.Body : TextStylePreset.Subtitle);
        if (box) { text.BoxWidth = 260; text.StrokeVisible = true; text.FillColor = Color.LightYellow; }
        return text;
    }
    private static NativeShapeObject Native(DrawShape shape) { shape.ThicknessMultiplier = .5f; return new NativeShapeObject(shape, Color.Black, 8); }
    private static List<NativeShapeObject> Grid(int count, int columns, Func<int, double, double, DrawShape> make) =>
        Enumerable.Range(0, count).Select(i => Native(make(i, i % columns * 340, i / columns * 240))).ToList();
    private static List<NativeShapeObject> Mixed(int count, int columns) => Grid(count, columns, (i, x, y) =>
    {
        switch (i % 8)
        {
            case 0: return With(Frame(x, y), f => f.FillColor = Color.FromArgb(220, 235, 250));
            case 1: return Text(x, y, i);
            case 2: return Pen(i, x + 100, y + 100, 120);
            case 3: return With(Frame(x, y), f => { f.FillColor = Color.SteelBlue; f.Hatch = HatchPattern.Diagonal; });
            case 4: return new PolylineShape(new List<Point3d> { P(x, y), P(x + 150, y + 80), P(x + 280, y + 20), P(x + 300, y + 190) });
            case 5: return With(Frame(x, y), f => f.CloudSize = 24);
            case 6: return Text(x, y, i, true);
            default: return With(new EllipseShape(P(x, y), P(x + 300, y + 200)), e => e.LineType = DashStyle.Dash);
        }
    });
    // Six large frames around nine shapes and a title each: overlap is the rule, not the exception.
    private static List<NativeShapeObject> Zones(bool hatched, bool frameAfterTitle)
    {
        var shapes = new List<DrawShape>();
        for (int z = 0; z < 6; z++)
        {
            double x = z % 3 * 1200, y = z / 3 * 1000; var zone = Frame(x, y, 1120, 920);
            if (hatched) { zone.FillColor = Color.SteelBlue; zone.Hatch = HatchPattern.Diagonal; }
            else if (!frameAfterTitle) zone.FillColor = Color.FromArgb(0xC4, 0xDA, 0xFF);
            var title = Text(x + 20, y + 20, 0);
            shapes.AddRange(frameAfterTitle ? new DrawShape[] { title, zone } : new DrawShape[] { zone, title });
            for (int k = 0; k < 9; k++)
            {
                double u = x + 30 + k % 3 * 360, v = y + 130 + k / 3 * 260;
                shapes.Add(k % 3 == 0 ? With(Frame(u, v), f => f.CloudSize = 24) : k % 3 == 1 ? (DrawShape)Text(u, v, 1) : Pen(k + z, u + 100, v + 100, 60));
            }
        }
        return shapes.Select(Native).ToList();
    }

    private static readonly (string name, float zoom, Func<List<NativeShapeObject>> make)[] Scenes =
    {
        ("30 mixed", .8f, () => Mixed(30, 6)),
        ("120 mixed", .4f, () => Mixed(120, 12)),
        ("400 mixed", .22f, () => Mixed(400, 22)),
        ("400 mixed, close up", 1, () => Mixed(400, 22)),
        ("2000 mixed, close up", 1, () => Mixed(2000, 45)),
        ("50 frames", .5f, () => Grid(50, 10, (i, x, y) => Frame(x, y))),
        ("50 dashed frames", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => f.LineType = DashStyle.Dash))),
        ("50 solid fills", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => { f.FillColor = Color.LightBlue; f.StrokeVisible = false; }))),
        ("50 clouds", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => f.CloudSize = 24))),
        ("50 pen strokes", .5f, () => Grid(50, 10, (i, x, y) => Pen(i, x + 100, y + 100, 200))),
        ("50 dashed pen strokes", .5f, () => Grid(50, 10, (i, x, y) => With(Pen(i, x + 100, y + 100, 200), c => c.LineType = DashStyle.Dash))),
        ("50 texts", .5f, () => Grid(50, 10, (i, x, y) => Text(x, y, i))),
        ("50 hatches", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => { f.FillColor = Color.SteelBlue; f.Hatch = HatchPattern.Concrete; f.StrokeVisible = false; }))),
        ("50 outlined hatches", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => { f.FillColor = Color.SteelBlue; f.Hatch = HatchPattern.Concrete; }))),
        ("50 clouded hatches", .5f, () => Grid(50, 10, (i, x, y) => With(Frame(x, y), f => { f.FillColor = Color.SteelBlue; f.Hatch = HatchPattern.Concrete; f.CloudSize = 24; }))),
        ("5 big translucent fills", .5f, () => Grid(5, 5, (i, x, y) => With(Frame(i * 40, i * 40, 3600, 1900), f => f.FillColor = Color.FromArgb(120, 220, 235, 250)))),
        ("6 tinted zones", .5f, () => Zones(false, false)),
        ("6 zones over titles", .5f, () => Zones(false, true)),
        ("6 hatched zones", .5f, () => Zones(true, false)),
    };

    private static double Median(Action<int> frame)
    {
        for (int i = 0; i < Warm; i++) frame(i);
        var times = new double[Frames]; var watch = new Stopwatch();
        for (int i = 0; i < Frames; i++) { watch.Restart(); frame(Warm + i); times[i] = watch.Elapsed.TotalMilliseconds; }
        Array.Sort(times); return times[Frames / 2];
    }

    internal static void Run(string only)
    {
        Console.WriteLine($"{"direct / layer, ms",-26}{"still",15}{"pan",15}{"zoom",15}{"drag one",15}{"select all",15}");
        using (var surface = new HdcSurface(1920, 1080))
            foreach (var scene in Scenes.Where(s => only == null || s.name == only))
            {
                var shapes = scene.make(); var dragged = shapes[Math.Min(8, shapes.Count - 1)].Attributes; var home = dragged.Pivot;
                AnnotationLayer layer = null; bool selected = false;
                void Paint(float zoom, int tx, int ty)
                {
                    var g = surface.Project(zoom, tx, ty);
                    if (layer == null || !layer.Paint(shapes, g)) NativeAnnotationPainter.Draw(shapes, g, zoom);
                    foreach (var channel in Channels) foreach (var shape in shapes) ((NativeShapeAttributes)shape.Attributes).Draw(g, channel, zoom, selected);
                    g.Flush(FlushIntention.Sync);
                }
                void Drag(int i) { dragged.Pivot = new PointF(home.X + 2 * i, home.Y + i); dragged.ExpireLayout(); }
                var columns = new Action<int>[]
                {
                    i => Paint(scene.zoom, 10, 7),
                    i => Paint(scene.zoom, 10 - 7 * i, 7 - 5 * i),
                    i => Paint(scene.zoom * (1 + .002f * (i % 5)), 10, 7),
                    i => { Drag(i); Paint(scene.zoom, 10, 7); },
                    i => Paint(scene.zoom, 10, 7),
                };
                Console.Write($"{scene.name,-26}");
                for (int c = 0; c < columns.Length; c++)
                {
                    var best = new[] { double.MaxValue, double.MaxValue };
                    foreach (var shape in shapes) shape.Attributes.Selected = c == 4;
                    selected = c == 4;
                    for (int round = 0; round < 2 * Rounds; round++)
                        using (layer = round % 2 == 0 ? null : new AnnotationLayer(null))
                            best[round % 2] = Math.Min(best[round % 2], Median(columns[c]));
                    layer = null; Drag(0);
                    Console.Write($"{best[0],8:0.00} /{best[1],5:0.00}");
                }
                Console.WriteLine();
            }
    }
}
