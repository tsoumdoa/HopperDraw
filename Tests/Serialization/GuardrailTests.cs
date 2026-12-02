using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using hopperdraw;
using Rhino.Geometry;
using Point=System.Drawing.Point;
internal static class GuardrailTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    internal static void Run()
    {
        Program.Test("per-canvas attach is idempotent; teardown releases interactions and registrations",()=>
        {
            int before=CanvasAnnotationController.Count;
            var hooks=(System.Collections.IDictionary)typeof(CanvasDrawingShortcut).GetField("Hooks",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                Program.Check(ReferenceEquals(controller,CanvasAnnotationController.Attach(canvas)),"duplicate session");
                Program.Check(!hooks.Contains(canvas), "ungated canvas registered an input hook");
                controller.Session.SetTool(0);
                var press=new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,10,10,0));
                var interaction=new AnnotationInteraction(controller,canvas,press);
                canvas.ActiveInteraction=interaction; interaction.RespondToMouseDown(canvas,press); interaction.RespondToMouseUp(canvas,press);
                canvas.ActiveInteraction=null;
                Program.Check(controller.Session.Draft.Active,"draft unexpectedly lost");
                // WinForms releases capture on normal mouse-up. The next vertex must survive it.
                SendMessage(canvas.Handle,0x215,IntPtr.Zero,IntPtr.Zero);
                Program.Check(controller.Session.Draft.Active,"normal capture release discarded multipoint draft");
                // Leave a real live interaction for Dispose to release itself.
                canvas.ActiveInteraction=new AnnotationInteraction(controller,canvas,press);
                controller.Dispose(); controller.Dispose();
                Program.Check(!hooks.Contains(canvas), "canvas input hook retained");
                Program.Check(canvas.ActiveInteraction==null && CanvasAnnotationController.Count==before,"session/interaction retained");
            }
        });
        Program.Test("canvas drag events gate production tool shortcuts until leave or drop",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var field=typeof(CanvasAnnotationController).GetField("_externalDrag",flags);
                bool Allowed()=>ToolShortcut.Allowed(MouseButtons.None,true,false,false,(bool)field.GetValue(controller));
                void Event(string name,EventArgs e)
                {
                    // Invoke our actual event registration; GH's other subscriber parses OS drag data in Rhino.
                    var key=typeof(Control).GetFields(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)
                        .First(f=>f.Name.IndexOf(name.Substring(2),StringComparison.OrdinalIgnoreCase)>=0).GetValue(null);
                    var events=(System.ComponentModel.EventHandlerList)typeof(System.ComponentModel.Component).GetProperty("Events",flags).GetValue(canvas);
                    var handlers=events[key];
                    foreach(var handler in handlers?.GetInvocationList() ?? new Delegate[0])
                        if(ReferenceEquals(handler.Target,controller)) handler.DynamicInvoke(canvas,e);
                }
                var drag=new DragEventArgs(new DataObject(),0,10,10,DragDropEffects.Copy,DragDropEffects.Copy);
                Program.Check(Allowed(),"idle keys blocked"); Event("OnDragEnter",drag); Program.Check(!Allowed(),"external drag admitted C");
                Event("OnDragLeave",EventArgs.Empty); Program.Check(Allowed(),"leave left tools blocked");
                Event("OnDragEnter",drag); Event("OnDragDrop",drag); Program.Check(Allowed(),"drop left tools blocked");
                controller.Dispose(); Event("OnDragEnter",drag); Program.Check(Allowed(),"disposed drag handler retained");
            }
        });
        Program.Test("Line draft primitives cover drag, multipoint, endpoint, closure and provisional state",()=>
        {
            var draft=new AnnotationDraft(); var threshold=new Size(6,6);
            Point3d P(double x,double y=0)=>new Point3d(x,y,0);
            void Down(double x,double y=0,int clicks=1,float scale=1) => draft.Down(0,P(x,y),new Point((int)x,(int)y),clicks,false,scale);
            Down(0); var segment=draft.Up(0,P(100),new Point(100,0),false,threshold);
            Program.Check(segment is LineShape && !draft.Active,"first drag did not produce one segment");
            Down(0); draft.Up(0,P(1),new Point(1,0),false,threshold);
            Program.Check(draft.Provisional && !draft.MultiPoint,"first click did not arm");
            Down(100); draft.Up(0,P(100),new Point(100,0),false,threshold); Down(100,100);
            var open=draft.Finish(0,false) as PolylineShape;
            Program.Check(open!=null && open.Points.Count==3 && !open.Closed,"multipoint Enter finish failed");
            Down(0); Down(100); var endpoint=draft.Down(0,P(102),new Point(102,0),1,false,1);
            Program.Check(endpoint is LineShape && !draft.Active,"endpoint click not finished");
            Down(0); Down(100); Down(100,100);
            var closed=draft.Down(0,P(2,2),new Point(2,2),1,false,1) as PolylineShape;
            Program.Check(closed?.Closed==true && closed.Points.Count==3,"first-point closure failed");
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas); controller.Session.SetTool(0);
                // Eligible tool ownership needs a document in Rhino; draft predicate itself is host-independent.
                Program.Check(!controller.Session.Draft.MultiPoint,"empty draft became multipoint");
                controller.Session.Draft.Down(0,P(0),Point.Empty,1,false,1);
                Program.Check(controller.Session.Draft.Provisional,"one-point draft unavailable to search");
                controller.Dispose();
            }
            draft.Cancel(); Down(0,0,1,.25f); Down(100,0,1,.25f); Down(100,100,1,.25f);
            Program.Check(draft.Down(0,P(2,1),new Point(8,4),1,false,.25f) is PolylineShape p && p.Closed,"closure did not scale in screen pixels");
        });
        Program.Test("tool state is one-shot, lock needs a fresh press; only palette keys style the canvas",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas); var session=controller.Session;
                Program.Check(session.DrawMode==-1,"default tool was not Select");
                ToolShortcut.Route(Keys.R,session.ToolKey); Program.Check(session.DrawMode==2 && !session.Locked,"R did not arm rectangle");
                session.Finished(); Program.Check(session.DrawMode==-1,"one-shot did not select");
                ToolShortcut.Route(Keys.R,session.ToolKey); ToolShortcut.Route(Keys.R,session.ToolKey); session.Finished();
                Program.Check(session.Locked && session.DrawMode==2,"fresh current key did not lock");
                ToolShortcut.Route(Keys.V,session.ToolKey); Program.Check(session.DrawMode==-1,"V did not select");
                foreach(var key in new[]{Keys.Q,Keys.W,Keys.A,Keys.S,Keys.D,Keys.F,Keys.G}) Program.Check(!StyleKeys.Match(key,false,out _),"positional style key survived");
                Program.Check(StyleKeys.Match(Keys.D3|Keys.Shift,false,out var fill) && fill.Fill && fill.Index==3,"fill palette broken");
                Program.Check(StyleKeys.Match(Keys.D0,false,out var reset) && reset.Index==0,"palette reset broken");
                var text=new TextEditSession(session,null,new TextShape(),true);
                Program.Check(!text.Commit(null,true),"blank text committed");
                controller.Dispose();
            }
        });
        Program.Test("headless handle/style primitives: clones, rollback and noops (no document undo)",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                var obj=new NativeShapeObject(new LineShape(new Point3d(20,20,0),new Point3d(200,20,0)),Color.Black,8);
                obj.Attributes.Selected=true;
                Program.Check(((NativeShapeAttributes)obj.Attributes).HandleAt(new PointF(20,20))==-1 && NativeShapeAttributes.FindHandle(obj.Shape,new PointF(20,20),1)==0,"endpoint region absent");
                var press=new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,20,20,0));
                var interaction=new AnnotationInteraction(controller,canvas,press,obj,0); canvas.ActiveInteraction=interaction;
                string before=Program.Fingerprint(obj.Shape);
                interaction.RespondToMouseMove(canvas,new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,40,80,0)));
                Program.Check(Program.Fingerprint(obj.Shape)!=before,"handle did not edit"); interaction.Cancel(); canvas.ActiveInteraction=null;
                Program.Check(Program.Fingerprint(obj.Shape)==before,"cancel did not restore");
                var restored=ShapeSnapshot.Clone(obj.Shape);
                var abandoned=new AnnotationInteraction(controller,canvas,press,obj,0);
                abandoned.RespondToMouseMove(canvas,new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,70,90,0)));
                string current=Program.Fingerprint(obj.Shape); abandoned.Cancel(false);
                Program.Check(Program.Fingerprint(obj.Shape)==current,"undo/deletion cancellation restored stale geometry");
                obj.ReplaceShape(restored,false);
                Program.Check(!AnnotationCommands.Apply(new[]{obj},"noop",s=>{}),"noop recorded");
                var undo=new NativeShapeUndoAction(obj);
                Program.Check(AnnotationCommands.Apply(new[]{obj},"style",s=>s.OverrideColor=Color.Red),"style not applied");
                Program.Check(obj.Shape.OverrideColor==Color.Red,"style bypassed replace");
                string styled=Program.Fingerprint(obj.Shape); undo.Swap(obj); Program.Check(Program.Fingerprint(obj.Shape)==before,"style undo lost shape");
                undo.Swap(obj); Program.Check(Program.Fingerprint(obj.Shape)==styled && !undo.ExpiresSolution,"style redo or expiration wrong"); controller.Dispose();
            }
        });
        if(NativeShapeTests.DocumentAvailable()) Program.Test("document handle cancellation stays clean; style changes record one undo",()=>
        {
            using(var document=new Grasshopper.Kernel.GH_Document { Enabled=false })
            using(var canvas=new GH_Canvas())
            {
                canvas.Document=document; var controller=CanvasAnnotationController.Attach(canvas);
                var obj=new NativeShapeObject(new LineShape(new Point3d(20,20,0),new Point3d(200,20,0)),Color.Black,8);
                document.AddObject(obj,false); obj.Attributes.Selected=true; document.IsModified=false;
                var press=new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,20,20,0));
                var interaction=new AnnotationInteraction(controller,canvas,press,obj,0); canvas.ActiveInteraction=interaction;
                string original=Program.Fingerprint(obj.Shape); int count=document.UndoServer.UndoCount;
                interaction.RespondToMouseMove(canvas,new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,40,80,0)));
                interaction.Cancel(); canvas.ActiveInteraction=null;
                Program.Check(!document.IsModified && document.UndoServer.UndoCount==count && Program.Fingerprint(obj.Shape)==original,"cancel dirtied or recorded");
                Program.Check(AnnotationCommands.Apply(new[]{obj},"style",s=>s.OverrideColor=Color.Red),"style rejected");
                Program.Check(document.UndoServer.UndoCount==count+1,"style must record exactly one undo");
                document.UndoServer.PerformUndo(); Program.Check(Program.Fingerprint(obj.Shape)==original,"style undo failed");
                controller.Dispose();
            }
        });
        else Console.WriteLine("SKIP (requires Rhino runtime): document handle cancellation and style undo recording");

    }
}

