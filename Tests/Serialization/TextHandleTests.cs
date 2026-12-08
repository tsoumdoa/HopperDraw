using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using hopperdraw;
using Rhino.Geometry;

internal static class TextHandleTests
{
    private static TextShape Text(bool wrapped=true) => new TextShape {
        Text="Check the height before baking\nKeep the second paragraph", Anchor=new Point3d(140.123456789,110.234567891,0),
        BoxWidth=wrapped ? (double?)210 : null, SizeMultiplier=1.25, Bold=true };
    private static void Near(double a,double b,string message,double tolerance=.002) => Program.Check(Math.Abs(a-b)<tolerance,message+": "+a+" != "+b);
    private static TextShape Resize(TextShape before,int handle,double ratio)
    {
        var moving=before.EditHandles[handle]; var fixedPoint=before.EditHandles[(handle+2)%4];
        return (TextShape)AnnotationInteraction.Edit(before,handle,new Point3d(fixedPoint.X+(moving.X-fixedPoint.X)*ratio,fixedPoint.Y+(moving.Y-fixedPoint.Y)*ratio,0),false);
    }
    internal static void Run()
    {
        Program.Test("text corners scale font and wrapped box about every opposite corner without mutating the source",()=>
        {
            foreach(bool wrapped in new[]{false,true})
            foreach(int corner in Enumerable.Range(0,4))
            foreach(double ratio in new[]{.6,1.4,2.0})
            {
                var before=Text(wrapped); string fingerprint=Program.Fingerprint(before);
                var result=Resize(before,corner,ratio);
                Near(result.SizeMultiplier,before.SizeMultiplier*ratio,"size");
                Near(TextLayoutService.Em(result),TextLayoutService.Em(before)*ratio,"em");
                Program.Check(result.StylePreset==before.StylePreset && result.Bold==before.Bold && result.Italic==before.Italic,"typography changed");
                Program.Check(before.Layout.Lines.SequenceEqual(result.Layout.Lines),"line breaks changed");
                Near(result.LayoutBounds.Width,before.LayoutBounds.Width*ratio,"box width",.05);
                Near(result.LayoutBounds.Height,before.LayoutBounds.Height*ratio,"box height");
                var fixedBefore=before.EditHandles[(corner+2)%4]; var fixedAfter=result.EditHandles[(corner+2)%4];
                Near(fixedAfter.X,fixedBefore.X,"opposite X"); Near(fixedAfter.Y,fixedBefore.Y,"opposite Y");
                Near(result.Anchor.X,corner==0 || corner==3 ? before.LayoutBounds.Right-result.LayoutBounds.Width : before.Anchor.X,"anchor X");
                Near(result.Anchor.Y,corner==0 || corner==1 ? before.LayoutBounds.Bottom-result.LayoutBounds.Height : before.Anchor.Y,"anchor Y");
                if(corner==1 || corner==2) Program.Check(result.Anchor.X==before.Anchor.X,"unchanged X lost double precision");
                if(corner==2 || corner==3) Program.Check(result.Anchor.Y==before.Anchor.Y,"unchanged Y lost double precision");
                Program.Check(wrapped ? result.BoxWidth==before.BoxWidth*ratio : !result.BoxWidth.HasValue,"wrap mode/width changed");
                Program.Check(Program.Fingerprint(before)==fingerprint,"original mutated");
            }
        });
        Program.Test("frame corner handles follow the screen corner for frames drawn in any direction",()=>
        {
            // Drawn bottom-right to top-left: stored TopLeft is the visual bottom-right.
            var reversed=new FrameShape(new Point3d(100,100,0),new Point3d(0,100,0),new Point3d(0,0,0),new Point3d(100,0,0));
            var grown=(FrameShape)AnnotationInteraction.Edit(reversed,0,new Point3d(-10,-10,0),false);
            var pts=grown.GetPoints();
            Program.Check(pts.Min(q=>q.X)==-10 && pts.Min(q=>q.Y)==-10 && pts.Max(q=>q.X)==100 && pts.Max(q=>q.Y)==100,"top-left handle moved the wrong corner");
            var corner=AnnotationInteraction.VisualCorner(reversed.GetPoints(),2);
            Program.Check(corner.X==100 && corner.Y==100,"visual bottom-right corner");
        });
        Program.Test("dragging a text corner past its opposite corner clamps at the minimum size",()=>
        {
            var before=Text(false);
            var past=Resize(before,2,-1.5);
            Near(past.SizeMultiplier,TextShape.QuantiseSize(0),"crossed corner should clamp to the minimum");
        });
        Program.Test("text side handles change wrap width only, holding the opposite side and respecting minimum width",()=>
        {
            foreach(bool wrapped in new[]{true,false})
            foreach(int handle in new[]{4,5})
            foreach(double width in new[]{100.0,320.0,1.0})
            {
                var before=Text(wrapped); var b=before.LayoutBounds;
                var result=(TextShape)AnnotationInteraction.Edit(before,handle,new Point3d(handle==4 ? b.Left+width : b.Right-width,-999,0),true);
                Near(result.BoxWidth.Value,Math.Max(before.MinBoxWidth,width),"wrap width");
                Near(result.Anchor.Y,before.Anchor.Y,"side moved vertically");
                Program.Check(result.SameTextStyle(before),"side changed typography");
                if(handle==4) Near(result.Anchor.X,before.Anchor.X,"right side moved anchor");
                else Near(result.LayoutBounds.Right,b.Right,"left side moved right edge");
            }
        });
        Program.Test("side double-click restores auto width; corners do not; size quantisation preserves archived values",()=>
        {
            for(int handle=0;handle<6;handle++)
            {
                var text=Text(); var anchor=text.Anchor; double size=text.SizeMultiplier;
                text.AutoWidth(handle);
                Program.Check(text.BoxWidth.HasValue==!TextShape.IsSideHandle(handle),"auto width on wrong handle");
                Program.Check(text.Anchor==anchor && text.SizeMultiplier==size,"auto width changed anchor or font");
            }
            foreach(var sample in new[]{(.101,.15),(.5,.5),(1.224,1.2),(1.225,1.25),(1.249,1.25),(20.5,20.0)})
                Near(TextShape.QuantiseSize(sample.Item1),sample.Item2,"quantise",1e-10);
            var legacy=Text(); legacy.SizeMultiplier=1.237;
            var clone=(TextShape)ShapeSnapshot.Clone(legacy); Near(clone.SizeMultiplier,1.237,"archive rounded",1e-10);
            var same=(TextShape)AnnotationInteraction.Edit(legacy,0,new Point3d(legacy.EditHandles[0].X,legacy.EditHandles[0].Y,0),false);
            Program.Check(Program.Fingerprint(same)==Program.Fingerprint(legacy),"no-op rounded legacy size");
            var resized=Resize(legacy,2,1.1); Near(resized.SizeMultiplier*20,Math.Round(resized.SizeMultiplier*20),"drag not quantised",1e-10);
        });
        Program.Test("handle drawing, hit radius and outline scale at 100/150/200/250 percent DPI and independent zoom",()=>
        {
            foreach(float dpi in new[]{96f,144f,192f,240f})
            foreach(float zoom in new[]{.25f,1f,2f})
            {
                float scale=SelectionChrome.Scale(zoom,dpi), factor=dpi/96;
                Near(SelectionChrome.HandleSize(scale)*zoom,8*factor,"draw size");
                Near(SelectionChrome.HitRadius(scale)*zoom,8*factor,"hit radius");
                Near(SelectionChrome.OutlineWidth(scale)*zoom,factor,"outline width");
                var text=Text(); var handles=SelectionChrome.Handles(text,scale);
                Program.Check(handles.Length==6,"wrong handle count");
                var side=handles[4];
                Program.Check(NativeShapeAttributes.FindHandle(text,new PointF(side.X+7.99f*scale,side.Y),scale)==4,"inside hit radius missed");
                Program.Check(NativeShapeAttributes.FindHandle(text,new PointF(side.X+8.01f*scale,side.Y),scale)==-1,"outside hit radius hit");
                var box=SelectionChrome.Bounds(text,scale);
                Program.Check(handles.SequenceEqual(TextShape.BoxHandles(box)),"text handles are not on selection box");
            }
        });
        Program.Test("corners use diagonal cursors, sides horizontal and vertex edits crosshair",()=>
        {
            foreach(DrawShape shape in new DrawShape[]{Text(),new FrameShape(),new EllipseShape()})
            for(int handle=0;handle<4;handle++)
                Program.Check(SelectionChrome.CursorFor(shape,handle)==(handle%2==0 ? Cursors.SizeNWSE : Cursors.SizeNESW),"wrong corner cursor");
            foreach(int handle in new[]{4,5}) Program.Check(SelectionChrome.CursorFor(Text(),handle)==Cursors.SizeWE,"wrong side cursor");
            Program.Check(SelectionChrome.CursorFor(new LineShape(new Point3d(),new Point3d(10,10,0)),0)==Cursors.Cross,"vertex uses move cursor");
        });
        Program.Test("selection boxes enclose the painted boundary and stroke, including clouds and degenerate lines",()=>
        {
            var frame=new FrameShape(new Point3d(10,20,0),new Point3d(210,20,0),new Point3d(210,120,0),new Point3d(10,120,0));
            foreach(DrawShape shape in new DrawShape[]{Text(),frame,new EllipseShape(new Point3d(10,20,0),new Point3d(210,120,0)),
                new LineShape(new Point3d(10,20,0),new Point3d(210,20,0)),new CurveShape(new System.Collections.Generic.List<Point3d>{new Point3d(10,20,0),new Point3d(100,80,0),new Point3d(210,20,0)})})
            foreach(bool stroke in new[]{false,true})
            foreach(float scale in new[]{1f,2.5f})
            {
                shape.StrokeVisible=stroke; shape.ThicknessMultiplier=1.5f;
                if(shape.SupportsCloud) shape.CloudSize=24;
                using(var boundary=AnnotationGeometry.Boundary(shape))
                {
                    var b=boundary.GetBounds(); var box=SelectionChrome.Bounds(shape,scale);
                    float pad=3*scale+(stroke ? 6 : 0);
                    Near(box.Left,b.Left-pad,"left"); Near(box.Top,b.Top-pad,"top");
                    Near(box.Right,b.Right+pad,"right"); Near(box.Bottom,b.Bottom+pad,"bottom");
                    Program.Check(box.Contains(b),"box clips painted boundary");
                }
            }
            // Selection chrome never enters GH's window/crossing geometry.
            frame.CloudSize=0; frame.StrokeVisible=true;
            var native=new NativeShapeObject(frame,Color.Black,8); var attr=(NativeShapeAttributes)native.Attributes;
            var window=RectangleF.Inflate(attr.Bounds,.1f,.1f);
            Program.Check(attr.IsPickRegion(window,GH_PickBox.Window),"selection padding enlarged GH window geometry");
        });
        Program.Test("text handle interactions use press deltas, cancel exactly, and double-click auto width rolls back",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                try
                {
                    var obj=new NativeShapeObject(Text(),Color.Black,8);
                    GH_CanvasMouseEvent Mouse(int x,int y,int clicks=1) => new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,clicks,x,y,0));
                    foreach(bool wrapped in new[]{false,true})
                    foreach(int handle in Enumerable.Range(0,6))
                    {
                        obj.ReplaceShape(Text(wrapped),false);
                        string before=Program.Fingerprint(obj.Shape); var press=Mouse(40,40);
                        var drag=new AnnotationInteraction(controller,canvas,press,obj,handle);
                        canvas.ActiveInteraction=drag; drag.RespondToMouseDown(canvas,press);
                        drag.RespondToMouseMove(canvas,press);
                        Program.Check(Program.Fingerprint(obj.Shape)==before,"stationary press jumped");
                        var moved=Mouse(handle==0 || handle==3 ? -40 : 120,handle<=1 ? -40 : 120);
                        drag.RespondToMouseMove(canvas,moved);
                        Program.Check(Program.Fingerprint(obj.Shape)!=before,"drag did not edit handle "+handle);
                        // The controller's Lost path handles both focus/capture loss; Escape calls Cancel too.
                        typeof(CanvasAnnotationController).GetMethod("Lost",BindingFlags.Instance|BindingFlags.NonPublic,null,Type.EmptyTypes,null).Invoke(controller,null);
                        Program.Check(Program.Fingerprint(obj.Shape)==before && drag.Done,"focus loss failed to restore");
                        drag.RespondToMouseUp(canvas,Mouse(60,60));
                        Program.Check(Program.Fingerprint(obj.Shape)==before,"late release resurrected drag");
                    }
                    foreach(int handle in new[]{4,5})
                    {
                        string before=Program.Fingerprint(obj.Shape); var press=Mouse(40,40,2);
                        var click=new AnnotationInteraction(controller,canvas,press,obj,handle); canvas.ActiveInteraction=click;
                        click.RespondToMouseDown(canvas,press); click.RespondToMouseDoubleClick(canvas,press);
                        Program.Check(!((TextShape)obj.Shape).BoxWidth.HasValue,"double-click did not restore auto width");
                        click.Cancel(); canvas.ActiveInteraction=null;
                        Program.Check(Program.Fingerprint(obj.Shape)==before,"cancelled auto width did not restore");
                    }
                }
                finally { controller.Dispose(); }
            }
        });
        if(NativeShapeTests.DocumentAvailable()) DocumentUndo();
        else Console.WriteLine("SKIP (requires Rhino runtime): text handle release records exactly one undo; Escape/focus loss record none.");
    }
    private static void DocumentUndo()
    {
        Program.Test("each text handle gesture records once on release and Escape/focus loss roll back without undo",()=>
        {
            foreach(int handle in Enumerable.Range(0,6))
            foreach(string end in new[]{"release","Escape","focus"})
            foreach(bool autoWidth in TextShape.IsSideHandle(handle) ? new[]{false,true} : new[]{false})
            using(var doc=new GH_Document { Enabled=false })
            using(var canvas=new GH_Canvas())
            {
                canvas.Document=doc;
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var obj=new NativeShapeObject(Text(),Color.Black,8); doc.AddObject(obj,false);
                    doc.IsModified=false; int count=doc.UndoServer.UndoCount; string original=Program.Fingerprint(obj.Shape);
                    GH_CanvasMouseEvent Mouse(int x,int y) => new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,autoWidth ? 2 : 1,x,y,0));
                    var press=Mouse(40,40); var moved=Mouse(handle==0 || handle==3 ? -80 : 160,handle<=1 ? -80 : 160);
                    var drag=new AnnotationInteraction(controller,canvas,press,obj,handle); canvas.ActiveInteraction=drag;
                    drag.RespondToMouseDown(canvas,press);
                    drag.RespondToMouseMove(canvas,moved); drag.RespondToMouseMove(canvas,moved);
                    Program.Check(doc.UndoServer.UndoCount==count && !doc.IsModified,"preview recorded or dirtied");
                    string edited=Program.Fingerprint(obj.Shape); Program.Check(edited!=original,"gesture was noop");
                    if(end=="Escape")
                        typeof(CanvasAnnotationController).GetMethod("Command",BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(Keys),typeof(bool)},null).Invoke(controller,new object[]{Keys.Escape,true});
                    else if(end=="focus")
                        typeof(CanvasAnnotationController).GetMethod("Lost",BindingFlags.Instance|BindingFlags.NonPublic,null,Type.EmptyTypes,null).Invoke(controller,null);
                    drag.RespondToMouseUp(canvas,moved); drag.RespondToMouseUp(canvas,moved); canvas.ActiveInteraction=null;
                    if(end=="release")
                    {
                        Program.Check(doc.UndoServer.UndoCount==count+1,"release must record once");
                        doc.UndoServer.PerformUndo(); Program.Check(Program.Fingerprint(obj.Shape)==original,"undo did not restore exact text");
                        doc.UndoServer.PerformRedo(); Program.Check(Program.Fingerprint(obj.Shape)==edited,"redo did not restore exact text");
                    }
                    else Program.Check(doc.UndoServer.UndoCount==count && !doc.IsModified && Program.Fingerprint(obj.Shape)==original,"cancel changed document or recorded");
                }
                finally { controller.Dispose(); }
            }
        });
    }
}
