using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Undo.Actions;
using hopperdraw;

internal static class ComponentGateTests
{
    internal static void Run()
    {
        Program.Test("visible Hopper Draw enabler round-trips identity, disabled state, pivot and output identity", () =>
        {
            foreach (bool binary in new[] { false, true })
            {
                var component = new HopperDrawComponent(); component.CreateAttributes();
                component.Attributes.Pivot = new PointF(123, 456); component.Locked = true;
                var archive = new GH_Archive(); Program.Check(archive.AppendObject(component, "Gate"), "component write");
                var saved = new GH_Archive(); Program.Check(binary ? saved.Deserialize_Binary(archive.Serialize_Binary()) : saved.Deserialize_Xml(archive.Serialize_Xml()), "component archive");
                var loaded = new HopperDrawComponent(); loaded.CreateAttributes();
                Program.Check(saved.ExtractObject(loaded, "Gate"), "component read");
                Program.Check(loaded.InstanceGuid == component.InstanceGuid && loaded.Locked && loaded.Attributes.Pivot == component.Attributes.Pivot, "component state changed");
                Program.Check(loaded.Params.Output.Select(p => p.InstanceGuid).SequenceEqual(component.Params.Output.Select(p => p.InstanceGuid)), "output identity changed");
                Program.Check(loaded.ComponentGuid != new LegacyHopperDrawComponent().ComponentGuid && loaded.Exposure != GH_Exposure.hidden, "legacy GUID reused or enabler hidden");
                Program.Check(loaded.Params.Input.Count == 0 && loaded.Params.Output.Count == 4 && loaded.NickName == "Hopper Draw" && loaded.Category == "Params" && loaded.SubCategory == "Util", "component contract");
            }
        });
        Program.Test("gate decision requires any unlocked new enabler; annotations and legacy shims do not enable", () =>
        {
            var a = new HopperDrawComponent { Locked = true }; var b = new HopperDrawComponent();
            Program.Check(!DrawingGate.Enabled((System.Collections.Generic.IEnumerable<IGH_DocumentObject>)null) && !DrawingGate.Enabled(Array.Empty<IGH_DocumentObject>()), "empty canvas enabled");
            Program.Check(!DrawingGate.Enabled(new IGH_DocumentObject[] { new NativeShapeObject(), new LegacyHopperDrawComponent(), a }), "wrong objects enabled gate");
            Program.Check(DrawingGate.Enabled(new[] { a, b }), "one enabled component did not suffice");
            b.Locked = true; Program.Check(!DrawingGate.Enabled(new[] { a, b }), "all-disabled gate enabled");
            a.Locked = false; Program.Check(DrawingGate.Enabled(new[] { a, b }), "re-enabled gate blocked");
        });
        Program.Test("cached gate reads never enumerate; refresh follows add, lock, remove and load", () =>
        {
            var objects = new System.Collections.Generic.List<IGH_DocumentObject>(); int enumerations=0;
            System.Collections.Generic.IEnumerable<IGH_DocumentObject> Enumerate()
            {
                enumerations++;
                foreach (var obj in objects) yield return obj;
            }
            var cache = new DrawingGate.Snapshot(Enumerate);
            void Reads(bool expected)
            {
                int before=enumerations;
                for(int i=0;i<10000;i++) Program.Check(cache.Enabled==expected,"cached gate incorrect");
                Program.Check(enumerations==before,"hot-path read enumerated document objects");
            }
            cache.Refresh(); Reads(false);
            var a=new HopperDrawComponent(); objects.Add(a); cache.Refresh(); Reads(true);
            a.Locked=true; cache.Refresh(); Reads(false);
            var b=new HopperDrawComponent(); objects.Add(b); cache.Refresh(); Reads(true);
            objects.Remove(b); cache.Refresh(); Reads(false);
            objects.Clear(); cache.Refresh(); Reads(false);
            objects.Add(new HopperDrawComponent()); cache.Refresh(); Reads(true);
            Program.Check(enumerations==7,"refresh did not enumerate exactly once per event");
        });
        Program.Test("DD uses host timing and fresh presses, resets on interruption and remembers the session tool", () =>
        {
            var state = new DrawingActivation(); int tool = -1;
            void Change(int value) { tool = value; state.Remember(value); }
            bool Key(Keys key, int tick, bool enabled = true) => state.Route(key, enabled, tick, 500, Change);
            Program.Check(!Key(Keys.D,0,false) && !Key(Keys.R,1,false), "ungated key claimed");
            Key(Keys.D,100); Key(Keys.D,601); Program.Check(!state.Open, "slow taps opened");
            Key(Keys.D,700); Program.Check(state.Open && tool == 2, "timed taps/default tool failed");
            Key(Keys.O,701); Program.Check(tool == 6, "open strip tool failed");
            Change(-1); Program.Check(state.EscapeSelect() && !state.Open && !state.EscapeSelect(), "Select Escape closure");
            Key(Keys.D,1000); Key(Keys.R,1001); Key(Keys.D,1100); Program.Check(!state.Open, "intervening key retained tap");
            state.ResetGesture(); Key(Keys.D,1200); state.ResetGesture(); Key(Keys.D,1201); Program.Check(!state.Open, "focus/mouse reset retained tap");
            state.Close(); Key(Keys.D,int.MaxValue-100); Key(Keys.D,int.MinValue+100); Program.Check(state.Open && tool == 6, "tick rollover or remembered tool");
            Key(Keys.R,0,false); Program.Check(!state.Open, "gate loss did not close session");
            Key(Keys.D,1); Key(Keys.D|Keys.Control,2); Key(Keys.D,3); Program.Check(!state.Open, "modified key retained gesture");
        });

        if (!NativeShapeTests.DocumentAvailable())
        {
            Console.WriteLine("SKIP (requires Rhino runtime): component add/delete/disable and undo/redo hooks, document switches, legacy enabler undo, and GH image-export paint order.");
            return;
        }
        Program.Test("idle annotation selection is shared until selection or document changes", () =>
        {
            NativeShapeTests.RegisterTypes(true);
            using (var document = new GH_Document { Enabled = false })
            using (var canvas = new GH_Canvas())
            {
                canvas.Document = document;
                var controller = CanvasAnnotationController.Attach(canvas);
                var state = DrawingGate.Observe(document);
                int refreshes = 0;
                state.Changed += () => refreshes++;
                var shape = new NativeShapeObject();
                document.AddObject(shape, false);
                shape.Attributes.Selected = true;
                var selected = controller.Selected;
                Program.Check(selected.Length == 1 && selected[0] == shape && ReferenceEquals(selected, controller.Selected),
                    "idle selection was stale or rescanned");
                shape.Attributes.Selected = false;
                Program.Check(controller.Selected.Length == 0, "deselection retained an annotation");
                shape.Attributes.Selected = true;
                Program.Check(controller.Selected.Length == 1, "reselection missed an annotation");
                document.RemoveObject(shape, false);
                Program.Check(controller.Selected.Length == 0 && refreshes == 0, "deleted annotation retained or gate rescanned");
            }
        });
        Program.Test("document gate follows add/delete, disabled state, undo/redo and document switches without retaining input hooks", () =>
        {
            NativeShapeTests.RegisterTypes(true);
            using (var document = new GH_Document { Enabled = false })
            using (var other = new GH_Document { Enabled = false })
            using (var canvas = new GH_Canvas())
            using (var secondCanvas = new GH_Canvas())
            {
                // No canvas attached: cache must already follow document and component events.
                var background = new HopperDrawComponent(); document.AddObject(background,false);
                Program.Check(DrawingGate.CanEdit(document), "background document add did not enable");
                background.Locked=true; Program.Check(!DrawingGate.CanEdit(document), "background document lock did not disable");
                document.RemoveObject(background,false); Program.Check(!DrawingGate.CanEdit(document), "background document removal did not disable");
                canvas.Document = document; var controller = CanvasAnnotationController.Attach(canvas);
                secondCanvas.Document = document; var secondController=CanvasAnnotationController.Attach(secondCanvas);
                var hooks = (System.Collections.IDictionary)typeof(CanvasDrawingShortcut).GetField("Hooks", BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
                Program.Check(!hooks.Contains(canvas), "empty canvas input hook");
                var a = new HopperDrawComponent(); document.AddObject(a, false);
                Program.Check(hooks.Contains(canvas) && hooks.Contains(secondCanvas) && controller.Session.Eligible && secondController.Session.Eligible, "add did not enable both canvases");
                controller.Session.Activation.Route(Keys.D,true,1,500,controller.Session.SetTool);
                controller.Session.Activation.Route(Keys.D,true,2,500,controller.Session.SetTool);
                controller.Session.Draft.Down(2,new Rhino.Geometry.Point3d(0,0,0),Point.Empty,1,false,1);
                a.Locked = true;
                Program.Check(!hooks.Contains(canvas) && !controller.Session.Draft.Active && !controller.Session.Activation.Open && controller.Session.DrawMode == -1, "disable retained drawing state/hook");
                Program.Check(!hooks.Contains(secondCanvas) && !secondController.Session.Eligible,"lock did not disable second canvas");
                a.Locked = false; var b = new HopperDrawComponent(); document.AddObject(b,false);
                document.RemoveObject(a,false); Program.Check(controller.Session.Eligible, "extra component failed to enable");
                document.UndoUtil.RecordEvent("Remove enabler", new GH_RemoveObjectAction(b)); document.RemoveObject(b,false);
                Program.Check(!controller.Session.Eligible && !hooks.Contains(canvas), "last deletion did not disable");
                document.UndoServer.PerformUndo(); Program.Check(controller.Session.Eligible && hooks.Contains(canvas), "undo did not enable");
                document.UndoServer.PerformRedo(); Program.Check(!controller.Session.Eligible && !hooks.Contains(canvas), "redo did not disable");
                document.AddObject(new HopperDrawComponent(),false); canvas.Document = other;
                Program.Check(!hooks.Contains(canvas) && !controller.Session.Activation.Open, "document switch retained hook/strip");
                canvas.Document = document; Program.Check(hooks.Contains(canvas) && !controller.Session.Activation.Open, "return to document did not reset strip");
                controller.Dispose(); secondController.Dispose(); Program.Check(!hooks.Contains(canvas) && !hooks.Contains(secondCanvas), "dispose retained hook");
            }
        });
        Program.Test("GH high-resolution export paints behind-wires annotations above groups in either document order without an enabler", () =>
        {
            foreach (bool groupFirst in new[] { false, true })
            using (var document = new GH_Document { Enabled = false })
            using (var canvas = new GH_Canvas())
            {
                var frame = new FrameShape(new Rhino.Geometry.Point3d(20,20,0),new Rhino.Geometry.Point3d(220,20,0),
                    new Rhino.Geometry.Point3d(220,220,0),new Rhino.Geometry.Point3d(20,220,0))
                    { FillColor=Color.Red, FillOpacity=1, StrokeVisible=false };
                var shape = new NativeShapeObject(frame,Color.Black,8);
                var group = new Grasshopper.Kernel.Special.GH_Group { Colour=Color.FromArgb(255,0,0,255) };
                if (groupFirst) document.AddObject(group,false);
                document.AddObject(shape,false);
                if (!groupFirst) document.AddObject(group,false);
                group.AddObject(shape.InstanceGuid); group.ExpireCaches();
                canvas.Document=document; NativeAnnotationPainter.Attach(canvas);
                try
                {
                    foreach (float zoom in new[] { .25f, 1f, 2f })
                    {
                        var viewport=new GH_Viewport(Point.Empty,zoom) { Width=500,Height=500 };
                        using (var bitmap=canvas.GenerateHiResImageTile(viewport,Color.White))
                            Program.Check(bitmap!=null && bitmap.GetPixel((int)(100*zoom),(int)(100*zoom)).ToArgb()==Color.Red.ToArgb(), "group covered annotation in GH export");
                    }
                }
                finally { NativeAnnotationPainter.Detach(canvas); }
            }
        });
    }
}
