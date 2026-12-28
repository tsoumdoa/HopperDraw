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
                Program.Check(controller.Session.Draft.Provisional,"one-point draft lost provisional state");
                controller.Dispose();
            }
            draft.Cancel(); Down(0,0,1,.25f); Down(100,0,1,.25f); Down(100,100,1,.25f);
            Program.Check(draft.Down(0,P(2,1),new Point(8,4),1,false,.25f) is PolylineShape p && p.Closed,"closure did not scale in screen pixels");
        });
        Program.Test("Esc/switch draft ending preserves open geometry and drops provisional or held input",()=>
        {
            foreach(int mode in new[]{0,3})
            foreach(int count in new[]{0,1,2,4})
            {
                var draft=new AnnotationDraft();
                for(int i=0;i<count;i++) draft.Down(mode,new Point3d(i*50, i%2*30,0),new Point(i*50,i%2*30),1,false,1);
                var points=draft.Points.ToArray();
                var shape=draft.End(mode);
                Program.Check(!draft.Active && (shape!=null)==(count>=2),"draft validity changed on end");
                if(shape!=null)
                {
                    Program.Check(shape.GetPoints().Select(p=>new Point3d(p.X,p.Y,0)).SequenceEqual(points),"ending lost or added vertices");
                    Program.Check(!(shape is PolylineShape poly && poly.Closed) && !(shape is CurveShape curve && curve.Closed),"ending closed an open line");
                }
            }
            foreach(int mode in new[]{0,2,4,5,6,7})
            {
                var draft=new AnnotationDraft();
                draft.Down(mode,new Point3d(10,10,0),new Point(10,10),1,false,1);
                if(mode==4) draft.Sample(new Point3d(80,40,0),new PointF(10,10),new PointF(80,40));
                Program.Check(draft.End(mode)==null && !draft.Active && !draft.Held && draft.TakePlacement()==null,"held/provisional input survived Esc");
            }
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas); var session=controller.Session;
                foreach(int next in new[]{-1,2,7,8,4,5,6})
                {
                    session.SetTool(0);
                    session.Draft.Down(0,new Point3d(10,10,0),Point.Empty,1,false,1);
                    session.SetTool(next);
                    Program.Check(session.DrawMode==next && !session.Draft.Active,"switch failed to drop single point");
                }
                session.SetTool(4); controller.Bar.Source=()=>new StyleBarState { Target=new PenTarget(session) }; controller.Bar.Sync();
                controller.Bar.Activate(controller.Bar.Items.Single(i=>i.Part==StyleBar.Part.Stroke));
                var smoothing=controller.Bar.Flyout.Cells.Single(c=>c.Tip=="Pen smoothing: High");
                controller.Bar.Choose(smoothing);
                Program.Check(session.Smoothing==SmoothingLevel.High,"Pen flyout lost smoothing control");
                controller.Dispose();
            }
        });
        Program.Test("armed double-click sequences consume 0/1 points, accept 2+ once and preserve pending completion",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas); var session=controller.Session;
                GH_CanvasMouseEvent Mouse(int x,int y,int clicks=1,MouseButtons button=MouseButtons.Left)=>
                    new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(button,clicks,x,y,0));
                foreach(int mode in new[]{0,8,2,7,4,6})
                foreach(int count in new[]{0,1})
                {
                    session.SetTool(mode);
                    if(count==1) session.Draft.Down(mode,new Point3d(20,20,0),new Point(20,20),1,false,1);
                    var press=Mouse(23,23,2); var interaction=new AnnotationInteraction(controller,canvas,press);
                    canvas.ActiveInteraction=interaction;
                    Program.Check(interaction.RespondToMouseDown(canvas,press)==GH_ObjectResponse.Handled &&
                        interaction.RespondToMouseDoubleClick(canvas,press)==GH_ObjectResponse.Handled,"armed double-click escaped to GH");
                    interaction.RespondToMouseUp(canvas,press); canvas.ActiveInteraction=null;
                    Program.Check(session.DrawMode==mode && session.Draft.Points.Count==count,"incomplete double-click exited or changed draft");
                }
                foreach(int mode in new[]{0,3})
                {
                    session.SetTool(0); session.RoundLine=mode==3;
                    // The first click of a double-click places its final vertex. The second must add none.
                    session.Draft.Down(mode,new Point3d(20,20,0),new Point(20,20),1,false,1);
                    var first=Mouse(80,20); var a=new AnnotationInteraction(controller,canvas,first); canvas.ActiveInteraction=a;
                    a.RespondToMouseDown(canvas,first); a.RespondToMouseUp(canvas,first); canvas.ActiveInteraction=null;
                    var second=Mouse(81,21,2); var b=new AnnotationInteraction(controller,canvas,second); canvas.ActiveInteraction=b;
                    b.RespondToMouseDown(canvas,second); b.RespondToMouseDoubleClick(canvas,second);
                    var shape=controller.TakeDraft();
                    Program.Check(shape?.GetPoints().Length==2 && !session.Draft.Active,"double-click duplicated vertex or lost line");
                    Program.Check(controller.TakeDraft()==null,"double-click finished twice");
                    // A last-point press can already have completed a shape before Esc/switch or double-click.
                    var start=Mouse(20,20); var endpoint=Mouse(80,20);
                    session.Draft.Down(mode,new Point3d(start.CanvasLocation.X,start.CanvasLocation.Y,0),start.ControlLocation,1,false,session.CanvasScale);
                    session.Draft.Down(mode,new Point3d(endpoint.CanvasLocation.X,endpoint.CanvasLocation.Y,0),endpoint.ControlLocation,1,false,session.CanvasScale);
                    var c=new AnnotationInteraction(controller,canvas,endpoint); canvas.ActiveInteraction=c;
                    c.RespondToMouseDown(canvas,endpoint); c.RespondToMouseDoubleClick(canvas,endpoint);
                    Program.Check(controller.TakeDraft()?.GetPoints().Length==2,"pending completed shape was discarded or overwritten");
                }
                controller.Dispose();
            }
        });
        Program.Test("right-click resolves draft only on a click release; right-drag preserves it for native pan",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas); var session=controller.Session;
                GH_CanvasMouseEvent Mouse(int x,int y)=>new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Right,1,x,y,0));
                foreach(int count in new[]{1,2,3})
                {
                    session.SetTool(0);
                    for(int i=0;i<count;i++) session.Draft.Down(0,new Point3d(20+i*50,20,0),new Point(20+i*50,20),1,false,1);
                    var before=session.Draft.Points.ToArray(); var press=Mouse(200,200);
                    var click=new AnnotationInteraction(controller,canvas,press); canvas.ActiveInteraction=click;
                    click.RespondToMouseDown(canvas,press);
                    Program.Check(session.Draft.Points.SequenceEqual(before),"right press ended draft before click/drag split");
                    click.RespondToMouseUp(canvas,press); canvas.ActiveInteraction=null;
                    Program.Check(!session.Draft.Active && session.DrawMode==0,"click failed to resolve draft without document");
                    for(int i=0;i<count;i++) session.Draft.Down(0,before[i],new Point(i*50,20),1,false,1);
                    var pan=new AnnotationInteraction(controller,canvas,press); canvas.ActiveInteraction=pan;
                    pan.RespondToMouseDown(canvas,press); pan.RespondToMouseMove(canvas,Mouse(230,240));
                    Program.Check(canvas.ActiveInteraction is Grasshopper.GUI.Canvas.Interaction.GH_PanInteraction && session.Draft.Points.SequenceEqual(before),"right drag did not yield pan with draft kept");
                    canvas.ActiveInteraction=null;
                    // Even a release beyond threshold without an intermediate move must not accept.
                    var distant=new AnnotationInteraction(controller,canvas,press); canvas.ActiveInteraction=distant;
                    distant.RespondToMouseDown(canvas,press); distant.RespondToMouseUp(canvas,Mouse(230,240)); canvas.ActiveInteraction=null;
                    Program.Check(session.Draft.Points.SequenceEqual(before),"distant right release accepted draft");
                }
                controller.Dispose();
            }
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

        if(NativeShapeTests.DocumentAvailable()) FinishDocumentTests();
        else Console.WriteLine("SKIP (requires Rhino runtime): finish/switch geometry persistence, lock-dependent creation selection and one undo per accept route");

    }
    private static void FinishDocumentTests()
    {
        Program.Test("finish grammar persists exact geometry on Esc/switch and records one undo for every accept route",()=>
        {
            foreach(bool locked in new[]{false,true})
            foreach(string route in new[]{"Esc","switch","V","Enter","double-click","endpoint","endpoint double-click","right-click","release"})
            using(var document=new Grasshopper.Kernel.GH_Document { Enabled=false })
            using(var canvas=new GH_Canvas())
            {
                canvas.Document=document; var controller=CanvasAnnotationController.Attach(canvas,()=>true); var session=controller.Session;
                try
                {
                    session.SetTool(0); if(locked) session.ToggleLock();
                    GH_CanvasMouseEvent Mouse(int x,int clicks=1,MouseButtons button=MouseButtons.Left)=>
                        new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(button,clicks,x,20,0));
                    var first=Mouse(20); var last=Mouse(100);
                    var a=new Point3d(first.CanvasLocation.X,first.CanvasLocation.Y,0); var b=new Point3d(last.CanvasLocation.X,last.CanvasLocation.Y,0);
                    if(route!="release")
                    {
                        session.Draft.Down(0,a,first.ControlLocation,1,false,session.CanvasScale);
                        session.Draft.Down(0,b,last.ControlLocation,1,false,session.CanvasScale);
                    }
                    int undo=document.UndoServer.UndoCount;
                    if(route=="Esc")
                        typeof(CanvasAnnotationController).GetMethod("Command",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,
                            null,new[]{typeof(Keys),typeof(bool)},null).Invoke(controller,new object[]{Keys.Escape,true});
                    else if(route=="switch" || route=="V") session.SetTool(route=="V" ? -1 : 2);
                    else if(route=="Enter") session.CompleteDraft(session.Draft.Finish(0,false));
                    else
                    {
                        var press=route=="release" ? first : Mouse(100,route=="double-click" ? 2 : 1,route=="right-click" ? MouseButtons.Right : MouseButtons.Left);
                        var interaction=new AnnotationInteraction(controller,canvas,press); canvas.ActiveInteraction=interaction;
                        interaction.RespondToMouseDown(canvas,press);
                        if(route=="double-click") interaction.RespondToMouseDoubleClick(canvas,press);
                        interaction.RespondToMouseUp(canvas,route=="release" ? last : press);
                        interaction.RespondToMouseUp(canvas,route=="release" ? last : press); // Host duplicates cannot create twice.
                        canvas.ActiveInteraction=null;
                    }
                    var obj=document.Objects.OfType<NativeShapeObject>().Single();
                    Program.Check(obj.Shape is LineShape line && line.Start==a && line.End==b,route+" changed placed geometry");
                    Program.Check(obj.Attributes.Selected && document.UndoServer.UndoCount==undo+1,route+" selection or undo count wrong");
                    int expected=route=="Esc" ? 0 : route=="switch" ? 2 : route=="V" ? -1 : locked ? 0 : -1;
                    Program.Check(session.DrawMode==expected && !session.Draft.Active,route+" disposition wrong");
                    if(route=="endpoint double-click")
                    {
                        var tail=new MouseEventArgs(MouseButtons.Left,2,100,20,0);
                        typeof(CanvasAnnotationController).GetMethod("RouteMessage",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                            .Invoke(controller,new object[]{0x203,tail,false});
                        Program.Check(canvas.ActiveInteraction is AnnotationInteraction,"accepted endpoint double-click tail escaped to GH search");
                        var interaction=(AnnotationInteraction)canvas.ActiveInteraction;
                        var mouse=new GH_CanvasMouseEvent(canvas.Viewport,tail);
                        interaction.RespondToMouseDoubleClick(canvas,mouse); interaction.RespondToMouseUp(canvas,mouse); canvas.ActiveInteraction=null;
                        Program.Check(document.Objects.OfType<NativeShapeObject>().Count()==1 && document.UndoServer.UndoCount==undo+1,"endpoint double-click created twice");
                    }
                }
                finally { controller.Dispose(); }
            }
        });
    }
}

