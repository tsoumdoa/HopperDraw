using System;
using System.Drawing;
using System.Linq;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using hopperdraw;

internal static class ComponentOutputTests
{
    private static NativeShapeObject Native(DrawShape shape, bool onTop = false) => new NativeShapeObject(shape, Color.Black, 8, onTop);

    internal static void Run()
    {
        Program.Test("annotation statistics cover every kind, opaque placeholders, fixed order and document text order", () =>
        {
            var raw = new GH_LooseChunk("Unreadable"); new NativeShapeObject().Write(raw);
            var payload = (GH_Chunk)raw.FindChunk("Annotation"); payload.RemoveItem("FormatVersion"); payload.SetInt32("FormatVersion", 999);
            var opaque = new NativeShapeObject(); Program.Check(opaque.Read(raw) && opaque.IsOpaque, "opaque fixture");
            var annotations = new[] {
                Native(new TextShape { Text = "First Ω\nSecond line" }, true),
                Native(new CurveShape()), Native(new PolylineShape()), Native(new LineShape()),
                Native(new EllipseShape()), Native(new FrameShape()),
                Native(new TextShape { Text = "Last" }), opaque, Native(new FrameShape())
            };
            var before = annotations.Where(a => !a.IsOpaque).Select(a => ShapeSnapshot.Fingerprint(a.Shape)).ToArray();
            var stats = AnnotationStatistics.Compute(annotations);
            Program.Check(stats.Count == 9, "total excludes opaque or duplicates");
            Program.Check(stats.Shapes.SequenceEqual(new[] { "Rectangle: 2", "Ellipse: 1", "Line: 1", "Polyline: 1", "Curve: 1", "Text: 2", "Unreadable: 1" }), "kind order/counts");
            Program.Check(stats.Text.SequenceEqual(new[] { "First Ω\nSecond line", "Last" }), "text content/order changed");
            Program.Check(stats.Layers.SequenceEqual(new[] { "Behind wires: 7", "On top: 1" }), "readable layer counts");
            Program.Check(before.SequenceEqual(annotations.Where(a => !a.IsOpaque).Select(a => ShapeSnapshot.Fingerprint(a.Shape))), "statistics mutated source");
            var onlyOpaque = AnnotationStatistics.Compute(new[] { opaque });
            Program.Check(onlyOpaque.Shapes.SequenceEqual(new[] { "Unreadable: 1" }) && onlyOpaque.Text.Count == 0, "opaque used default rectangle/text");
        });
        Program.Test("empty document statistics and no-text lists are empty", () =>
        {
            var stats = AnnotationStatistics.Compute(Array.Empty<NativeShapeObject>());
            Program.Check(stats.Count == 0 && stats.Shapes.Count == 0 && stats.Text.Count == 0, "empty statistics");
            Program.Check(stats.Layers.SequenceEqual(new[] { "Behind wires: 0", "On top: 0" }), "empty layers");
            Program.Check(AnnotationStatistics.Compute(new[] { new NativeShapeObject() }).Text.Count == 0, "no text must not produce blank item");
        });
        Program.Test("Hopper Draw output names, nicknames, access, types and descriptions are stable", () =>
        {
            var component = new HopperDrawComponent();
            Program.Check(component.Name == "Hopper Draw" && component.NickName == "Hopper Draw" && component.IconDisplayMode == GH_IconDisplayMode.name && component.Message == "D D to draw", "body/name/message");
            Program.Check(component.Params.Input.Count == 0, "unexpected inputs");
            Program.Check(component.Params.Output.Select(p => p.Name).SequenceEqual(new[] { "Count", "Shapes", "Text", "Layers" }), "output names/order");
            Program.Check(component.Params.Output.Select(p => p.NickName).SequenceEqual(new[] { "N", "S", "T", "L" }), "output nicknames");
            Program.Check(component.Params.Output.Select(p => p.Access).SequenceEqual(new[] { GH_ParamAccess.item, GH_ParamAccess.list, GH_ParamAccess.list, GH_ParamAccess.list }), "output access");
            Program.Check(component.Params.Output[0] is Param_Integer && component.Params.Output.Skip(1).All(p => p is Param_String), "output types");
            Program.Check(component.Params.Output.All(p => !string.IsNullOrWhiteSpace(p.Description)), "missing description");
        });
        Program.Test("0.4.1 zero-parameter XML/binary archives upgrade without archive errors or warnings", () =>
        {
            foreach (bool binary in new[] { false, true })
            {
                var old = new ZeroParameterV041(); old.CreateAttributes(); old.Locked = true; old.Attributes.Pivot = new PointF(123, 456);
                var written = new GH_Archive(); Program.Check(written.AppendObject(old, "Component"), "old write");
                var oldChunk = written.GetRootNode.FindChunk("Component");
                Program.Check(!oldChunk.ChunkExists("param_output", 0) && !oldChunk.ChunkExists("ParameterData"), "fixture has new outputs");
                var read = new GH_Archive(); Program.Check(binary ? read.Deserialize_Binary(written.Serialize_Binary()) : read.Deserialize_Xml(written.Serialize_Xml()), "old parse");
                var component = new HopperDrawComponent(); component.CreateAttributes();
                Program.Check(read.ExtractObject(component, "Component"), "old read");
                Program.Check(read.MessageCount(false, true, true) == 0, "upgrade logged warnings/errors");
                Program.Check(component.Params.Output.Count == 4 && component.Params.Input.Count == 0, "new outputs missing");
                Program.Check(component.Locked && component.InstanceGuid == old.InstanceGuid && component.Attributes.Pivot == old.Attributes.Pivot, "old state lost");
                Program.Check(component.NickName == "Hopper Draw" && component.IconDisplayMode == GH_IconDisplayMode.name, "old HD/application mode retained");
                // Upgraded files must subsequently take the normal parameter read path.
                var saved = new GH_Archive(); Program.Check(saved.AppendObject(component, "Component"), "upgraded save");
                var again = new HopperDrawComponent(); again.CreateAttributes();
                Program.Check(saved.ExtractObject(again, "Component") && saved.MessageCount(false, true, true) == 0 && again.Params.Output.Count == 4, "upgraded reread");
            }
        });
        Program.Test("annotation mutation notifications cover text/style, layer, geometry movement and read", () =>
        {
            var annotation = Native(new TextShape { Text = "Before" }); int changes = 0;
            annotation.ObjectChanged += (sender, args) => changes++;
            var edit = (TextShape)ShapeSnapshot.Clone(annotation.Shape); edit.Text = "After"; edit.Bold = true;
            annotation.ReplaceShape(edit); Program.Check(changes > 0, "replace silent");
            int before = changes; annotation.OnTop = true; Program.Check(changes > before, "layer silent");
            before = changes; annotation.Attributes.Pivot = new PointF(40, 50); Program.Check(changes > before, "move silent");
            var raw = new GH_LooseChunk("Object"); annotation.Write(raw);
            before = changes; Program.Check(annotation.Read(raw) && changes > before, "read/undo silent");
            Program.Check(AnnotationStatistics.Compute(new[] { annotation }).Text.Single() == "After", "edited text stale");
        });
        Program.Test("2,000 annotation refresh requests schedule one deferred expiration and disposal cancels callbacks", () =>
        {
            int schedules = 0, expires = 0; Action callback = null;
            var queue = new AnnotationRefreshQueue(action => { schedules++; callback = action; }, () => expires++);
            for (int i = 0; i < 2000; i++) queue.Request();
            Program.Check(schedules == 1 && expires == 0, "burst expired immediately or queued repeatedly");
            callback(); Program.Check(expires == 1, "scheduled expiration missing");
            queue.Request(); Program.Check(schedules == 2, "later edit not scheduled");
            queue.Dispose(); callback(); queue.Request();
            Program.Check(expires == 1 && schedules == 2, "removed component retained refresh");
        });

        if (!NativeShapeTests.DocumentAvailable())
        {
            Console.WriteLine("SKIP (requires Rhino runtime): statistics solution, document event subscriptions and scheduled add/delete/paste/undo/redo refresh.");
            return;
        }
        Program.Test("document annotation events refresh output data and removal/close detach subscriptions", () =>
        {
            using (var document = new GH_Document())
            {
                var component = new HopperDrawComponent(); document.AddObject(component, false);
                var text = Native(new TextShape { Text = "One" }); document.AddObject(text, false);
                document.NewSolution(false, GH_SolutionMode.Silent);
                Program.Check(component.Params.Output[0].VolatileData.AllData(true).Single().ToString() == "1", "count not solved");
                var edit = (TextShape)ShapeSnapshot.Clone(text.Shape); edit.Text = "Two"; text.ReplaceShape(edit);
                document.NewSolution(false, GH_SolutionMode.Silent);
                Program.Check(component.Params.Output[2].VolatileData.AllData(true).Single().ToString() == "Two", "text edit not refreshed");
                document.RemoveObject(text, false); document.NewSolution(false, GH_SolutionMode.Silent);
                Program.Check(component.Params.Output[0].VolatileData.AllData(true).Single().ToString() == "0", "deletion not refreshed");
                Program.Check(component.Params.Output[2].VolatileDataCount == 0, "text not cleared");
                document.RemoveObject(component, false);
                Program.Check(ObservedDocument(component) == null, "removed observer retained document");
                document.AddObject(component, false); component.DocumentContextChanged(document, GH_DocumentContext.Close);
                Program.Check(ObservedDocument(component) == null, "closed observer retained document");
            }
        });
    }

    private static object ObservedDocument(HopperDrawComponent component) => typeof(HopperDrawComponent)
        .GetField("_document", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(component);

    // The released 0.4.1 contract: GH's standard writer, HD nickname, application
    // icon mode and no inputs/outputs. No new-class writer participates in this fixture.
    private sealed class ZeroParameterV041 : GH_Component
    {
        internal ZeroParameterV041() : base("Hopper Draw", "HD",
            "Place this component to enable drawing. Press D D on the canvas to draw; Esc returns to Select, then closes the strip.", "Params", "Util")
        { Message = "D D to draw"; }
        public override Guid ComponentGuid => HopperDrawComponent.TypeId;
        protected override void RegisterInputParams(GH_InputParamManager p) { }
        protected override void RegisterOutputParams(GH_OutputParamManager p) { }
        protected override void SolveInstance(IGH_DataAccess da) { }
    }
}
