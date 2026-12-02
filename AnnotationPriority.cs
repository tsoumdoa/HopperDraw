using System;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
namespace hopperdraw
{
    public sealed class AnnotationPriority : GH_AssemblyPriority
    {
        private static bool _loaded;
        public override GH_LoadingInstruction PriorityLoad()
        {
            if(_loaded) return GH_LoadingInstruction.Proceed;
            _loaded=true;
            Instances.CanvasCreated+=Created;
            Instances.CanvasDestroyed+=Destroyed;
            GH_Canvas.WidgetListCreated+=Widgets;
            if(Instances.IsDocumentEditor) Created(Instances.ActiveCanvas);
            return GH_LoadingInstruction.Proceed;
        }
        private static void Created(GH_Canvas canvas)
        {
            NativeAnnotationPainter.Attach(canvas);
            try { CanvasAnnotationController.Attach(canvas); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw session attach skipped: " + ex); }
        }
        private static void Destroyed(GH_Canvas canvas)
        { CanvasAnnotationController.Detach(canvas); NativeAnnotationPainter.Detach(canvas); }
        private static void Widgets(object sender, GH_CanvasWidgetListEventArgs e)
        {
            // WidgetListCreated can occur inside the constructor: wait for its handle before adding controls.
            if(!(sender is GH_Canvas canvas) || canvas.IsDisposed) return;
            // Image export may use a canvas without ever creating a control handle.
            NativeAnnotationPainter.Attach(canvas);
            if(canvas.IsHandleCreated) canvas.BeginInvoke(new Action(()=>Created(canvas)));
            else { canvas.HandleCreated-=Handle; canvas.HandleCreated+=Handle; }
        }
        private static void Handle(object sender,EventArgs e)
        {
            var canvas=(GH_Canvas)sender; canvas.HandleCreated-=Handle;
            canvas.BeginInvoke(new Action(()=>Created(canvas)));
        }
    }
}
