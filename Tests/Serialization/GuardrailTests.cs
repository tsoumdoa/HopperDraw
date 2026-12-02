using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using hopperdraw;
using Rhino.Geometry;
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
                Program.Check(hooks.Contains(canvas), "canvas input hook not registered");
                controller.Session.SetTool(1);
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
        Program.Test("headless handle/style primitives: clones, rollback and noops (no document undo)",()=>
        {
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                var obj=new NativeShapeObject(new LineShape(new Point3d(20,20,0),new Point3d(200,20,0)),Color.Black,8);
                obj.Attributes.Selected=true;
                Program.Check(((NativeShapeAttributes)obj.Attributes).HandleAt(new PointF(20,20))==0,"endpoint region absent");
                var press=new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,20,20,0));
                var interaction=new AnnotationInteraction(controller,canvas,press,obj,0); canvas.ActiveInteraction=interaction;
                string before=Program.Fingerprint(obj.Shape);
                interaction.RespondToMouseMove(canvas,new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,40,80,0)));
                Program.Check(Program.Fingerprint(obj.Shape)!=before,"handle did not edit"); interaction.Cancel(); canvas.ActiveInteraction=null;
                Program.Check(Program.Fingerprint(obj.Shape)==before,"cancel did not restore");
                var abandoned=new AnnotationInteraction(controller,canvas,press,obj,0);
                abandoned.RespondToMouseMove(canvas,new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,70,90,0)));
                string current=Program.Fingerprint(obj.Shape); abandoned.Cancel(false);
                Program.Check(Program.Fingerprint(obj.Shape)==current,"undo/deletion cancellation restored stale geometry");
                obj.ReplaceShape(new LineShape(new Point3d(20,20,0),new Point3d(200,20,0)),false);
                Program.Check(!AnnotationCommands.Apply(new[]{obj},"noop",s=>{}),"noop recorded");
                Program.Check(AnnotationCommands.Apply(new[]{obj},"style",s=>s.OverrideColor=Color.Red),"style not applied");
                Program.Check(obj.Shape.OverrideColor==Color.Red,"style bypassed replace"); controller.Dispose();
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

