using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper.GUI.Canvas;
using hopperdraw;
using Rhino.Geometry;

internal static class CurrentStyleTests
{
    private sealed class Settings : CurrentStyleSettings
    {
        internal readonly Dictionary<string, string> Values = new Dictionary<string, string>();
        internal int Writes, Flushes;
        internal bool Fail;
        internal override string Read(string key) { if (Fail) throw new InvalidOperationException("unavailable"); return Values.TryGetValue(key, out string value) ? value : null; }
        internal override void Write(string key, string value) { if (Fail) throw new InvalidOperationException("unavailable"); Writes++; Values[key] = value; }
        internal override void Flush() { Flushes++; }
        internal void Put(string key, string value) => Values["HopperDraw.CurrentStyle." + key] = value;
    }
    private static NativeShapeObject Object(DrawShape shape) => new NativeShapeObject(shape, Color.Black, 8);
    private static FrameShape Frame() => new FrameShape(new Point3d(10, 20, 0), new Point3d(110, 20, 0), new Point3d(110, 120, 0), new Point3d(10, 120, 0));
    private static ToolStripMenuItem Item(ToolStripItemCollection items, string name) => items.OfType<ToolStripMenuItem>().Single(i => i.Name == name);
    private static void Same(CurrentStyle a, CurrentStyle b)
    {
        Program.Check(a.GeometrySample().SameStyle(b.GeometrySample()), "geometric settings changed");
        Program.Check(a.TextSample().SameStyle(b.TextSample()) && a.TextSample().SameTextStyle(b.TextSample()), "text settings changed");
    }

