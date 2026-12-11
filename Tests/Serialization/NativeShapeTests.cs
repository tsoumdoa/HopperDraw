using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using GH_IO.Serialization;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Undo.Actions;
using hopperdraw;
using Rhino.Geometry;

internal static class NativeShapeTests
{
    private static FrameShape Frame() => new FrameShape(new Point3d(20.123456789, 20, 0),
        new Point3d(220, 20, 0), new Point3d(220, 220, 0), new Point3d(20.123456789, 220, 0))
        { FillColor = Color.LightBlue, FillOpacity = .5, OverrideColor = Color.DarkBlue, ThicknessMultiplier = 1.5f };
    private static NativeShapeObject Native(DrawShape shape = null) => new NativeShapeObject(shape ?? Frame(), Color.Black, 8);
    private static NativeShapeAttributes Attr(NativeShapeObject shape) => (NativeShapeAttributes)shape.Attributes;
    // Earlier UI tests can make the process DPI-aware, so new bitmaps pick up the screen DPI; pin 96 for tolerance checks.
    private static Bitmap Dpi96(Bitmap bitmap) { bitmap.SetResolution(96, 96); return bitmap; }

    internal static void Run()
    {
        bool documentAvailable = DocumentAvailable();
        Program.Test("native shapes preserve XML/binary payload, layer, base style and moved pivot", () =>
        {
            foreach (DrawShape shape in new DrawShape[] { Frame(), new EllipseShape(new Point3d(20.123456789,20,0),new Point3d(220,120,0)), new CurveShape(Enumerable.Range(0, 60).Select(i => new Point3d(i * 2.123456789, 30 + Math.Sin(i), 0)).ToList()) })
            foreach (bool onTop in new[] { false, true })
            foreach (bool binary in new[] { false, true })
            {
                var original = new NativeShapeObject(shape, Color.Purple, 3, onTop);
                original.Attributes.Pivot = new PointF(70, 80);
                original.Attributes.ExpireLayout(); original.Attributes.PerformLayout();
                var archive = new GH_Archive();
                Program.Check(archive.AppendObject(original, "Native"), "native append failed");
                var copy = new GH_Archive();
                Program.Check(binary ? copy.Deserialize_Binary(archive.Serialize_Binary()) : copy.Deserialize_Xml(archive.Serialize_Xml()), "native envelope failed");
                var loaded = new NativeShapeObject();
                Program.Check(copy.ExtractObject(loaded, "Native"), "native extract failed");
                Program.Check(loaded.InstanceGuid == original.InstanceGuid && loaded.Attributes.Pivot == original.Attributes.Pivot, "identity/pivot lost");
                Program.Check(loaded.OnTop == onTop && loaded.BaseColor.ToArgb() == Color.Black.ToArgb() && loaded.BaseWidth == 8, "layer/base style lost");
                Program.Check(Program.Fingerprint(loaded.Shape) == Program.Fingerprint(original.Shape), "shape shifted or style lost");
                Program.Check(loaded.Exposure == GH_Exposure.hidden && !typeof(IGH_Component).IsAssignableFrom(loaded.GetType()), "native object exposed or a component");
            }
        });

        Program.Test("missing-plugin GH placeholder preserves a borderless native payload for later recovery", () =>
        {
            var frame = Frame(); frame.StrokeVisible = false;
            var shape = Native(frame);
            var chunk = new GH_LooseChunk("Container");
            Program.Check(shape.Write(chunk), "native write failed");
            Program.Check(chunk.FindChunk("Attributes").ItemExists("Pivot"), "missing-plugin placeholder requires explicit Pivot");
            var type = typeof(GH_Component).Assembly.GetType("Grasshopper.Kernel.Components.GH_PlaceholderComponent");
            var pluginInfo = Activator.CreateInstance(type.GetConstructors().Single().GetParameters()[2].ParameterType);
            var placeholder = (IGH_DocumentObject)Activator.CreateInstance(type,
                new object[] { NativeShapeObject.TypeId, "HopperDraw annotation", pluginInfo });
            placeholder.CreateAttributes();
            Program.Check(placeholder.Read(chunk), "SDK missing-plugin placeholder rejected native shape");
            var saved = new GH_LooseChunk("Container");
            Program.Check(placeholder.Write(saved), "SDK placeholder failed to retain original chunk");
            var recovered = new NativeShapeObject();
            Program.Check(recovered.Read(saved), "native could not recover placeholder payload");
            Program.Check(Program.Fingerprint(recovered.Shape) == Program.Fingerprint(shape.Shape), "placeholder changed geometry/style");
        });

        DocumentTest(documentAvailable, "hidden native type loads through GH compiled-object registration and real clipboard group GUID remapping", () =>
        {
            RegisterTypes(true);
            using (var source = new GH_Document { Enabled = false })
            using (var destination = new GH_Document { Enabled = false })
            {
                var shape = Native(); var group = new GH_Group();
                Program.Check(source.AddObject(shape, false) && source.AddObject(group, false), "source add failed");
                group.AddObject(shape.InstanceGuid);
                shape.Attributes.Selected = group.Attributes.Selected = true;
                Program.Check(group.Objects().Single() == shape, "source group membership failed");
                var io = new GH_DocumentIO { Document = source };
                // Local GH clipboard uses the actual Document.Write(selectedObjects)/archive/Read path,
                // without touching the user's system clipboard. GH's paste interaction then mutates IDs.
                Program.Check(io.Copy(GH_ClipboardType.Local, true), "GH clipboard copy failed");
                Program.Check(io.Paste(GH_ClipboardType.Local), "GH clipboard paste failed");
                using (var pasted = io.Document)
                {
                    var copiedShape = pasted.Objects.OfType<NativeShapeObject>().Single();
                    var copiedGroup = pasted.Objects.OfType<GH_Group>().Single();
                    Program.Check(Program.Fingerprint(copiedShape.Shape) == Program.Fingerprint(shape.Shape), "clipboard changed payload");
                    pasted.MutateAllIds();
                    Program.Check(copiedShape.InstanceGuid != shape.InstanceGuid && copiedGroup.InstanceGuid != group.InstanceGuid, "paste IDs not changed");
                    Program.Check(copiedGroup.ObjectIDs.SequenceEqual(new[] { copiedShape.InstanceGuid }), "group ID reference not remapped");
                    Program.Check(destination.MergeDocument(pasted), "paste merge failed");
                    Program.Check(copiedGroup.Objects().Single() == copiedShape && copiedGroup.ObjectsRecursive().Single() == copiedShape, "pasted group does not resolve native child");
                }
            }
        });

        Program.Test("headless native/group archive and GH group reference remapping (clipboard primitives)", () =>
        {
            RegisterTypes();
            foreach (bool binary in new[] { false, true })
            {
                var shape = Native(); var group = new GH_Group(); group.CreateAttributes();
                group.AddObject(shape.InstanceGuid);
                var archive = new GH_Archive();
                Program.Check(archive.AppendObject(shape, "Shape") && archive.AppendObject(group, "Group"), "group archive write failed");
                var parsed = new GH_Archive();
                Program.Check(binary ? parsed.Deserialize_Binary(archive.Serialize_Binary()) : parsed.Deserialize_Xml(archive.Serialize_Xml()), "group envelope failed");
                var copied = new NativeShapeObject(); var copiedGroup = new GH_Group(); copiedGroup.CreateAttributes();
                Program.Check(parsed.ExtractObject(copied, "Shape") && parsed.ExtractObject(copiedGroup, "Group"), "group archive read failed");
                var oldShape = copied.InstanceGuid; var oldGroup = copiedGroup.InstanceGuid;
                // The same two primitives used by GH_Document.MutateAllIds, without a document.
                copied.Attributes.NewInstanceGuid(); copiedGroup.Attributes.NewInstanceGuid();
                ((IGH_InstanceGuidDependent)copied).InstanceGuidsChanged(new SortedDictionary<Guid, Guid> { { oldShape,copied.InstanceGuid } });
                Program.Check(copied.Shape.PersistentId!=shape.Shape.PersistentId,"pasted text/editor identity collides with source");
                ((IGH_InstanceGuidDependent)copiedGroup).InstanceGuidsChanged(new SortedDictionary<Guid, Guid>
                    { { oldShape, copied.InstanceGuid }, { oldGroup, copiedGroup.InstanceGuid } });
                Program.Check(copied.InstanceGuid != shape.InstanceGuid && copiedGroup.InstanceGuid != group.InstanceGuid, "IDs not regenerated");
                Program.Check(copiedGroup.ObjectIDs.SequenceEqual(new[] { copied.InstanceGuid }), "GH group did not remap native membership");
            }
        });

        Program.Test("native Pivot and GH_PivotAction translate and restore exact geometry through repeated undo/redo", () =>
        {
            foreach (var shape in new[] { Native(), Native(new CurveShape(Enumerable.Range(0, 60).Select(i => new Point3d(20.123456789 + i, Math.Sin(i), 0)).ToList())) })
            {
                    string before = Program.Fingerprint(shape.Shape);
                    var points = shape.Shape is FrameShape frame ? new[] { frame.TopLeft, frame.TopRight, frame.BottomRight, frame.BottomLeft } : ((CurveShape)shape.Shape).Points.ToArray();
                    var pivot = shape.Attributes.Pivot;
                    var action = new GH_PivotAction(shape);
                    // Invoke the SDK action's actual implementation without its document lookup.
                    var swap = typeof(GH_PivotAction).GetMethod("Object_Undo", BindingFlags.Instance | BindingFlags.NonPublic);
                    shape.Attributes.Pivot = new PointF(pivot.X + 37.25f, pivot.Y - 16.5f);
                    shape.Attributes.ExpireLayout(); shape.Attributes.PerformLayout();
                    string after = Program.Fingerprint(shape.Shape);
                    Program.Check(before != after, "pivot did not move shape");
                    Program.Check(Math.Abs(shape.Shape.GetPoints()[0].X - shape.Attributes.Pivot.X) < 1, "unexpected translation");
                    for (int i = 0; i < 20; i++)
                    {
                        swap.Invoke(action, new object[] { null, shape });
                        Program.Check(Program.Fingerprint(shape.Shape) == before && shape.Attributes.Pivot == pivot, "pivot undo drifted");
                        var restored = shape.Shape is FrameShape f ? new[] { f.TopLeft, f.TopRight, f.BottomRight, f.BottomLeft } : ((CurveShape)shape.Shape).Points.ToArray();
                        Program.Check(points.SequenceEqual(restored), "double-precision geometry did not restore exactly");
                        swap.Invoke(action, new object[] { null, shape });
                        Program.Check(Program.Fingerprint(shape.Shape) == after, "pivot redo drifted");
                    }
            }
        });

        Program.Test("native layer pick rules, zoom tolerance, stroke bounds and render channels", () =>
        {
            var shape = Native(); var attributes = Attr(shape);
            using (var bitmap = Dpi96(new Bitmap(300, 300)))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                foreach (float zoom in new[] { 1f, .25f })
                foreach (bool onTop in new[] { false, true })
                {
                    shape.OnTop = onTop;
                    foreach (var channel in new[] { GH_CanvasChannel.Groups, GH_CanvasChannel.Wires, GH_CanvasChannel.Objects, GH_CanvasChannel.Overlay })
                    {
                        graphics.Clear(Color.White);
                        attributes.Draw(graphics, channel, zoom);
                        Program.Check((bitmap.GetPixel(100, 100).ToArgb() != Color.White.ToArgb()) ==
                            (onTop && channel == GH_CanvasChannel.Overlay), "wrong native render channel");
                    }
                    graphics.Clear(Color.White);
                    NativeAnnotationPainter.Draw(new[] { shape }, graphics, zoom);
                    Program.Check((bitmap.GetPixel(100,100).ToArgb()!=Color.White.ToArgb()) == !onTop, "before-wires pass painted wrong layer");
                    Program.Check(attributes.IsPickRegion(new PointF(100, 100)) == onTop && attributes.IsMenuRegion(new PointF(100, 100)) == onTop, "interior layer picking failed");
                    Program.Check(attributes.IsPickRegion(new PointF(100, 20)) && attributes.IsMenuRegion(new PointF(100, 20)), "outline not picked");
                    Program.Check(attributes.IsPickRegion(new PointF(100, 20 - 6 - 3 / zoom)), "screen tolerance not scaled");
                    Program.Check(!attributes.IsPickRegion(new PointF(100, 20 - 6 - 5 / zoom)), "screen tolerance too large");
                    Program.Check(attributes.IsPickRegion(new RectangleF(80, 80, 30, 30), GH_PickBox.Crossing) == onTop, "backdrop stole crossing interior");
                    Program.Check(attributes.IsPickRegion(new RectangleF(0, 0, 250, 250), GH_PickBox.Window), "window did not include shape");
                    Program.Check(Math.Abs(attributes.Bounds.Top - 14) < .001 && Math.Abs(attributes.Bounds.Right - 226) < .001, "stroke missing from bounds");
                }
                shape.OnTop = false; shape.Attributes.Selected = true; graphics.Clear(Color.White);
                attributes.Draw(graphics, GH_CanvasChannel.Overlay, 1, true);
                Program.Check(Enumerable.Range(12,16).Any(x => Enumerable.Range(12,16).Any(y => bitmap.GetPixel(x,y).ToArgb() != Color.White.ToArgb())), "selection handles missing");
                graphics.Clear(Color.White);
                attributes.Draw(graphics, GH_CanvasChannel.Overlay, 1, false);
                Program.Check(bitmap.GetPixel(16,16).ToArgb()==Color.White.ToArgb(), "disabled gate painted edit handle");
            }
        });

