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
            // A large cloud keeps most of its box, and edited text previews (a polygon) match the committed text's cloud.
            var wide=Box(0,0,1500,900,48); wide.FillColor=Color.Red;
            Program.Check(AnnotationGeometry.Interior(wide,new PointF(60,60)),"large cloud lost its corners");
            var label=new TextShape{Text="Edge to edge",CloudSize=48}; var edge=AnnotationGeometry.BoundaryPoints(label);
            var preview=new PolylineShape(edge.Select(p=>P(p.X,p.Y)).ToList(),true){CloudSize=48};
            Program.Check(Path(preview).SequenceEqual(Path(label)),"text editor preview differs from its text");
            // Thin clouds reach both ends of their box at every length, lying or standing.
            foreach(double size in new[]{24d,48d,96d}) foreach(bool tall in new[]{false,true})
                for(double length=100;length<=1500;length+=7)
                {
                    var b=AnnotationGeometry.BoundaryBounds(tall ? Box(0,0,40,length,size) : Box(0,0,length,40,size));
                    float start=tall ? b.Top : b.Left, end=tall ? b.Bottom : b.Right;
                    Program.Check(start<8 && end>length-8,$"thin cloud {length} (size {size}, tall {tall}) spans {start}..{end}");
                }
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
        Program.Test("Arrow: A draws lines, elbows and curves with an end head, stays open, and leaves Line plain",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=controller.Session; ToolShortcut.Route(Keys.A,session.ToolKey); var pen=new PenTarget(session);
                    DrawShape Clicks(params Point3d[] points)
                    {
                        foreach(var point in points) Program.Check(session.Draft.Down(session.GeometryMode,point,Point.Empty,1,false,1)==null,"a click ended the arrow");
                        var shape=controller.TakeDraft(); session.ApplyPen(shape); return shape;
                    }
                    Program.Check(session.DrawMode==8 && StyleBarState.CaptionFor(pen,8)=="Next arrow","A did not arm the arrow");
                    Program.Check(pen.LineEdges && pen.FillShapes.Length==0 && pen.CloudShapes.Length==0,"arrow offers fill or cloud");
                    Program.Check(Drag(session) is LineShape line && line.EndHead && !line.StartHead,"arrow drag");
                    Program.Check(Clicks(P(0,0),P(100,0),P(100,80)) is PolylineShape elbow && !elbow.Closed && elbow.EndHead,"arrow elbow");
                    Program.Check(Clicks(P(0,0),P(100,0),P(100,80),P(0,0)) is PolylineShape loop && !loop.Closed && loop.Points.Count==4,"arrow closed on its start");
                    pen.SetRound(true); Program.Check(Clicks(P(0,0),P(100,20),P(200,0)) is CurveShape curve && curve.EndHead,"round arrow"); pen.SetRound(false);
                    pen.SetHeads(true,true); if(!session.Locked) session.ToggleLock(); session.Finished();
                    Program.Check(Drag(session).StartHead && pen.Heads==(true,true),"locked arrow forgot its heads"); session.ToggleLock();
                    session.SetTool(0); Program.Check(!Drag(session).HasHeads,"Line inherited heads");
                    foreach(var point in new[]{P(0,0),P(100,0),P(100,80)}) session.Draft.Down(0,point,Point.Empty,1,false,1);
                    Program.Check(session.Draft.Down(0,P(0,0),Point.Empty,1,false,1) is PolylineShape closed && closed.Closed,"Line no longer closes");
                    session.SetTool(8); Program.Check(Drag(session).EndHead && !Drag(session).StartHead,"arrow did not start with an end head");
                    Program.Check(!session.CurrentStyle.GeometrySample().EndHead,"heads leaked into the current style");
                }
                finally {controller.Dispose();}
            }
        });
        Program.Test("Arrowheads: saved only when on, part of picking, windows, bounds and paint, solid on dashes, limited when short",()=>
        {
            var plain=new LineShape(P(0,100),P(200,100)) {ThicknessMultiplier=.5f};
            Program.Check(!Program.Fingerprint(plain).Contains("Head"),"plain line saves heads");
            foreach(var shape in new DrawShape[]{plain,new PolylineShape(new List<Point3d>{P(0,0),P(0,100),P(200,100)}),new CurveShape(new List<Point3d>{P(0,40),P(100,80),P(200,100)})})
            foreach(bool start in new[]{false,true})
            {
                var arrow=ShapeSnapshot.Clone(shape); arrow.StartHead=start; arrow.EndHead=true;
                var chunk=new GH_LooseChunk("Object"); new NativeShapeObject(arrow,Color.Black,8).Write(chunk);
                var loaded=new NativeShapeObject(); Program.Check(loaded.Read(chunk) && !loaded.IsOpaque && loaded.Shape.StartHead==start && loaded.Shape.EndHead && loaded.Shape.SameStyle(arrow),"heads not saved");
                Program.Check(StyleTarget.WithRound(arrow,true).EndHead && StyleTarget.WithRound(arrow,false).EndHead,"edges dropped heads");
                var heads=AnnotationGeometry.Heads(arrow).ToArray();
                Program.Check(heads.Length==(start?2:1) && heads.Last()[1]==new PointF(200,100),"tip is not on the endpoint");
            }
            plain.EndHead=true; var head=AnnotationGeometry.Heads(plain).Single(); var wing=head[0];
            Program.Check(Math.Abs(wing.Y-head[2].Y)>15 && Math.Abs(wing.X-head[2].X)<.01 && wing.X<200,"head is not symmetric about the line");
            Program.Check(AnnotationGeometry.Hit(plain,wing,1,8) && AnnotationGeometry.BoundaryBounds(plain).Contains(wing.X+.1f,wing.Y+(wing.Y<100?.1f:-.1f)),"head cannot be picked or is outside bounds");
            Program.Check(!AnnotationGeometry.InRectangle(plain,new RectangleF(-5,95,210,10),false,8) && AnnotationGeometry.InRectangle(plain,new RectangleF(wing.X-2,wing.Y-2,4,4),true,8),"window ignores the head");
            var attributes=(NativeShapeAttributes)new NativeShapeObject(plain,Color.Black,8).Attributes; attributes.PerformLayout();
            Program.Check(attributes.PaintBounds(1).Contains(RectangleF.FromLTRB(wing.X-2,Math.Min(wing.Y,head[2].Y)-2,202,Math.Max(wing.Y,head[2].Y)+2)),"tiles would cut the head");
            plain.LineType=System.Drawing.Drawing2D.DashStyle.Dot;
            using(var bitmap=new Bitmap(220,200)) using(var g=Graphics.FromImage(bitmap))
            {
                ShapeRenderer.Render(g,plain,Color.Black,8);
                for(int i=0;i<=20;i++) Program.Check(bitmap.GetPixel((int)Math.Round(wing.X+(200-wing.X)*i/20),(int)Math.Round(wing.Y+(100-wing.Y)*i/20)).A>0,"head is dashed");
            }
            plain.StrokeVisible=false; Program.Check(!AnnotationGeometry.Heads(plain).Any(),"hidden stroke has a head");
            var tiny=new LineShape(P(0,0),P(10,0)) {EndHead=true,ThicknessMultiplier=2}; Program.Check(AnnotationGeometry.Heads(tiny).Single()[0].X>=5,"short arrow has an oversized head");
            var dot=new LineShape(P(5,5),P(5,5)) {EndHead=true}; Program.Check(!AnnotationGeometry.Heads(dot).Any(),"zero-length arrow");
            var ring=new PolylineShape(new List<Point3d>{P(0,0),P(50,0),P(50,50)},true) {EndHead=true}; Program.Check(!AnnotationGeometry.Heads(ring).Any(),"closed shape has a head");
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
                        Program.Check(bar.Flyout.Cells.Count(c=>c.Click!=null)==6,"Line edges lost Sharp/Round or arrowheads");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Text=="Round"));Program.Check(obj.Shape is CurveShape,"Round action failed");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Tip=="Arrowheads at both ends"));Program.Check(obj.Shape is CurveShape && obj.Shape.StartHead && obj.Shape.EndHead && StyleBarState.CaptionFor(target,-1)=="Arrow","arrowhead action failed");
                        bar.Choose(bar.Flyout.Cells.Single(c=>c.Text=="Sharp"));Program.Check(obj.Shape is LineShape && obj.Shape.StartHead && obj.Shape.EndHead,"Sharp dropped the arrowheads");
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
        Program.Test("tools: exact V R O C A L P T key map supports DD and single-letter selection",()=>
        {
            var keys=new[]{Keys.V,Keys.R,Keys.O,Keys.C,Keys.A,Keys.L,Keys.P,Keys.T};var modes=new[]{-1,2,6,7,8,0,4,5};
            Program.Check(DrawingTool.All.Select(t=>t.Key).SequenceEqual(new[]{'R','O','C','A','L','P','T'}) && !DrawingTool.Valid(3),"old Curve tool remains");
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