    internal static void Run()
    {
        Program.Test("current style: selection and target reads are neutral", () =>
        {
            var settings = new Settings(); var current = new CurrentStyle(settings); int changes = 0;
            current.Changed += () => changes++;
            var original = new CurrentStyle(null);
            var obj = Object(new TextShape { Text = "Selected", Bold = true, SizeMultiplier = 3, TextColorOverride = Color.Red, FillColor = Color.Blue, CloudSize = 48 });
            obj.Attributes.Selected = true;
            var target = new SelectionTarget(new[] { obj }, current);
            Program.Check(target.Shapes.Length == 1 && target.Texts[0].Bold && target.FillShapes.Length == 1, "selection not read");
            Same(current, original);
            Program.Check(settings.Writes == 0 && changes == 0, "selection wrote current style");
        });

        Program.Test("current style: a remembered hatch draws and stroke picks re-enable a remembered stroke-off", () =>
        {
            var current = new CurrentStyle(null);
            var obj = Object(Frame()); var target = new SelectionTarget(new[] { obj }, current);
            target.Hatch(HatchPattern.Diagonal);
            var sample = current.GeometrySample();
            Program.Check(sample.Hatch == HatchPattern.Diagonal && sample.FillColor.HasValue, "remembered hatch has no ink");
            target.StrokeNone();
            Program.Check(!current.GeometrySample().StrokeVisible, "stroke-off not remembered");
            var other = new SelectionTarget(new[] { Object(Frame()) }, current);
            other.StrokeColor(Color.Red);
            Program.Check(current.GeometrySample().StrokeVisible && current.GeometrySample().OverrideColor == Color.Red, "stroke colour pick left the pen strokeless");

            var settings = new Settings(); var stored = new CurrentStyle(settings);
            new SelectionTarget(new[] { Object(Frame()) }, stored).Hatch(HatchPattern.Diagonal);
            new SelectionTarget(new[] { Object(Frame()) }, stored).FillColor(null);
            var reloaded = new CurrentStyle(settings).GeometrySample();
            Program.Check(reloaded.Hatch == HatchPattern.Diagonal && !reloaded.FillColor.HasValue, "loading revived an explicitly cleared fill");
        });

        Program.Test("current style: a selection edit remembers only the named attribute", () =>
        {
            var current = new CurrentStyle(null);
            var selected = Frame(); selected.ThicknessMultiplier = 5; selected.OverrideColor = Color.Blue;
            selected.FillColor = Color.Gold; selected.CloudSize = 96; selected.LineType = DashStyle.Dot; selected.StrokeVisible = false;
            var obj = Object(selected); var target = new SelectionTarget(new[] { obj }, current);
            target.StrokeWidth(2);
            Program.Check(obj.Shape.StrokeVisible && obj.Shape.ThicknessMultiplier == 2, "selection width/reveal missing");
            var expected = new FrameShape { ThicknessMultiplier = 2 };
            Program.Check(current.GeometrySample().SameStyle(expected), "selection properties leaked into pen");
            Program.Check(current.TextSample().ThicknessMultiplier == .5f && !current.TextSample().StrokeVisible, "geometric width leaked to text border");

            var text = Object(new TextShape { Text = "Hidden border", SizeMultiplier = 3, Bold = true, CloudSize = 48, BoxWidth = 100 });
            new SelectionTarget(new[] { text }, current).StrokeWidth(1);
            Program.Check(text.Shape.StrokeVisible && !current.TextSample().StrokeVisible, "selection reveal replayed against text pen");
            new SelectionTarget(new[] { text }, current).Size(4);
            var next = current.TextSample();
            Program.Check(next.SizeMultiplier == 4 && !next.Bold && next.BoxWidth == null && next.CloudSize == 0, "text geometry or other typography copied");
            Program.Check(next.Anchor == Point3d.Origin, "text placement remembered");
        });

        Program.Test("current style: mixed selections preserve unrelated values and target eligible families", () =>
        {
            var current = new CurrentStyle(null);
            var line = Object(new LineShape(new Point3d(0, 0, 0), new Point3d(100, 0, 0)) { ThicknessMultiplier = 3, OverrideColor = Color.Blue });
            var text = Object(new TextShape { Text = "Mixed", SizeMultiplier = 2, Bold = true });
            var target = new SelectionTarget(new[] { line, text }, current);
            target.StrokeDash(DashStyle.Dot);
            Program.Check(line.Shape.ThicknessMultiplier == 3 && line.Shape.OverrideColor == Color.Blue && !text.Shape.StrokeVisible, "mixed dash changed other properties");
            Program.Check(current.GeometrySample().LineType == DashStyle.Dot && current.TextSample().LineType == DashStyle.Dot, "mixed dash not remembered in both families");
            target.FillColor(Color.Gold);
            Program.Check(line.Shape.FillColor == null && text.Shape.FillColor == Color.Gold, "fill reached open geometry");
            Program.Check(current.GeometrySample().FillColor == null && current.TextSample().FillColor == Color.Gold, "fill remembered for an ineligible family");
            target.ToggleItalic();
            Program.Check(current.TextSample().Italic && !current.TextSample().Bold && current.TextSample().SizeMultiplier == 1, "mixed typography copied unrelated values");
        });

        Program.Test("current style: shared geometric ink and text glyphs keep text borders independent", () =>
        {
            var current = new CurrentStyle(null);
            var frame = Object(Frame()); var text = Object(new TextShape { Text = "Ink" });
            var geometry = new SelectionTarget(new[] { frame }, current); var typography = new SelectionTarget(new[] { text }, current);
            geometry.StrokeColor(Color.Red);
            Program.Check(current.TextSample().TextColorOverride == Color.Red && current.TextSample().OverrideColor == null, "geometric ink did not reach glyphs or changed border");
            typography.TextColor(Color.Blue);
            Program.Check(current.GeometrySample().OverrideColor == Color.Blue && current.TextSample().TextColorOverride == Color.Blue, "glyph ink did not reach geometric stroke");
            typography.StrokeColor(Color.Green);
            Program.Check(current.TextSample().OverrideColor == Color.Green && current.TextSample().TextColorOverride == Color.Blue && current.GeometrySample().OverrideColor == Color.Blue, "text border leaked to ink");
            typography.TextColor(null);
            Program.Check(current.GeometrySample().OverrideColor == null && current.TextSample().TextColorOverride == null, "default ink not shared");
        });

        Program.Test("current style: hatch ink is the style's own rule and cloud edits never leak", () =>
        {
            var settings = new Settings(); var current = new CurrentStyle(settings);
            var shape = Object(Frame()); var target = new SelectionTarget(new[] { shape }, current);
            target.Hatch(HatchPattern.CrossHatch);
            Program.Check(shape.Shape.FillColor.HasValue && current.GeometrySample().FillColor == AnnotationPalette.Entries[0].Ink, "remembered hatch lacks its own ink");
            int writes = settings.Writes;
            target.Cloud(48);
            Program.Check(shape.Shape.CloudSize == 48 && current.GeometrySample().CloudSize == 0 && settings.Writes == writes, "cloud remembered");
            target.StrokeWidth(.25f);
            Program.Check(shape.Shape.CloudSize == 48 && current.GeometrySample().CloudSize == 0, "width copied or cleared selected cloud");
            var newShape = Frame(); newShape.CloudSize = 96; current.Apply(newShape);
            Program.Check(newShape.CloudSize == 0 && newShape.TopLeft == new Point3d(10, 20, 0), "new-shape cloud or placement changed");
        });

        Program.Test("current style: formatting existing text remembers explicit typography without replaying box fitting", () =>
        {
            var current = new CurrentStyle(null);
            var old = new TextShape { Text = "Existing", Anchor = new Point3d(900, 800, 0), BoxWidth = 100, Bold = true, CloudSize = 48 };
            var edit = new TextEditSession(null, null, old, false); int changes = 0;
            var target = new TextEditTarget(edit, current, () => changes++);
            target.Size(4); target.ToggleItalic(); target.TextColor(Color.Red);
            var next = current.TextSample();
            Program.Check(next.SizeMultiplier == 4 && next.Italic && !next.Bold && next.TextColorOverride == Color.Red, "existing-text formatting not remembered");
            Program.Check(next.BoxWidth == null && next.Anchor == Point3d.Origin && next.CloudSize == 0 && !next.StrokeVisible, "editor geometry or box style leaked");
            Program.Check(edit.StyleEdited && changes == 3 && edit.Draft.BoxWidth >= edit.Draft.MinBoxWidth && old.BoxWidth == 100, "edit buffer or local fit broken");
        });

        Program.Test("current style: settings round trip every remembered attribute and five recent colours", () =>
        {
            var settings = new Settings(); var current = new CurrentStyle(settings);
            current.Update(StyleAttribute.StrokeColor, Color.Red, true, false);
            current.Update(StyleAttribute.Width, .25f, true, false);
            current.Update(StyleAttribute.Dash, DashStyle.DashDot, true, true);
            current.Update(StyleAttribute.StrokeVisible, false, true, false);
            current.Update(StyleAttribute.FillColor, Color.Gold, true, false);
            current.Update(StyleAttribute.FillOpacity, .25, true, true);
            current.Update(StyleAttribute.Hatch, HatchPattern.Brick, true, true);
            current.Update(StyleAttribute.HatchScale, 4.0, true, true);
            current.Update(StyleAttribute.HatchBackground, Color.LightGray, true, true);
            current.Update(StyleAttribute.StrokeColor, Color.Green, false, true);
            current.Update(StyleAttribute.Width, 2f, false, true);
            current.Update(StyleAttribute.StrokeVisible, true, false, true);
            current.Update(StyleAttribute.FillColor, Color.Blue, false, true);
            current.Update(StyleAttribute.Preset, TextStylePreset.Title, false, true);
            current.Update(StyleAttribute.Size, 1.5, false, true);
            current.Update(StyleAttribute.Bold, false, false, true);
            current.Update(StyleAttribute.Italic, true, false, true);
            for (int i = 0; i < 7; i++) current.Remember(Color.FromArgb(255, 10, 20, i));
            current.Remember(Color.FromArgb(255, 10, 20, 4));
            var loaded = new CurrentStyle(settings); Same(current, loaded);
            Program.Check(loaded.Recent.Count == 5 && loaded.Recent.Select(c => c.ToArgb()).SequenceEqual(current.Recent.Select(c => c.ToArgb())), "recent MRU/order/limit changed");
            Program.Check(settings.Flushes > 0 && settings.Values.Keys.All(k => !k.Contains("Cloud") && !k.Contains("Anchor") && !k.Contains("BoxWidth")), "missing persistent flush or excluded geometry saved");
        });

        Program.Test("current style: custom colours use the injected settings and palette choices preserve the five recents", () =>
        {
            var settings = new Settings(); var current = new CurrentStyle(settings);
            var target = new SelectionTarget(new[] { Object(Frame()) }, current);
            for (int i = 0; i < 6; i++) target.StrokeColor(Color.FromArgb(255, 11, 22, i));
            target.FillColor(AnnotationPalette.Entries[0].Tint); target.StrokeColor(AnnotationPalette.Entries[0].Ink);
            var loaded = new CurrentStyle(settings);
            Program.Check(loaded.Recent.Count == 5 && loaded.Recent[0].ToArgb() == Color.FromArgb(255, 11, 22, 5).ToArgb(), "custom recents used another settings adapter or palette evicted them");
            target.HatchBackground(Color.Coral);
            Program.Check(new CurrentStyle(settings).Recent[0].ToArgb() == Color.Coral.ToArgb(), "custom hatch background not remembered");
        });

        Program.Test("current style: missing, corrupt and unavailable settings fall back per attribute", () =>
        {
            Same(new CurrentStyle(new Settings()), new CurrentStyle(null));
            var settings = new Settings();
            settings.Put("Shape.Width", "NaN"); settings.Put("Shape.Dash", "999"); settings.Put("Shape.FillOpacity", "Infinity");
            settings.Put("Shape.HatchScale", "-4"); settings.Put("Shape.FillColor", "broken"); settings.Put("Shape.StrokeVisible", "maybe");
            settings.Put("Text.Size", "0"); settings.Put("Text.Preset", "-1"); settings.Put("Text.Bold", "True");
            settings.Put("Shape.StrokeColor", Color.Red.ToArgb().ToString(System.Globalization.CultureInfo.InvariantCulture));
            settings.Put("Recent", "bad,42,42,broken,43,44,45,46,47");
            var loaded = new CurrentStyle(settings);
            Program.Check(loaded.GeometrySample().ThicknessMultiplier == .5f && loaded.GeometrySample().LineType == DashStyle.Solid && loaded.GeometrySample().FillOpacity == 1 && loaded.GeometrySample().HatchScale == 1 && loaded.GeometrySample().FillColor == null && loaded.GeometrySample().StrokeVisible, "corrupt geometric values accepted");
            Program.Check(loaded.TextSample().SizeMultiplier == 1 && loaded.TextSample().StylePreset == TextStylePreset.Body && loaded.TextSample().Bold && loaded.TextSample().TextColorOverride?.ToArgb() == Color.Red.ToArgb(), "valid sibling settings lost");
            Program.Check(loaded.Recent.Count == 5 && loaded.Recent[0].ToArgb() == 42, "corrupt recents not filtered");
            settings.Fail = true; loaded = new CurrentStyle(settings); Same(loaded, new CurrentStyle(null));
            loaded.Update(StyleAttribute.Width, 2f, true, false);
            Program.Check(loaded.GeometrySample().ThicknessMultiplier == 2, "failed settings blocked editing");
        });

        Program.Test("current style: reset preserves selection and recent colours and persists defaults", () =>
        {
            var settings = new Settings(); var current = new CurrentStyle(settings);
            var shape = Object(new TextShape { Text = "Keep", Bold = true, TextColorOverride = Color.Red });
            var target = new SelectionTarget(new[] { shape }, current);
            target.Size(4); target.StrokeWidth(2); current.Remember(Color.Coral);
            string before = Program.Fingerprint(shape.Shape); int changed = 0; current.Changed += () => changed++;
            target.ResetStyle();
            Program.Check(Program.Fingerprint(shape.Shape) == before && changed == 1, "reset restyled selection or failed to notify");
            Same(current, new CurrentStyle(null)); Same(current, new CurrentStyle(settings));
            Program.Check(current.Recent.Count == 1 && current.Recent[0] == Color.Coral, "reset removed recents");
        });

        Program.Test("current style: all canvases share styles while tool and lock remain local; cloud is one shape", () =>
        {
            using (var a = new GH_Canvas()) using (var b = new GH_Canvas())
            {
                var first = CanvasAnnotationController.Attach(a, () => false); var second = CanvasAnnotationController.Attach(b, () => false);
                try
                {
                    first.Session.ResetPen(); first.Session.SetTool(2); second.Session.SetTool(5); first.Session.ToggleLock();
                    Program.Check(ReferenceEquals(first.Session.CurrentStyle, second.Session.CurrentStyle), "canvases have different styles");
                    new PenTarget(first.Session).StrokeColor(Color.Red);
                    new PenTarget(first.Session).StrokeWidth(.25f);
                    Program.Check(second.Session.TextPen.TextColorOverride == Color.Red && second.Session.TextPen.ThicknessMultiplier == .5f, "canvas shared ink or independent text border broken");
                    Program.Check(first.Session.Locked && !second.Session.Locked && second.Session.DrawMode == 5, "tool or lock shared");
                    var target = new PenTarget(first.Session); target.Cloud(48);
                    var cloud = Frame(); first.Session.ApplyPen(cloud);
                    Program.Check(cloud.CloudSize == 48 && first.Session.CurrentStyle.GeometrySample().CloudSize == 0, "pending cloud not local");
                    first.Session.Finished(); var next = Frame(); first.Session.ApplyPen(next);
                    Program.Check(next.CloudSize == 0, "locked next rectangle starts cloudy");
                    var text = new PenTarget(second.Session); text.Cloud(48);
                    Program.Check(second.Session.TextPen.StrokeVisible && !second.Session.CurrentStyle.TextSample().StrokeVisible, "cloud reveal leaked into remembered text border");
                    text.StrokeNone();
                    Program.Check(!second.Session.TextPen.StrokeVisible, "pending cloud prevented hiding the stroke");
                    second.Session.Finished(); second.Session.SetTool(5); text = new PenTarget(second.Session); text.StrokeWidth(1);
                    Program.Check(second.Session.TextPen.StrokeVisible, "editing the current text border failed to show it");
                }
                finally { first.Dispose(); second.Dispose(); CurrentStyle.Shared.Reset(); }
            }
        });

        Program.Test("current style: S/M/L/XL match bar and context menu; native rendering base stays eight", () =>
        {
            Program.Check(StyleTarget.Widths.SequenceEqual(new[] { .25f, .5f, 1f, 2f }) && StyleTarget.WidthNames.SequenceEqual(new[] { "S", "M", "L", "XL" }), "width presets changed");
            var current = new CurrentStyle(null); var shape = Object(Frame()); var target = new SelectionTarget(new[] { shape }, current);
            using (var host = new Control { Size = new Size(900, 800) }) using (var bar = new StyleBar())
            {
                bar.Attach(host); bar.Source = () => new StyleBarState { Target = target }; bar.Sync();
                bar.Activate(bar.Items.Single(i => i.Part == StyleBar.Part.Stroke));
                var cells = bar.Flyout.Cells.Where(c => c.Tip != null && c.Tip.EndsWith(" units")).ToArray();
                Program.Check(cells.Length == 4, "bar width count");
                for (int i = 0; i < cells.Length; i++) { bar.Choose(cells[i]); Program.Check(shape.Shape.ThicknessMultiplier == StyleTarget.Widths[i] && current.GeometrySample().ThicknessMultiplier == StyleTarget.Widths[i], "bar width did not write through"); }
            }
            using (var menu = new ContextMenuStrip())
            {
                AnnotationMenuBuilder.Styles(menu.Items, null, true, null, null, target.StrokeColor, target.StrokeWidth, target.StrokeDash);
                var widths = Item(menu.Items, "Thickness").DropDownItems.OfType<ToolStripMenuItem>().ToArray();
                Program.Check(widths.Select(i => i.Name).SequenceEqual(new[] { "S (2 units)", "M (4 units)", "L (8 units)", "XL (16 units)" }), "menu presets differ from bar");
                for (int i = 0; i < widths.Length; i++) { widths[i].PerformClick(); Program.Check(shape.Shape.ThicknessMultiplier == StyleTarget.Widths[i], "menu width mismatch"); }
                AnnotationMenuBuilder.Release(menu);
            }
            Program.Check(shape.BaseWidth == 8 && new FrameShape().ThicknessMultiplier == 1 && new CurrentStyle(null).GeometrySample().ThicknessMultiplier == .5f, "native defaults changed");
        });

        Program.Test("current style: selection context menus and keys remember styles; reset leaves selection intact", () =>
        {
            var current = new CurrentStyle(null); var text = Object(new TextShape { Text = "Menu" });
            using (var canvas = new GH_Canvas()) using (var menu = new ContextMenuStrip())
            {
                var controller = CanvasAnnotationController.Attach(canvas, () => false);
                try
                {
                    var session = new DrawingSession(canvas, controller, current);
                    AnnotationMenuBuilder.Selection(menu.Items, new[] { text }, session);
                    Item(Item(menu.Items, "Text").DropDownItems, "Bold").PerformClick();
                    Item(Item(menu.Items, "Fill").DropDownItems, "Opacity").DropDownItems.OfType<ToolStripMenuItem>().First().PerformClick();
                    Program.Check(current.TextSample().Bold && current.TextSample().FillOpacity == .1, "menu formatting bypassed current style");
                    var target = new SelectionTarget(new[] { text }, current);
                    target.Run(new StyleKey(StyleKeyRow.Number, 3, false));
                    Program.Check(current.GeometrySample().OverrideColor == AnnotationPalette.Entries[2].Ink, "key ink did not write through");
                    string before = Program.Fingerprint(text.Shape);
                    Item(menu.Items, "Reset style").PerformClick();
                    Program.Check(Program.Fingerprint(text.Shape) == before && !menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Name == "Use selection style for drawing"), "reset or redundant copy menu wrong");
                }
                finally { AnnotationMenuBuilder.Release(menu); controller.Dispose(); }
            }
        });

        Program.Test("current style: editing preferences leaves old XML and binary shape serialization unchanged", () =>
        {
            var old = Object(Frame()); var chunk = new GH_LooseChunk("Root"); old.Write(chunk);
            string before = chunk.Serialize_Xml(); var current = new CurrentStyle(null);
            current.Update(StyleAttribute.Width, .25f, true, true); current.Update(StyleAttribute.StrokeColor, Color.Red, true, true); current.Reset();
            foreach (bool binary in new[] { false, true })
            {
                var archive = new GH_Archive(); Program.Check(archive.AppendObject(old, "Object"), "archive append");
                var loaded = new GH_Archive(); Program.Check(binary ? loaded.Deserialize_Binary(archive.Serialize_Binary()) : loaded.Deserialize_Xml(archive.Serialize_Xml()), "archive parse");
                var restored = new NativeShapeObject(); Program.Check(loaded.ExtractObject(restored, "Object"), "extract");
                var saved = new GH_LooseChunk("Root"); restored.Write(saved);
                Program.Check(saved.Serialize_Xml() == before && restored.Shape.ThicknessMultiplier == 1 && restored.BaseWidth == 8, "old archive restyled");
            }
        });
    }
}
