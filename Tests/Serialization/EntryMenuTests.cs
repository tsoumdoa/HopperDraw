using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using hopperdraw;

internal static class EntryMenuTests
{
    internal static void Run()
    {
        Program.Test("selection menus contain only direct actions with unique mnemonics", () =>
        {
            using (var canvas = new GH_Canvas())
            {
                var controller = CanvasAnnotationController.Attach(canvas, () => false);
                try
                {
                    var frame = new NativeShapeObject(new FrameShape(), Color.Black, 8);
                    var text = new NativeShapeObject(new TextShape { Text = "Edit me" }, Color.Black, 8);
                    var otherText = new NativeShapeObject(new TextShape { Text = "Second" }, Color.Black, 8);
                    var hatched = new NativeShapeObject(new FrameShape { FillColor = Color.Black, Hatch = HatchPattern.Diagonal }, Color.Black, 8);
                    foreach (var selection in new[] { new[] { frame }, new[] { text }, new[] { frame, text }, new[] { text, otherText }, new[] { hatched } })
                    using (var menu = new ContextMenuStrip())
                    {
                        string before = Program.Fingerprint(text.Shape);
                        AnnotationMenuBuilder.Selection(menu.Items, selection, controller.Session);
                        var items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                        var expected = new[] { "Behind wires", "On top", "Reset style" };
                        if (selection.Length == 1 && selection[0] == text) expected = new[] { "Edit text…" }.Concat(expected).ToArray();
                        // Hatch scale/background have no dock control, so a hatched selection keeps them here.
                        if (selection[0] == hatched) expected = new[] { "Behind wires", "On top", "Hatch scale", "Hatch background", "Reset style" };
                        Program.Check(items.Select(i => i.Name).SequenceEqual(expected), "selection menu actions/order");
                        Program.Check(items.All(i => !i.HasDropDownItems || i.Name.StartsWith("Hatch ")), "nested style menu remains");
                        var keys = items.Select(i => AnnotationMenuKeys.Mnemonic(i.Text)).ToArray();
                        Program.Check(keys.All(k => k != '\0') && keys.Distinct().Count() == keys.Length, "missing/duplicate mnemonic");
                        Program.Check(Program.Fingerprint(text.Shape) == before, "opening menu changed text");
                    }
                }
                finally { controller.Dispose(); }
            }
        });
        Program.Test("component context menu exposes drawing entry and respects disabled/detached gate", () =>
        {
            foreach (bool locked in new[] { false, true })
            using (var menu = new ContextMenuStrip())
            {
                var component = new HopperDrawComponent { Locked = locked };
                typeof(HopperDrawComponent).GetMethod("AppendAdditionalComponentMenuItems", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(component, new object[] { menu });
                var item = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Name == "Open drawing tools (D D)");
                Program.Check(item.Text == "Open drawing tools (D D)" && !item.Enabled, "entry label or detached gate");
                Program.Check(!component.OpenDrawingTools(null), "entry opened without a canvas/document");
            }
        });
        Program.Test("only a fresh first placement is eligible; reads, re-adds and pending callback invalidation suppress entry", () =>
        {
            var fresh = new ComponentPlacement();
            Program.Check(fresh.TakeFresh(), "fresh placement suppressed");
            int version = fresh.Version;
            Program.Check(!fresh.TakeFresh() && fresh.Version != version, "re-add opened or kept queued placement");
            var restored = new ComponentPlacement(); restored.Invalidate();
            Program.Check(!restored.TakeFresh(), "restored placement opened tools");
        });
        Program.Test("component archive reads and importer suppression invalidate automatic entry", () =>
        {
            ComponentPlacement Placement(HopperDrawComponent component) => (ComponentPlacement)typeof(HopperDrawComponent)
                .GetField("_placement", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(component);
            foreach (bool binary in new[] { false, true })
            {
                var source = new HopperDrawComponent(); source.CreateAttributes();
                var archive = new GH_Archive(); Program.Check(archive.AppendObject(source, "Component"), "write");
                var read = new GH_Archive();
                Program.Check(binary ? read.Deserialize_Binary(archive.Serialize_Binary()) : read.Deserialize_Xml(archive.Serialize_Xml()), "parse");
                var restored = new HopperDrawComponent(); restored.CreateAttributes();
                Program.Check(read.ExtractObject(restored, "Component") && !Placement(restored).TakeFresh(), "archive restore opens tools");
            }
            var imported = new HopperDrawComponent(); imported.SuppressAutomaticEntry();
            Program.Check(!Placement(imported).TakeFresh(), "imported enabler opens tools");
        });
        Program.Test("explicit entry shares DD's remembered tool and never toggles lock", () =>
        {
            var activation = new DrawingActivation(); int calls = 0, tool = -1;
            void Change(int value) { calls++; tool = value; }
            Program.Check(!activation.Activate(false, Change) && !activation.Open && calls == 0, "closed gate opened tools");
            Program.Check(activation.Activate(true, Change) && activation.Open && tool == 2, "default entry");
            activation.Remember(6); activation.Close();
            activation.Activate(true, Change); activation.Activate(true, Change);
            Program.Check(tool == 6 && calls == 3, "repeated entry failed to resume tool");
            activation.Close(); activation.Route(Keys.D, true, 1, 500, Change); activation.Activate(true, Change);
            activation.Close(); activation.Route(Keys.D, true, 2, 500, Change);
            Program.Check(!activation.Open, "explicit entry retained a partial DD gesture");
            using (var canvas = new GH_Canvas())
            {
                var controller = CanvasAnnotationController.Attach(canvas, () => true);
                try
                {
                    var session = controller.Session;
                    session.SetTool(6); session.ToggleLock(); session.CloseStrip();
                    session.Activation.Activate(session.Eligible, session.SetTool);
                    session.Activation.Activate(session.Eligible, session.SetTool);
                    Program.Check(session.Locked && session.DrawMode == 6, "repeated entry toggled lock or lost remembered tool");
                }
                finally { controller.Dispose(); }
            }
        });
        Program.Test("component left double-click is consumed even when gated; other buttons pass through", () =>
        {
            using (var canvas = new GH_Canvas())
            {
                var component = new HopperDrawComponent(); component.CreateAttributes();
                Program.Check(component.Attributes is HopperDrawComponentAttributes, "default component attributes remain");
                foreach (bool locked in new[] { false, true })
                {
                    component.Locked = locked;
                    var left = new GH_CanvasMouseEvent(Point.Empty, PointF.Empty, MouseButtons.Left, 2, 0);
                    Program.Check(component.Attributes.RespondToMouseDoubleClick(canvas, left) == GH_ObjectResponse.Handled, "GH default double-click escaped");
                    Program.Check(!component.OpenDrawingTools(canvas), "detached component opened tools");
                }
                var right = new GH_CanvasMouseEvent(Point.Empty, PointF.Empty, MouseButtons.Right, 2, 0);
                Program.Check(component.Attributes.RespondToMouseDoubleClick(canvas, right) == GH_ObjectResponse.Ignore, "right double-click claimed");
            }
        });
    }
}