        Program.Test("text picks anywhere inside its box on both layers", () =>
        {
            foreach (bool onTop in new[] { false, true })
            {
                var text = Native(new TextShape { Text = "A longer label\nsecond line", Anchor = new Point3d(100, 100, 0) });
                text.OnTop = onTop; var attributes = Attr(text); attributes.PerformLayout();
                var box = text.Shape.LayoutBounds;
                var centre = new PointF(box.Left + box.Width / 2, box.Top + box.Height / 2);
                Program.Check(box.Width > 20 && box.Height > 20, "text box too small to test its interior");
                Program.Check(attributes.IsPickRegion(centre) && attributes.IsMenuRegion(centre), "text interior not pickable");
                Program.Check(!attributes.IsPickRegion(new PointF(box.Right + 20, centre.Y)), "text picked outside its box");
                Program.Check(attributes.IsPickRegion(new RectangleF(centre.X - 2, centre.Y - 2, 4, 4), GH_PickBox.Crossing), "crossing inside text missed it");
            }
        });

        Program.Test("before-wires painter respects projected zoom, tile clip and stable annotation order", () =>
        {
            var lower = Native(); var upper = Native(); upper.Shape.FillColor = Color.Red; upper.Shape.FillOpacity = 1;
            foreach (float zoom in new[] { .25f, 1f, 2f })
            using (var bitmap = new Bitmap(500,500))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White); graphics.ScaleTransform(zoom,zoom);
                graphics.SetClip(new RectangleF(50,50,100,100));
                NativeAnnotationPainter.Draw(new[] { lower,upper },graphics,zoom);
                Program.Check(bitmap.GetPixel((int)(100*zoom),(int)(100*zoom)).ToArgb()==Color.Red.ToArgb(), "projection or paint order changed");
                Program.Check(bitmap.GetPixel((int)(30*zoom),(int)(30*zoom)).ToArgb()==Color.White.ToArgb(), "export clip ignored");
            }
        });

        DocumentTest(documentAvailable, "GH reverse-order picking yields to component bodies, floating/child parameters and grips even after paste order", () =>
        {
            foreach (bool shapeFirst in new[] { false, true })
            using (var document = new GH_Document { Enabled = false })
            {
                var shape = Native(new FrameShape(new Point3d(-500, -500, 0), new Point3d(500, -500, 0),
                    new Point3d(500, 500, 0), new Point3d(-500, 500, 0)) { FillColor = Color.LightBlue });
                var component = new TestComponent();
                var parameter = new Param_Number(); parameter.CreateAttributes();
                component.Attributes.Pivot = new PointF(0, 0); parameter.Attributes.Pivot = new PointF(250, 0);
                if (shapeFirst) document.AddObject(shape, false);
                document.AddObject(component, false); document.AddObject(parameter, false);
                if (!shapeFirst) document.AddObject(shape, false);
                foreach (var a in document.Attributes) a.PerformLayout();
                var targets = new[] { component.Attributes, parameter.Attributes, component.Params.Input[0].Attributes };
                foreach (var target in targets)
                {
                    var b = target.Bounds; var point = new PointF(b.Left + b.Width / 2, b.Top + b.Height / 2);
                    Program.Check(!shape.Attributes.IsPickRegion(point) && !shape.Attributes.IsMenuRegion(point), "native stole object click/menu");
                    Program.Check(document.FindAttribute(point, false)?.DocObject != shape, "FindAttribute chose native");
                    Program.Check(document.RelevantObjectAtPoint(point, GH_RelevantObjectFilter.Attributes)?.Object != shape, "RelevantObjectAtPoint chose native");
                    if (target.HasInputGrip) Program.Check(!shape.Attributes.IsPickRegion(target.InputGrip), "native stole input grip");
                }
                Program.Check(document.FindAttribute(new PointF(400, 400), true)?.DocObject == shape, "native not pickable away from components");
            }
        });

        Program.Test("headless pick precedence checks real component/parameter attribute regions in either order", () =>
        {
            var component = new TestComponent(); var parameter = new Param_Number(); parameter.CreateAttributes();
            component.Attributes.Pivot = new PointF(0, 0); parameter.Attributes.Pivot = new PointF(250, 0);
            component.Attributes.ExpireLayout(); component.Attributes.PerformLayout();
            parameter.Attributes.ExpireLayout(); parameter.Attributes.PerformLayout();
            var targets = new[] { component.Attributes, parameter.Attributes, component.Params.Input[0].Attributes };
            foreach (bool reverse in new[] { false, true })
            {
                var all = reverse ? targets.Reverse().ToArray() : targets;
                foreach (var target in targets)
                {
                    var b = target.Bounds; var p = new PointF(b.Left + b.Width / 2, b.Top + b.Height / 2);
                    Program.Check(NativeShapeAttributes.ComponentWins(all, p), "component or parameter did not win body");
                    if (target.HasInputGrip) Program.Check(NativeShapeAttributes.ComponentWins(all, target.InputGrip), "input grip did not win");
                }
                Program.Check(!NativeShapeAttributes.ComponentWins(all, new PointF(400, 400)), "component blocked empty canvas");
            }
        });

        DocumentTest(documentAvailable, "drawing every tool appends selected native objects with one add undo", () =>
        {
            RegisterTypes();
            using(var document=new GH_Document { Enabled=false })
            {
                using(var canvas=new GH_Canvas())
                {
                document.AddObject(new HopperDrawComponent(), false);
                canvas.Document=document;
                var owner=CanvasAnnotationController.Attach(canvas).Session;
                foreach(var model in new DrawShape[] { Frame(), new EllipseShape(new Point3d(20,20,0),new Point3d(220,120,0)), new LineShape(new Point3d(0,0,0),new Point3d(100,0,0)),
                    new PolylineShape(new[] { new Point3d(0,0,0),new Point3d(100,50,0) }.ToList()),
                    new CurveShape(new[] { new Point3d(0,0,0),new Point3d(100,0,0) }.ToList()),
                    new TextShape { Text="Native" }, FreehandStroke.Process(Enumerable.Range(0,60).Select(i=>new Point3d(i*3,100+10*Math.Sin(i*.15),0)).ToList(),1,SmoothingLevel.Medium,1) })
                {
                    int undoCount = document.UndoServer.UndoCount;
                    owner.CompleteDraft(model);
                    Program.Check(document.UndoServer.UndoCount == undoCount + 1, "creation must record exactly one undo");
                    var native=document.Objects.OfType<NativeShapeObject>().Last();
                    Program.Check(native.Attributes.Selected && !native.OnTop,"creation routing/selection/layer failed");
                    document.UndoServer.PerformUndo(); Program.Check(!document.Objects.Contains(native),"add undo failed");
                    document.UndoServer.PerformRedo();
                }
                owner.SetTool(0);
                int count=document.Objects.Count;
                void Click(int x,int y,int clicks=1)
                {
                    var mouse=new GH_CanvasMouseEvent(canvas.Viewport,new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left,clicks,x,y,0));
                    var interaction=new AnnotationInteraction(owner.Controller,canvas,mouse);
                    canvas.ActiveInteraction=interaction; interaction.RespondToMouseDown(canvas,mouse);
                    if(clicks>1) interaction.RespondToMouseDoubleClick(canvas,mouse);
                    Program.Check(document.Objects.Count==count && owner.DrawMode==0,"creation/Select happened before mouse-up");
                    interaction.RespondToMouseUp(canvas,mouse); canvas.ActiveInteraction=null;
                }
                Click(10,10); Click(110,10); Click(110,110); Click(110,110,2);
                Program.Check(document.Objects.Count==count+1 && owner.DrawMode==-1,"finishing up did not add/select once");
                var finished=document.Objects.OfType<NativeShapeObject>().Last();
                Program.Check(finished.Attributes.Selected && finished.Shape is PolylineShape poly && poly.Points.Count==3,"double-click selection or vertex count failed");
                }
            }
        });
        Program.Test("all shape kinds use native archives; replace rebases edits and undo", () =>
        {
            foreach (DrawShape model in new DrawShape[] { Frame(), new EllipseShape(new Point3d(20,20,0),new Point3d(220,120,0)), new LineShape(new Point3d(0,0,0), new Point3d(100,0,0)),
                new PolylineShape(new[] { new Point3d(0,0,0), new Point3d(100,50,0) }.ToList()),
                new CurveShape(new[] { new Point3d(0,0,0), new Point3d(100,0,0) }.ToList()), new TextShape { Text="Native" } })
            {
                var obj = Native(model);
                obj.Attributes.Pivot = new PointF(70, 90); obj.Attributes.ExpireLayout(); obj.Attributes.PerformLayout();
                var undo = new NativeShapeUndoAction(obj); string before = Program.Fingerprint(obj.Shape);
                var edit = ShapeSnapshot.Clone(obj.Shape); edit.OverrideColor = Color.Red; obj.ReplaceShape(edit);
                string after = Program.Fingerprint(obj.Shape);
                var editedPoint = obj.Shape.GetPoints()[0]; var pivot = obj.Attributes.Pivot;
                obj.Attributes.Pivot = new PointF(pivot.X + 25, pivot.Y + 10); obj.Attributes.ExpireLayout(); obj.Attributes.PerformLayout();
                Program.Check(Math.Abs(obj.Shape.GetPoints()[0].X - editedPoint.X - 25) < .001, "edit restored stale geometry after movement");
                obj.Attributes.Pivot = pivot; obj.Attributes.ExpireLayout(); obj.Attributes.PerformLayout();
                undo.Swap(obj); Program.Check(Program.Fingerprint(obj.Shape)==before,"edit undo failed");
                undo.Swap(obj); Program.Check(Program.Fingerprint(obj.Shape)==after,"edit redo failed");
                Program.Check(!undo.ExpiresSolution && !obj.OnTop,"undo/default layer");
            }
        });
        Program.Test("readable native payload retains additive envelope and list fields and clears old diagnostics", () =>
        {
            var raw = new GH_LooseChunk("Root"); Native().Write(raw);
            var payload = (GH_IWriter)raw.FindChunk("Annotation");
            payload.SetString("FutureItem", "envelope"); payload.CreateChunk("FutureChunk").SetInt32("Value", 12);
            ((GH_IWriter)raw.FindChunk("Annotation").FindChunk("Shape")).SetString("FutureList", "list");
            var loaded = new NativeShapeObject(); loaded.Description = "Old read error";
            Program.Check(loaded.Read(raw) && !loaded.IsOpaque && loaded.Diagnostic == null && loaded.Description == "Canvas annotation", "read diagnostics stale");
            var saved = new GH_LooseChunk("Saved"); loaded.Write(saved);
            var result = saved.FindChunk("Annotation");
            Program.Check(result.GetString("FutureItem") == "envelope" && result.FindChunk("FutureChunk").GetInt32("Value") == 12 &&
                result.FindChunk("Shape").GetString("FutureList") == "list", "additive fields lost");
        });
        Program.Test("opaque native payload retains unknown envelope and blocks movement", () =>
        {
            var obj=Native(); var raw=new GH_LooseChunk("Root"); obj.Write(raw);
            var payload=(GH_IWriter)raw.FindChunk("Annotation"); payload.RemoveItem("FormatVersion"); payload.SetInt32("FormatVersion",99);
            payload.CreateChunk("Future").SetString("Value","preserve");
            var loaded=new NativeShapeObject(); Program.Check(loaded.Read(raw) && loaded.IsOpaque,"opaque read rejected");
            var pivot=loaded.Attributes.Pivot; loaded.Attributes.Pivot=new PointF(600,600);
            Program.Check(loaded.Attributes.Pivot==pivot,"opaque moved");
            var saved=new GH_LooseChunk("Saved"); loaded.Write(saved);
            Program.Check(ShapeSerializer.Capture(saved.FindChunk("Annotation")).Serialize_Xml()==ShapeSerializer.Capture(raw.FindChunk("Annotation")).Serialize_Xml(),"opaque subtree changed");
        });
        Program.Test("horizontal and smoothed freehand point/window/crossing pick regions", () =>
        {
            foreach(var model in new[] { new CurveShape(new[] { new Point3d(20,100,0),new Point3d(220,100,0) }.ToList()),
                FreehandStroke.Process(Enumerable.Range(0,60).Select(i=>new Point3d(20+i*3,100+10*Math.Sin(i*.15),0)).ToList(),1,SmoothingLevel.Medium,1) })
            {
                var obj=Native(model); var attr=Attr(obj); var bounds=attr.Bounds;
                Console.WriteLine("TRACE native type="+obj.GetType().Name+" typeGuid="+obj.ComponentGuid+" instance="+obj.InstanceGuid);
                var box=RectangleF.Inflate(bounds,20,20);
                Program.Check(!attr.IsPickRegion(model.LayoutBounds,GH_PickBox.Window),"window ignored the expanded stroke width");
                foreach(bool selected in new[] { attr.IsPickRegion(model.GetPoints()[0]),attr.IsPickRegion(box,GH_PickBox.Window),
                    attr.IsPickRegion(new RectangleF(80,70,30,60),GH_PickBox.Crossing) })
                {
                    Program.Check(selected, "freehand pick region missed");
                }
            }
        });
    }

    private static void DocumentTest(bool available, string name, Action test)
    {
        if (available) Program.Test(name, test);
        else Console.WriteLine("SKIP (requires Rhino runtime): " + name);
    }

    internal static bool DocumentAvailable()
    {
        try
        {
            // Probe the static initializer without allocating a partially constructed GH_Document:
            // its finalizer also calls Rhino, and would terminate a headless process on failure.
            RuntimeHelpers.RunClassConstructor(typeof(GH_Document).TypeHandle);
            return true;
        }
        catch (TypeInitializationException ex) when (ex.InnerException is DllNotFoundException || ex.InnerException is BadImageFormatException)
        {
            Console.WriteLine("GH_Document unavailable headless: " + ex.InnerException.GetType().Name + " in MeshingParameters.FastRenderMesh/rhcommon_c. Testing archive/group remap and pivot action primitives instead.");
            return false;
        }
    }

    private sealed class TestComponent : GH_Component
    {
        internal TestComponent() : base("Test","Test","Test","Test","Test") { CreateAttributes(); }
        public override Guid ComponentGuid => new Guid("792b175d-4a04-4014-818b-b1fd9a25dd45");
        protected override void RegisterInputParams(GH_InputParamManager p) { p.AddNumberParameter("Number","N","N",GH_ParamAccess.item); }
        protected override void RegisterOutputParams(GH_OutputParamManager p) { }
        protected override void SolveInstance(IGH_DataAccess d) { }
    }
    private sealed class TestAssemblyInfo : GH_AssemblyInfo
    {
        public override string Name => "NativeShape headless guardrails";
        public override string AssemblyVersion => "1.0.0";
    }

    internal static void RegisterTypes(bool includeLegacy = false)
    {
        // Headless processes don't run Rhino's GHA scan. Exercise its actual registration method
        // instead of replacing EmitObject or mocking document serialization. Production needs none of this.
        // Prevent Instances.ComponentServer from scanning installed user plugins or launching
        // Rhino-dependent loading dialogs in this standalone process.
        if (!Instances.IsComponentServer)
            typeof(Instances).GetField("m_comServer", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new GH_ComponentServer());
        var server = Instances.ComponentServer;
        var info = new TestAssemblyInfo();
        typeof(GH_AssemblyInfo).GetField("m_assembly", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(info, typeof(NativeShapeTests).Assembly);
        typeof(GH_AssemblyInfo).GetField("m_location", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(info, typeof(NativeShapeTests).Assembly.Location);
        if (server.FindAssembly(info.Id) == null) server.AddProxyLibraryInfo(info);
        var loader = typeof(GH_ComponentServer).GetMethod("LoadDocObject", BindingFlags.Instance | BindingFlags.NonPublic);
        // GH's compiled component proxy asks Rhino for its version; non-component native
        // objects/groups can register headless, but the shim's registration needs Rhino.
        foreach (var type in new[] { typeof(NativeShapeObject), typeof(LegacyHopperDrawComponent), typeof(HopperDrawComponent), typeof(GH_Group) }
            .Where(t => includeLegacy || t != typeof(LegacyHopperDrawComponent) && t != typeof(HopperDrawComponent)))
        {
            var instance = (IGH_DocumentObject)Activator.CreateInstance(type);
            if (server.EmitObject(instance.ComponentGuid) == null) loader.Invoke(server, new object[] { type, info, default(GH_GuidConflictSolution) });
            Program.Check(server.EmitObject(instance.ComponentGuid)?.GetType() == type, "SDK loader did not register " + type.Name);
        }
    }
}


