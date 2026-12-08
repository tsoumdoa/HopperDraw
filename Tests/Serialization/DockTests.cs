using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using hopperdraw;

internal static class DockTests
{
    internal static void Run()
    {
        Program.Test("dock: DPI, narrow canvases and fixed tools row across geometry/text/style-only states", () =>
        {
            foreach (int dpi in new[] {96,144,192,240})
            foreach (int width in new[] {1200,420,240})
            using(var host=new Control { Size=new Size(width,800) })
            using(var bar=new StyleBar())
            {
                typeof(Control).GetField("deviceDpi",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar,dpi);
                var layout=new DockLayout(host.Size,dpi/96f);
                Program.Check(layout.Style.Left>=0 && layout.Style.Right<=width && layout.Tools.Bottom<=800,"dock outside canvas");
                Program.Check(layout.Style.Bottom==layout.Tools.Top && layout.Style.Width==layout.Tools.Width,"rows disconnected");
                Program.Check(layout.Style.Width==Math.Min(width,(int)(388*dpi/96f)),"fixed width lost");
                bar.Attach(host); var handle=bar.Handle;
                typeof(Control).GetField("deviceDpi",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar,dpi);
                foreach (bool tools in new[]{false,true})
                foreach(DrawShape[] shapes in new[]{new DrawShape[]{new FrameShape()},new DrawShape[]{new LineShape()},new DrawShape[]{new TextShape()},new DrawShape[]{new FrameShape(),new TextShape()}})
                {
                    var target=new SelectionTarget(shapes.Select(shape=>new NativeShapeObject(shape,Color.Black,8)),new CurrentStyle(null));
                    bar.Present(new StyleBarState{Target=target,ToolsOpen=tools,Caption=StyleBarState.CaptionFor(target,-1)});
                    Program.Check(bar.Visible && bar.Bounds==new DockLayout(host.Size,bar.S).Style,"style state moved dock: " + dpi + " / " + width + " / " + bar.Bounds + " expected " + layout.Style + " visible " + bar.Visible);
                    Program.Check(bar.Items.All(i=>i.Bounds.Left>=0 && i.Bounds.Right<=bar.Width+.01 && i.Bounds.Bottom<=bar.Height),"clipped control");
                    if(shapes[0] is LineShape) Program.Check(!bar.Items.Single(i=>i.Part==StyleBar.Part.Fill).Enabled,"open shape fill enabled");
                    for(int i=0;i<8;i++) Program.Check(DockLayout.ToolCell(i,8,layout.Tools.Width,dpi/96f).Right<=layout.Tools.Width+.01,"tool clipped");
                }
            }
        });
        Program.Test("dock: mixed selections expose typography and apply it only to text members",()=>
        {
            var line=new NativeShapeObject(new LineShape(),Color.Black,8);
            var text=new NativeShapeObject(new TextShape { Text="Mixed" },Color.Black,8);
            string before=Program.Fingerprint(line.Shape);
            var target=new SelectionTarget(new[]{line,text},new CurrentStyle(null));
            using(var host=new Control{Size=new Size(800,600)}) using(var bar=new StyleBar())
            {
                bar.Attach(host); bar.Source=()=>new StyleBarState{Target=target}; bar.Sync();
                Program.Check(bar.Items.Count(c=>c.Part==StyleBar.Part.Width)==4 && bar.Items.Count(c=>c.Part==StyleBar.Part.Size)==4,"mixed controls missing");
                bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Size && c.Index==2));
                bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Bold));
                bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Italic));
                bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.TextColor));
                Program.Check(bar.Flyout.Cells.Any(c=>c.Click!=null) && bar.Flyout.Cells.All(c=>c.Key==null),"mixed text color unavailable or incorrectly keyed");
                bar.Choose(bar.Flyout.Cells.First(c=>c.Tip==AnnotationPalette.Entries[2].Name));
                var actual=(TextShape)text.Shape;
                Program.Check(TextLayoutService.Em(actual)==48 && actual.Bold && actual.Italic && actual.TextColorOverride==AnnotationPalette.Entries[2].Ink,"mixed typography not applied");
                Program.Check(Program.Fingerprint(line.Shape)==before,"text controls changed geometry");
            }
        });
        Program.Test("dock: text border flyout restores widths, line types and cloud edges",()=>
        {
            var obj=new NativeShapeObject(new TextShape { Text="Border" },Color.Black,8);
            var current=new CurrentStyle(null); var target=new SelectionTarget(new[]{obj},current);
            using(var host=new Control{Size=new Size(800,600)}) using(var bar=new StyleBar())
            {
                bar.Attach(host); bar.Source=()=>new StyleBarState{Target=target}; bar.Sync();
                bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Stroke));
                Program.Check(bar.Flyout.Cells.Count(c=>c.Tip?.StartsWith("Border width:")==true)==4,"border width choices missing");
                bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Border width: 8 units"));
                bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Dash"));
                bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Cloud: Medium"));
                Program.Check(obj.Shape.ThicknessMultiplier==1 && obj.Shape.LineType==System.Drawing.Drawing2D.DashStyle.Dash && obj.Shape.CloudSize==48 && obj.Shape.StrokeVisible,"border controls did not apply");
                Program.Check(current.TextSample().ThicknessMultiplier==1 && current.TextSample().CloudSize==0,"border width not remembered or cloud leaked");
            }
        });
        Program.Test("dock: Select disables pending edges and disabled fill keeps its tooltip",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas{Size=new Size(800,600)})
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=controller.Session;
                    session.Activation.Route(Keys.D,true,1,500,session.ToolKey,session.RestoreTool);
                    session.Activation.Route(Keys.D,true,2,500,session.ToolKey,session.RestoreTool);
                    session.SetTool(-1); controller.SyncBar();
                    var bar=controller.Bar;
                    var edges=bar.Items.Single(c=>c.Part==StyleBar.Part.Edges);
                    Program.Check(!edges.Enabled,"Select offers an edge choice that will be lost");
                    bar.Activate(edges); Program.Check(!bar.FlyoutOpen && session.PendingCloud==0,"disabled edges activated");
                    session.SetTool(0); controller.SyncBar();
                    var fill=bar.Items.Single(c=>c.Part==StyleBar.Part.Fill);
                    var point=Point.Round(new PointF(fill.Bounds.Left+fill.Bounds.Width/2,fill.Bounds.Top+fill.Bounds.Height/2));
                    Program.Check(!fill.Enabled && bar.At(point)==fill && fill.Tip=="Fill applies to closed shapes and text boxes","disabled fill tooltip inaccessible");
                    typeof(StyleBar).GetMethod("OnMouseMove",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,new object[]{new MouseEventArgs(MouseButtons.None,0,point.X,point.Y,0)});
                    Program.Check((string)typeof(StyleSurface).GetField("_tip",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bar)==fill.Tip,"tooltip not presented");
                    bar.Activate(fill); Program.Check(!bar.FlyoutOpen,"disabled fill activated");
                    session.SetTool(5); controller.SyncBar();
                    Program.Check(new PenTarget(session).CloudShapes.Length==1,"text pen cloud unavailable");
                }
                finally {controller.Dispose();}
            }
        });
        Program.Test("dock: fill preview uses eligible shape and long next-tool captions fit",()=>
        {
            var target=new SelectionTarget(new[]{new NativeShapeObject(new LineShape(),Color.Black,8),new NativeShapeObject(new FrameShape{FillColor=Color.Gold},Color.Black,8)},new CurrentStyle(null));
            using(var host=new Control{Size=new Size(800,600)}) using(var bar=new StyleBar())
            {
                bar.Attach(host); bar.Source=()=>new StyleBarState{Target=target,Caption="Next rectangle"}; bar.Sync();
                using(var bitmap=new Bitmap(bar.Width,bar.Height))
                {
                    bar.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bar.Size));
                    var fill=bar.Items.Single(c=>c.Part==StyleBar.Part.Fill);
                    int x=(int)(fill.Bounds.Left+fill.Bounds.Width*11/34), y=bar.Height/2;
                    Program.Check(bitmap.GetPixel(x,y).ToArgb()==Color.Gold.ToArgb(),"fill preview used the open line");
                    float fit=(float)typeof(StyleBar).GetField("_fit",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bar);
                    using(var g=Graphics.FromImage(bitmap)) using(var system=SystemFonts.MessageBoxFont)
                    using(var font=new Font(system.FontFamily,10*bar.S,FontStyle.Regular,GraphicsUnit.Pixel))
                    foreach(string caption in new[]{"Next rectangle","Next freehand"})
                        Program.Check(g.MeasureString(caption,font).Width*fit<=bar.Items.Single(c=>c.Part==StyleBar.Part.Caption).Bounds.Width,"caption truncated: "+caption);
                }
            }
        });
        Program.Test("dock: lock dot follows compressed cell fit at every DPI",()=>
        {
            foreach(float scale in new[]{1,1.5f,2,2.5f}) foreach(int width in new[]{240,420,1200})
            {
                var cell=DockLayout.ToolCell(2,8,Math.Min(width,388*scale),scale);
                var dot=DockLayout.LockDot(cell,scale); float fit=Math.Min(1,cell.Width/(32*scale));
                Program.Check(Math.Abs(dot.Width-4*scale*fit)<.001 && cell.Contains(dot),"dot escaped compressed cell");
                var glyph=new RectangleF(cell.Left+(cell.Width-17*scale*fit)/2-2*scale*fit,cell.Top+(cell.Height-17*scale*fit)/2-2*scale,17*scale*fit,17*scale*fit);
                Program.Check(!glyph.IntersectsWith(dot),"dot overlaps tool glyph");
            }
        });
        Program.Test("dock: queued changes show and hide both rows together",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas{Size=new Size(800,600)})
            {
                var handle=canvas.Handle; var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    Application.DoEvents(); var tools=canvas.Controls.OfType<AnnotationToolStrip>().Single();
                    var session=controller.Session;
                    session.Activation.Route(Keys.D,true,1,500,session.ToolKey,session.RestoreTool);
                    session.Activation.Route(Keys.D,true,2,500,session.ToolKey,session.RestoreTool);
                    controller.FeedbackChanged();
                    Program.Check(!tools.Visible && !controller.Bar.Visible,"tools row appeared before style row");
                    Application.DoEvents();
                    Program.Check(tools.Visible && controller.Bar.Visible && tools.Top==controller.Bar.Bottom,"rows not synchronized on open");
                    session.CloseStrip();
                    Program.Check(tools.Visible && controller.Bar.Visible,"one row disappeared early");
                    Application.DoEvents(); Program.Check(!tools.Visible && !controller.Bar.Visible,"rows not synchronized on close");
                }
                finally {controller.Dispose();}
            }
        });
        if(NativeShapeTests.DocumentAvailable()) SelectionDocumentTests();
        else Console.WriteLine("SKIP (requires Rhino runtime): dock selection preservation, locked next-gesture target, selection signature and text layer commit");
        Program.Test("dock: text chips map preset plus multiplier and preserve formatting",()=>
        {
            var text=new TextShape{Bold=true,Italic=true};
            var obj=new NativeShapeObject(text,Color.Black,8); var current=new CurrentStyle(null);
            var target=new SelectionTarget(new[]{obj},current);
            using(var host=new Control{Size=new Size(800,600)}) using(var bar=new StyleBar())
            {
                bar.Attach(host); bar.Source=()=>new StyleBarState{Target=target}; bar.Sync();
                for(int i=0;i<4;i++)
                {
                    bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Size && c.Index==i));
                    var actual=(TextShape)obj.Shape;
                    Program.Check(TextLayoutService.Em(actual)==StyleTarget.TextSizes[i] && actual.Bold && actual.Italic,"wrong text chip mapping");
                    Program.Check(TextLayoutService.Em(current.TextSample())==StyleTarget.TextSizes[i],"size not remembered");
                    Program.Check(bar.Items.Count(c=>c.Part==StyleBar.Part.Size && bar.Checked(c))==1,"wrong text chip check");
                }
                target.Size(1.25); bar.Sync();
                Program.Check(!bar.Items.Any(c=>c.Part==StyleBar.Part.Size && bar.Checked(c)),"intermediate size checked");
                Program.Check(StyleBarState.CaptionFor(target,-1)=="Text","text caption");
            }
        });
        Program.Test("dock: current style remains shown in Select and captions describe target",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas{Size=new Size(800,600)})
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=controller.Session;
                    session.Activation.Route(Keys.D,true,1,500,session.SetTool);
                    session.Activation.Route(Keys.D,true,2,500,session.SetTool);
                    session.SetTool(-1); controller.SyncBar();
                    Program.Check(controller.Bar.State.Caption=="Next shape" && controller.Bar.Visible,"Select hid current style");
                    session.SetTool(0);controller.SyncBar();Program.Check(controller.Bar.State.Caption=="Next line","line caption");
                    session.SetTool(5);controller.SyncBar();Program.Check(controller.Bar.State.Caption=="Next text","next text caption");
                    var target=new SelectionTarget(new[]{new NativeShapeObject(new FrameShape(),Color.Black,8),new NativeShapeObject(new LineShape(),Color.Black,8)},session.CurrentStyle);
                    Program.Check(StyleBarState.CaptionFor(target,-1)=="2 shapes","mixed caption");
                }
                finally {controller.Dispose();}
            }
        });
    }
    private static void SelectionDocumentTests()
    {
        NativeShapeTests.RegisterTypes();
        Program.Test("dock: D D preserves selected target; next locked gesture and explicit picks clear it",()=>
        {
            using(var document=new Grasshopper.Kernel.GH_Document{Enabled=false})
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas{Size=new Size(800,600)})
            {
                canvas.Document=document; var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var obj=new NativeShapeObject(new FrameShape(),Color.Black,8); document.AddObject(obj,false); obj.Attributes.Selected=true;
                    var session=controller.Session; controller.SyncBar();
                    Program.Check(controller.Bar.Visible && controller.Bar.State.Caption=="Rectangle","style-only selection missing");
                    session.Activation.Route(Keys.D,true,1,500,session.ToolKey,session.RestoreTool);
                    session.Activation.Route(Keys.D,true,2,500,session.ToolKey,session.RestoreTool); controller.SyncBar();
                    Program.Check(obj.Attributes.Selected && controller.Bar.State.Caption=="Rectangle","D D cleared selection");
                    var signature=typeof(CanvasAnnotationController).GetMethod("BarSignature",BindingFlags.Instance|BindingFlags.NonPublic);
                    int before=(int)signature.Invoke(controller,null); obj.Attributes.Selected=false;
                    Program.Check(before!=(int)signature.Invoke(controller,null),"armed tool ignored selection signature");
                    obj.Attributes.Selected=true; session.SetTool(0); Program.Check(!obj.Attributes.Selected,"explicit pick kept selection");
                    session.SetTool(2); session.ToggleLock();
                    session.CompleteDraft(new FrameShape(new Rhino.Geometry.Point3d(10,10,0),new Rhino.Geometry.Point3d(110,10,0),new Rhino.Geometry.Point3d(110,80,0),new Rhino.Geometry.Point3d(10,80,0)));
                    var previous=document.Objects.OfType<NativeShapeObject>().Last();
                    Program.Check(previous.Attributes.Selected && session.Locked && session.DrawMode==2,"locked creation target missing");
                    string original=Program.Fingerprint(previous.Shape); int undo=document.UndoServer.UndoCount;
                    var mouse=new Grasshopper.GUI.GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,30,30,0));
                    var interaction=new AnnotationInteraction(controller,canvas,mouse); canvas.ActiveInteraction=interaction; interaction.RespondToMouseDown(canvas,mouse); controller.SyncBar();
                    Program.Check(controller.Bar.State.Target is PenTarget && controller.Bar.State.Caption=="Next rectangle" && !previous.Attributes.Selected,"new gesture styles old shape");
                    typeof(CanvasAnnotationController).GetMethod("RunStyleKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(controller,new object[]{Keys.D3});
                    Program.Check(Program.Fingerprint(previous.Shape)==original && document.UndoServer.UndoCount==undo,"number key edited previous shape or recorded undo");
                    Program.Check(session.CurrentStyle.GeometrySample().OverrideColor==AnnotationPalette.Entries[2].Ink,"number key did not change pen");
                    interaction.Cancel(); canvas.ActiveInteraction=null;
                }
                finally {controller.Dispose(); CurrentStyle.Shared.Reset();}
            }
        });
        Program.Test("dock: new text commits the session layer",()=>
        {
            foreach(bool onTop in new[]{false,true})
            using(var document=new Grasshopper.Kernel.GH_Document{Enabled=false})
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas())
            {
                canvas.Document=document; var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    controller.Session.OnTop=onTop;
                    var edit=new TextEditSession(controller.Session,document,new TextShape{Text="Layer"},true);
                    Program.Check(edit.Commit(document,true) && document.Objects.OfType<NativeShapeObject>().Single().OnTop==onTop,"text layer ignored");
                }
                finally {controller.Dispose();}
            }
        });
    }
}
