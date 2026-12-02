using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Grasshopper.Kernel.Undo;
using Grasshopper.Kernel.Undo.Actions;
using hopperdraw;
using Rhino.Geometry;

internal static class LegacyImportTests
{
    // Fixture inputs are also compiled against the complete, unchanged 744baf6 tree.
    internal static List<DrawShape> SourceShapes()
    {
        var shapes = new List<DrawShape> {
            new LineShape(new Point3d(-20.125, 35.75, 0), new Point3d(155.5, 60, 0)),
            new FrameShape(new Point3d(10, 100, 0), new Point3d(200, 100, 0), new Point3d(200, 210, 0), new Point3d(10, 210, 0)),
            new PolylineShape(new List<Point3d> { new Point3d(250, 100, 0), new Point3d(320, 120, 0), new Point3d(290, 220, 0) }, true),
            new CurveShape(new List<Point3d> { new Point3d(350, 100, 0), new Point3d(430, 120, 0), new Point3d(390, 220, 0) }, true),
            new CurveShape(Enumerable.Range(0, 16).Select(i => new Point3d(450 + i * 7.25, 140 + Math.Sin(i) * 20, 0)).ToList(), false),
            new TextShape { Text = "Legacy text Ω\nSecond line", Anchor = new Point3d(35.125, 300.5, 0), BoxWidth = 240.5,
                StylePreset = TextStylePreset.Title, SizeMultiplier = 1.75, Bold = true, Italic = true, TextColorOverride = Color.FromArgb(211, 21, 87, 143) },
            new TextShape { Text = "Inherited base colour", Anchor = new Point3d(320, 310, 0), BoxWidth = 220 }
        };
        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            s.PersistentId = new Guid("10000000-0000-0000-0000-" + (i + 1).ToString("D12"));
            s.OverrideColor = i % 2 == 0 ? Color.FromArgb(173, 23, 67, 109) : (Color?)null;
            s.ThicknessMultiplier = .5f + i * .25f;
            s.LineType = (DashStyle)(i % 5);
            s.StrokeVisible = i % 2 == 0;
            s.FillColor = Color.FromArgb(197, 201, 157, 89);
            s.FillOpacity = .35 + i * .1;
            s.Hatch = (HatchPattern)(i + 1);
            s.HatchScale = .75 + i;
            s.HatchBackground = Color.FromArgb(143, 89, 157, 201);
            s.CloudSize = i * 3.25;
        }
        return shapes;
    }

    internal static GH_Archive Fixture(string name)
    {
        var archive = new GH_Archive();
        Program.Check(archive.Deserialize_Xml(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", name + ".xml"))), "fixture parse failed");
        return archive;
    }

    private static LegacyHopperDrawComponent Load(string name)
    {
        var shim = new LegacyHopperDrawComponent();
        Program.Check(Fixture(name).ExtractObject(shim, "Legacy"), "legacy component read failed");
        return shim;
    }

    internal static void Run()
    {
        Program.Test("v1 fixture uses hidden legacy GUID and restores all seven parameter archives and sources", () =>
        {
            var shim = Load("v1-all-shapes");
            Program.Check(shim.Exposure == GH_Exposure.hidden && shim.ComponentGuid == LegacyHopperDrawComponent.TypeId, "shim registration");
            Program.Check(shim.ImportWarning == null && shim.Payload != null, "valid fixture rejected: " + shim.ImportWarning);
            Program.Check(shim.Params.Input.Select(p => p.Name).SequenceEqual(new[] { "Active", "Show", "DrawMode", "Color", "Thickness", "LineType", "DrawOrder" }), "parameter order");
            Program.Check(!((Param_Boolean)shim.Params.Input[0]).PersistentData.AllData(true).OfType<GH_Boolean>().Single().Value &&
                !((Param_Boolean)shim.Params.Input[1]).PersistentData.AllData(true).OfType<GH_Boolean>().Single().Value, "boolean persistent data");
            Program.Check(((Param_Integer)shim.Params.Input[2]).PersistentData.AllData(true).OfType<GH_Integer>().Single().Value == 3 &&
                ((Param_Colour)shim.Params.Input[3]).PersistentData.AllData(true).OfType<GH_Colour>().Single().Value.ToArgb() == Color.Coral.ToArgb() &&
                ((Param_Number)shim.Params.Input[4]).PersistentData.AllData(true).OfType<GH_Number>().Single().Value == 12.5 &&
                ((Param_Integer)shim.Params.Input[5]).PersistentData.AllData(true).OfType<GH_Integer>().Single().Value == 4 &&
                ((Param_Integer)shim.Params.Input[6]).PersistentData.AllData(true).OfType<GH_Integer>().Single().Value == 1, "style persistent data");
            // Unresolved source GUIDs are owned by GH until Document.Read resolves them.
            Program.Check(shim.Params.Input[0].HasProxySources && shim.Params.Input[0].ProxySourceCount == 1, "source wire not loaded for GH document relinking");
        });

        Program.Test("v1 all kinds/styles fingerprint identically; native plan folds payload base style, ignores visibility/order", () =>
        {
            var source = SourceShapes(); var shim = Load("v1-all-shapes");
            Program.Check(shim.Payload.Shapes.Count == source.Count && shim.Payload.Width == 12 && shim.Payload.Color.ToArgb() == Color.DarkSlateBlue.ToArgb(), "envelope/count");
            var plan = new LegacyImportPlan(shim.Payload, shim.InstanceGuid, Array.Empty<GH_Group>());
            for (int i = 0; i < source.Count; i++)
            {
                Program.Check(ShapeSnapshot.Fingerprint(shim.Payload.Shapes[i]) == ShapeSnapshot.Fingerprint(source[i]), "v1 source shape/style changed at " + i);
                // Native objects canonically store black/8 and fold legacy base style into each leaf.
                var expected = ShapeSnapshot.Clone(source[i]);
                if (!expected.OverrideColor.HasValue) expected.OverrideColor = Color.DarkSlateBlue;
                if (expected is TextShape text && !text.TextColorOverride.HasValue) text.TextColorOverride = Color.DarkSlateBlue;
                expected.PersistentId = plan.Objects[i].InstanceGuid;
                expected.ThicknessMultiplier *= 12f / 8;
                Program.Check(ShapeSnapshot.Fingerprint(plan.Objects[i].Shape) == ShapeSnapshot.Fingerprint(expected), "native mapping/order/coordinates changed at " + i);
                Program.Check(!plan.Objects[i].Attributes.Bounds.IsEmpty, "native bounds must exist before document/group insertion");
                Program.Check(!plan.Objects[i].OnTop, "legacy DrawOrder=1 must become Behind wires");
                var raw = new GH_LooseChunk("Native"); plan.Objects[i].Write(raw);
                var loaded = new NativeShapeObject(); loaded.Read(raw);
                Program.Check(!loaded.IsOpaque && ShapeSnapshot.Same(loaded.Shape, expected), "converted native save/read");
            }
            Program.Check(ShapeSnapshot.Same(shim.Payload.Shapes[1], source[1]), "planning mutated source");
        });

        Program.Test("nested v1 containers flatten in paint order using the shared leaf reader", () =>
        {
            var shim = Load("v1-nested-groups");
            Program.Check(shim.Payload != null && shim.ImportWarning == null, "nested fixture rejected");
            Program.Check(shim.Payload.Shapes.Select(ShapeSnapshot.Fingerprint).SequenceEqual(SourceShapes().Select(ShapeSnapshot.Fingerprint)), "group leaf order/styles changed");
        });

        Program.Test("repeated conversion plans bind fresh leaf identities to native instance GUIDs and preserve effective text ink", () =>
        {
            var shim = Load("v1-all-shapes");
            var first = new LegacyImportPlan(shim.Payload, shim.InstanceGuid, Array.Empty<GH_Group>());
            var second = new LegacyImportPlan(shim.Payload, shim.InstanceGuid, Array.Empty<GH_Group>());
            Program.Check(first.Objects.Concat(second.Objects).All(o => o.Shape.PersistentId == o.InstanceGuid), "native/leaf identity mismatch");
            Program.Check(first.Objects.Concat(second.Objects).Select(o => o.Shape.PersistentId).Distinct().Count() == 2 * shim.Payload.Shapes.Count, "repeated import identity collision");
            var inherited = (TextShape)first.Objects.Last().Shape;
            Program.Check(!((TextShape)shim.Payload.Shapes.Last()).TextColorOverride.HasValue &&
                (inherited.TextColorOverride ?? first.Objects.Last().BaseColor).ToArgb() == Color.DarkSlateBlue.ToArgb(), "inherited text ink lost");
            Program.Check(first.Objects.Last().Shape.HasPaint(first.Objects.Last().BaseColor) == shim.Payload.Shapes.Last().HasPaint(shim.Payload.Color), "ghost visibility changed");
        });

        Program.Test("legacy group plan replaces membership in every containing GH group and preserves other members", () =>
        {
            var shim = Load("v1-all-shapes"); var other = Guid.NewGuid();
            var a = new GH_Group(); var b = new GH_Group(); var c = new GH_Group();
            a.AddObject(shim.InstanceGuid); a.AddObject(other); b.AddObject(shim.InstanceGuid); c.AddObject(other);
            var plan = new LegacyImportPlan(shim.Payload, shim.InstanceGuid, new[] { a, b, c });
            Program.Check(plan.Groups.Count == 2 && a.ObjectIDs.Contains(shim.InstanceGuid), "planning mutated membership");
            plan.ApplyGroups();
            foreach (var group in new[] { a, b })
                Program.Check(!group.ObjectIDs.Contains(shim.InstanceGuid) && plan.Objects.All(o => group.ObjectIDs.Contains(o.InstanceGuid)), "replacement membership");
            Program.Check(a.ObjectIDs.Contains(other) && c.ObjectIDs.SequenceEqual(new[] { other }), "unrelated membership changed");
        });

        Program.Test("legacy plan adds one enabler at the old pivot in the same groups, and skips an existing enabler", () =>
        {
            var shim = Load("v1-all-shapes"); var group = new GH_Group(); group.AddObject(shim.InstanceGuid);
            var pivot = new PointF(321,654);
            var plan = new LegacyImportPlan(shim.Payload,shim.InstanceGuid,new[]{group},false,pivot);
            Program.Check(plan.Enabler != null && plan.Enabler.Attributes.Pivot == pivot && !plan.Enabler.Locked, "missing/misplaced enabler");
            Program.Check(plan.Enabler.Params.Output.Count == 4 && AnnotationStatistics.Compute(plan.Objects).Count == shim.Payload.Shapes.Count, "import statistics/output contract");
            plan.ApplyGroups(); Program.Check(group.ObjectIDs.Contains(plan.Enabler.InstanceGuid), "enabler lost groups");
            var existing = new LegacyImportPlan(shim.Payload,shim.InstanceGuid,Array.Empty<GH_Group>(),true,pivot);
            Program.Check(existing.Enabler == null, "existing enabler duplicated");
        });

        Program.Test("malformed/unsupported/missing legacy payloads warn and round trip the original chunk unchanged", () =>
        {
            foreach (string name in new[] { "v1-malformed", "unsupported-version", "missing-payload" })
            {
                var archive = Fixture(name); var shim = Load(name);
                Program.Check(shim.Payload == null && shim.ImportWarning != null && shim.RuntimeMessages(GH_RuntimeMessageLevel.Warning).Count > 0, "bad payload not guarded");
                var original = archive.GetRootNode.FindChunk("Legacy").FindChunk("HopperDraw");
                foreach (bool binary in new[] { false, true })
                {
                    var written = new GH_Archive(); Program.Check(written.AppendObject(shim, "Legacy"), "save failed");
                    var parsed = new GH_Archive(); Program.Check(binary ? parsed.Deserialize_Binary(written.Serialize_Binary()) : parsed.Deserialize_Xml(written.Serialize_Xml()), "saved parse");
                    var result = parsed.GetRootNode.FindChunk("Legacy").FindChunk("HopperDraw");
                    Program.Check(original == null ? result == null : ShapeSerializer.Capture(original).Serialize_Xml() == ShapeSerializer.Capture(result).Serialize_Xml(), "original payload changed");
                    Program.Check(parsed.ExtractObject(shim, "Legacy") && shim.Payload == null, "repeated read changed failure");
                }
            }
        });

        Program.Test("invalid legacy envelope/style/kind/count never produces a partial conversion", () =>
        {
            foreach (Action<GH_Chunk> damage in new Action<GH_Chunk>[] {
                p => { p.RemoveItem("Thickness"); p.SetDouble("Thickness", double.NaN); },
                p => { p.RemoveItem("Color"); p.SetString("Color", "bad type"); },
                p => { var list = (GH_Chunk)p.FindChunk("Shapes"); list.RemoveItem("Count"); list.SetInt32("Count", 20001); },
                p => { var s = (GH_Chunk)p.FindChunk("Shapes").FindChunk("Shape", 0); s.RemoveItem("Kind"); s.SetInt32("Kind", 6); },
                p => { var s = (GH_Chunk)p.FindChunk("Shapes").FindChunk("Shape", 3); s.RemoveItem("HatchScale"); s.SetDouble("HatchScale", -2); },
                p => { var s = (GH_Chunk)p.FindChunk("Shapes").FindChunk("Shape", 5); s.RemoveItem("BoxWidth"); s.SetDouble("BoxWidth", -2); }
            })
            {
                var archive = Fixture("v1-all-shapes");
                var raw = archive.GetRootNode.FindChunk("Legacy");
                damage((GH_Chunk)raw.FindChunk("HopperDraw"));
                var shim = new LegacyHopperDrawComponent();
                Program.Check(shim.Read(raw) && shim.Payload == null && shim.ImportWarning != null, "invalid payload converted");
                var saved = new GH_LooseChunk("Saved"); shim.Write(saved);
                Program.Check(ShapeSerializer.Capture(raw.FindChunk("HopperDraw")).Serialize_Xml() == ShapeSerializer.Capture(saved.FindChunk("HopperDraw")).Serialize_Xml(), "damaged data lost");
            }
        });

        if (!NativeShapeTests.DocumentAvailable())
            Console.WriteLine("SKIP (requires Rhino runtime): legacy idle scheduling, file open/merge/paste, removal, modified flag and no-repeat/undo safety; pure payload/native/group plan tested above.");
        else Program.Test("conversion undo/redo restores archives and groups without importing duplicate annotations", () =>
        {
            NativeShapeTests.RegisterTypes(true);
            foreach (bool paste in new[] { false, true })
            using (var document = new GH_Document { Enabled = false })
            {
                var shim = Load("v1-all-shapes"); var group = new GH_Group(); var other = new NativeShapeObject();
                document.AddObject(other, false); document.AddObject(group, false);
                group.AddObject(other.InstanceGuid);
                // Model the paste/merge add record below the later idle conversion record.
                document.AddObject(shim, false);
                var pasteRecord = new GH_UndoRecord("Paste legacy", new GH_AddObjectAction(shim), new GH_GenericObjectAction(group));
                group.AddObject(shim.InstanceGuid);
                if (paste) document.UndoUtil.RecordEvent(pasteRecord);
                int before = document.UndoServer.UndoCount;
                document.IsModified = false;
                shim.ImportOnIdle(null, EventArgs.Empty);
                var ids = document.Objects.OfType<NativeShapeObject>().Where(o => o != other).Select(o => o.InstanceGuid).ToArray();
                Program.Check(!document.Objects.Contains(shim) && ids.Length == SourceShapes().Count && document.IsModified, "document conversion");
                Program.Check(document.UndoServer.UndoCount == before + 1, "conversion must have one undo record");
                Program.Check(ids.All(id => group.ObjectIDs.Contains(id)) && group.ObjectIDs.Contains(other.InstanceGuid), "converted groups");
                for (int repeat = 0; repeat < 3; repeat++)
                {
                    document.UndoServer.PerformUndo();
                    var restored = document.Objects.OfType<LegacyHopperDrawComponent>().Single();
                    restored.ImportOnIdle(null, EventArgs.Empty);
                    Program.Check(document.Objects.OfType<NativeShapeObject>().Count() == 1 && group.ObjectIDs.Contains(restored.InstanceGuid), "conversion undo/idle duplicated or lost group");
                    // Save/reopen with conversion undone has only the original payload, so a
                    // fresh document (no redo history) must safely convert it once.
                    var saved = new GH_LooseChunk("Undone"); restored.Write(saved);
                    using (var reopened = new GH_Document { Enabled = false })
                    {
                        var loaded = new LegacyHopperDrawComponent(); loaded.Read(saved); reopened.AddObject(loaded, false);
                        loaded.ImportOnIdle(null, EventArgs.Empty);
                        Program.Check(!reopened.Objects.OfType<LegacyHopperDrawComponent>().Any() && reopened.Objects.Count == ids.Length + 1, "reopened undone conversion");
                    }
                    if (paste)
                    {
                        document.UndoServer.PerformUndo();
                        Program.Check(!document.Objects.OfType<LegacyHopperDrawComponent>().Any(), "paste undo");
                        document.UndoServer.PerformRedo();
                        var pasted = document.Objects.OfType<LegacyHopperDrawComponent>().Single();
                        pasted.ImportOnIdle(null, EventArgs.Empty);
                        Program.Check(document.Objects.OfType<NativeShapeObject>().Count() == 1, "paste redo converted before conversion redo");
                    }
                    document.UndoServer.PerformRedo();
                    Program.Check(!document.Objects.OfType<LegacyHopperDrawComponent>().Any() &&
                        document.Objects.OfType<NativeShapeObject>().Where(o => o != other).Select(o => o.InstanceGuid).OrderBy(id => id).SequenceEqual(ids.OrderBy(id => id)), "redo changed or duplicated native objects");
                    Program.Check(ids.All(id => group.ObjectIDs.Contains(id)) && group.ObjectIDs.Contains(other.InstanceGuid), "redo groups");
                }
                document.UndoServer.PerformUndo();
                document.UndoServer.ClearRedo(); // An independent edit abandons conversion redo.
                document.Objects.OfType<LegacyHopperDrawComponent>().Single().ImportOnIdle(null, EventArgs.Empty);
                Program.Check(!document.Objects.OfType<LegacyHopperDrawComponent>().Any() && document.Objects.OfType<NativeShapeObject>().Count() == ids.Length + 1, "discarded redo blocked safe fresh conversion");
            }
        });
    }
}
