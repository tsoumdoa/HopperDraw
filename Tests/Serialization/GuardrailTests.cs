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
            using(var canvas=new GH_Canvas())
            {
                var controller=CanvasAnnotationController.Attach(canvas);
                Program.Check(ReferenceEquals(controller,CanvasAnnotationController.Attach(canvas)),"duplicate session");
                controller.Session.SetTool(1);
                var press=new GH_CanvasMouseEvent(canvas.Viewport,new MouseEventArgs(MouseButtons.Left,1,10,10,0));
                var interaction=new AnnotationInteraction(controller,canvas,press);
                canvas.ActiveInteraction=interaction; interaction.RespondToMouseDown(canvas,press); interaction.RespondToMouseUp(canvas,press);
                canvas.ActiveInteraction=null;
                Program.Check(controller.Session.Draft.Active,"draft unexpectedly lost");
                // WinForms releases capture on normal mouse-up. The next vertex must survive it.
                SendMessage(canvas.Handle,0x215,IntPtr.Zero,IntPtr.Zero);
                Program.Check(controller.Session.Draft.Active,"normal capture release discarded multipoint draft");
                controller.Dispose(); controller.Dispose();
                Program.Check(canvas.ActiveInteraction==null && CanvasAnnotationController.Count==before,"session/interaction retained");
            }
        });
        Program.Test("native handles edit clone; cancelled gestures restore; style commands suppress noops",()=>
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
                Program.Check(!AnnotationCommands.Apply(new[]{obj},"noop",s=>{}),"noop recorded");
                Program.Check(AnnotationCommands.Apply(new[]{obj},"style",s=>s.OverrideColor=Color.Red),"style not applied");
                Program.Check(obj.Shape.OverrideColor==Color.Red,"style bypassed replace"); controller.Dispose();
            }
        });
    }
}

