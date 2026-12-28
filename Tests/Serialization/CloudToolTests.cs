using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GH_IO.Serialization;
using hopperdraw;
using Rhino.Geometry;
using Point = System.Drawing.Point;

internal static class CloudToolTests
{
    private sealed class Settings : CurrentStyleSettings
    {
        internal readonly Dictionary<string,string> Values=new Dictionary<string,string>();
        internal override string Read(string key)=>Values.TryGetValue(key,out string value)?value:null;
        internal override void Write(string key,string value)=>Values[key]=value;
    }
    private static Point3d P(double x,double y)=>new Point3d(x,y,0);
    private static DrawShape Drag(DrawingSession session, bool shift=false)
    {
        session.Draft.Down(session.GeometryMode,P(10,20),new Point(10,20),1,false,1);
        var shape=session.Draft.Up(session.GeometryMode,P(140,80),new Point(140,80),shift,new Size(6,6));
        session.ApplyPen(shape); return shape;
    }
    internal static void Run()
    {
        Program.Test("Cloud: C maps to a separate box tool, remembers arc size and keeps Rectangle straight",()=>
        {
            var settings=new Settings(); var current=new CurrentStyle(settings);
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=new DrawingSession(canvas,controller,current);
                    ToolShortcut.Route(Keys.C,session.ToolKey);
                    Program.Check(session.DrawMode==7 && Drag(session) is FrameShape cloud && cloud.CloudSize==48,"C did not create default M cloud");
                    Program.Check(StyleBarState.CaptionFor(new PenTarget(session),7)=="Next cloud","cloud caption");
                    foreach(double arc in new[]{24d,96d,48d})
                    {
                        new PenTarget(session).Cloud(arc);
                        Program.Check(Drag(session,true) is FrameShape square && square.CloudSize==arc && square.LayoutBounds.Width==square.LayoutBounds.Height,"cloud arc/Shift box failed");
                        session.Finished();session.SetTool(7);
                        Program.Check(Drag(session).CloudSize==arc && new CurrentStyle(settings).LastCloudSize==arc,"arc memory lost");
                        session.SetTool(2); Program.Check(Drag(session).CloudSize==0,"Rectangle inherited cloud");
                        session.SetTool(7);
                    }
                    session.ToggleLock(); session.Finished(); Program.Check(Drag(session).CloudSize==48,"locked cloud lost arc size");
                    Program.Check(current.GeometrySample().CloudSize==0 && current.TextSample().CloudSize==0,"cloud leaked into general style");
                    current.Update(StyleAttribute.StrokeVisible,false,true,false); // stroke-off remembered from a selection edit
                    session.SetTool(7);
                    Program.Check(Drag(session).StrokeVisible && new PenTarget(session).Shapes[0].StrokeVisible,"Cloud tool drew no outline after stroke-off");
                    current.RememberCloud(96); current.Reset();
                    Program.Check(current.LastCloudSize==48,"Reset style kept a non-default cloud arc");
                    session.SetTool(7); new PenTarget(session).Cloud(96); new PenTarget(session).ResetStyle();
                    Program.Check(Drag(session).CloudSize==48,"Reset style kept the pending cloud arc");
                    settings.Values["HopperDraw.CurrentStyle.CloudArc"]="garbage";
                    Program.Check(new CurrentStyle(settings).LastCloudSize==48,"invalid arc setting not defaulted");
                }
                finally {controller.Dispose();}
            }
        });
        Program.Test("Cloud: a clouded rectangle rounds its corners, varies its lobes, and scales and moves without changing",()=>
        {
            FrameShape Box(double x,double y,double w,double h,double size)=>new FrameShape(P(x,y),P(x+w,y),P(x+w,y+h),P(x,y+h)) {CloudSize=size};
            // Each lobe is two cubics from its start: 6 path points, plus the opening one.
            PointF[] Path(DrawShape shape) { using(var path=AnnotationGeometry.Boundary(shape)) return path.PathPoints; }
            int Lobes(DrawShape shape)=>(Path(shape).Length-1)/6;
            foreach(var (w,h) in new[]{(120d,80d),(320d,200d),(1500d,900d),(400d,40d)})
            {
                int small=Lobes(Box(0,0,w,h,24)),medium=Lobes(Box(0,0,w,h,48)),large=Lobes(Box(0,0,w,h,96));
                Program.Check(small>medium && medium>large && large>=6 && small<=80,$"lobe counts {small}/{medium}/{large} at {w}x{h}");
            }
            var cloud=Box(0,0,320,200,48); var points=Path(cloud);
            var chords=Enumerable.Range(0,Lobes(cloud)).Select(i=>GeometryUtilities.Distance(points[6*i],points[6*i+6])).ToArray();
            Program.Check(chords.Max()>1.3*chords.Min() && chords.Max()<2.2*chords.Min(),"lobes are not gently varied");
            var moved=Path(Box(1000,-500,320,200,48)); var twice=Path(Box(0,0,640,400,96));
            Program.Check(moved.Length==points.Length && moved.Zip(points,(a,b)=>Math.Abs(a.X-1000-b.X)+Math.Abs(a.Y+500-b.Y)).Max()<.05,"moving changed the cloud");
            Program.Check(twice.Length==points.Length && twice.Zip(points,(a,b)=>Math.Abs(a.X-2*b.X)+Math.Abs(a.Y-2*b.Y)).Max()<.5,"zooming changed the cloud");
            // The box corner is outside the cloud for paint, picking and fill alike; the box itself keeps its real corners.
            cloud.FillColor=Color.Red;
            Program.Check(!AnnotationGeometry.Interior(cloud,new PointF(1,1)) && AnnotationGeometry.Interior(cloud,new PointF(160,100)) && !AnnotationGeometry.Hit(cloud,new PointF(1,1),4,8),"corner still belongs to the cloud");
            Program.Check(cloud.GetPoints()[0]==PointF.Empty && AnnotationGeometry.InRectangle(cloud,new RectangleF(-1,-1,322,202),false,0,true,false),"box geometry changed");
            // The clip shortcut may skip a stroke only where there is none, also around rounded corners.
            cloud.FillColor=null;
            using(var whole=new Bitmap(320,200)) using(var part=new Bitmap(320,200))
            {
                using(var g=Graphics.FromImage(whole)) ShapeRenderer.Render(g,cloud,Color.Black,8);
                for(int y=0;y<200;y+=20) for(int x=0;x<320;x+=20)
                    using(var g=Graphics.FromImage(part)) { g.SetClip(new Rectangle(x,y,20,20)); ShapeRenderer.Render(g,cloud,Color.Black,8); }
                for(int y=0;y<200;y++) for(int x=0;x<320;x++) Program.Check(whole.GetPixel(x,y).A==part.GetPixel(x,y).A,"clipped cloud lost outline");
            }
            foreach(double size in new[]{24d,96d})
                using(var path=AnnotationGeometry.Boundary(new TextShape{Text="Edge to edge",CloudSize=size}))
                {
                    var box=new TextShape{Text="Edge to edge"}.LayoutBounds; box.Inflate(-1,-1);
                    Program.Check(path.IsVisible(box.Left,box.Top) && path.IsVisible(box.Right,box.Bottom),"text cloud cuts its text");
                }
        });
        Program.Test("Line: Round edges create CurveShape through drag, draft ending and selection conversion",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=controller.Session;session.SetTool(0);
                    var pen=new PenTarget(session);pen.SetRound(true);
                    Program.Check(session.DrawMode==0 && session.GeometryMode==3 && Drag(session) is CurveShape,"Round line drag was not a CurveShape");
                    foreach(var point in new[]{P(0,0),P(100,20),P(200,0)}) session.Draft.Down(session.GeometryMode,point,Point.Empty,1,false,1);
                    Program.Check(controller.TakeDraft() is CurveShape curve && !curve.Closed && curve.Points.Count==3,"Round Esc ending lost curve");
                    session.SetTool(2);session.SetTool(0);Program.Check(session.RoundLine,"Line forgot Round edges");
                    pen.SetRound(false);Program.Check(Drag(session) is LineShape,"Sharp line drag did not return a line");
                    var source=new LineShape(P(1.123456789,2),P(100,120)) {OverrideColor=Color.Magenta,ThicknessMultiplier=2};
                    var obj=new NativeShapeObject(source,Color.Black,8);var id=obj.Shape.PersistentId;
                    var selection=new SelectionTarget(new[]{obj},session.CurrentStyle);
                    selection.SetRound(true);
                    Program.Check(obj.Shape is CurveShape round && round.Points[0]==source.Start && obj.Shape.PersistentId==id && obj.Shape.SameStyle(source),"Round conversion changed coordinates/style/identity");
                    selection.SetRound(false);Program.Check(obj.Shape is LineShape && obj.Shape.PersistentId==id,"Sharp conversion failed");
                }
                finally {controller.Dispose();}
            }
        });
        Program.Test("Edges: geometry, text and line controls expose the appropriate choices",()=>
        {
            using(var host=new Control{Size=new Size(800,700)}) using(var bar=new StyleBar())
            {
                bar.Attach(host);
                foreach(DrawShape shape in new DrawShape[]{new FrameShape(),new TextShape{Text="Box"},new LineShape(P(0,0),P(100,20))})
                {
                    var obj=new NativeShapeObject(shape,Color.Black,8);var target=new SelectionTarget(new[]{obj},new CurrentStyle(null));
                    bar.Source=()=>new StyleBarState{Target=target};bar.Sync();bar.CloseFlyout();
                    bar.Activate(bar.Items.Single(i=>i.Part==StyleBar.Part.Edges));
                    if(shape is LineShape)
                    {
                        Program.Check(bar.Flyout.Cells.Count(c=>c.Click!=null)==2,"Line edges lost Sharp/Round");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Text=="Round"));Program.Check(obj.Shape is CurveShape,"Round action failed");
                    }
                    else
                    {
                        Program.Check(bar.Flyout.Cells.Count(c=>c.Click!=null)==4,"closed edges lost Straight/Cloud S M L");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Cloud: Large"));Program.Check(obj.Shape.CloudSize==96,"Cloud L action failed");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Straight"));Program.Check(obj.Shape.CloudSize==0,"Straight action failed");
                    }
                }
            }
        });
        Program.Test("tools: exact V R O C L P T key map supports DD and single-letter selection",()=>
        {
            var keys=new[]{Keys.V,Keys.R,Keys.O,Keys.C,Keys.L,Keys.P,Keys.T};var modes=new[]{-1,2,6,7,0,4,5};
            Program.Check(DrawingTool.All.Select(t=>t.Key).SequenceEqual(new[]{'R','O','C','L','P','T'}) && !DrawingTool.Valid(3),"old Curve tool remains");
            for(int i=0;i<keys.Length;i++)
            {
                int mode=-2;var state=new DrawingActivation();
                state.Route(Keys.D,true,1,500,m=>mode=m);state.Route(Keys.D,true,2,500,m=>mode=m);
                Program.Check(state.Route(keys[i],true,3,500,m=>mode=m) && mode==modes[i],"DD key map wrong");
                Program.Check(ToolShortcut.Route(keys[i],m=>mode=m) && mode==modes[i],"single key map wrong");
                Program.Check(!ToolShortcut.Route(keys[i]|Keys.Control,m=>mode=m),"modified tool key intercepted");
            }
        });
        Program.Test("Curve compatibility: existing curve payload loads, edits and saves unchanged in format 2",()=>
        {
            var curve=new CurveShape(new List<Point3d>{P(0,0),P(50,40),P(100,0)}) {OverrideColor=Color.Red,CloudSize=0};
            var chunk=new GH_LooseChunk("Object");new NativeShapeObject(curve,Color.Black,8).Write(chunk);
            var loaded=new NativeShapeObject();Program.Check(loaded.Read(chunk) && loaded.Shape is CurveShape && !loaded.IsOpaque,"old curve payload rejected");
            Program.Check(Program.Fingerprint(curve)==Program.Fingerprint(loaded.Shape),"curve format changed");
            var edited=ShapeSnapshot.Clone(loaded.Shape);edited.MovePoint(1,P(60,60));loaded.ReplaceShape(edited);
            Program.Check(((CurveShape)loaded.Shape).Points[1]==P(60,60),"old curve cannot edit");
        });
    }
}
