using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;

namespace hopperdraw
{
    // Display is independent of the drawing gate, including on export-only canvases.
    internal sealed class NativeAnnotationPainter : IDisposable
    {
        private static readonly Dictionary<GH_Canvas, NativeAnnotationPainter> Painters = new Dictionary<GH_Canvas, NativeAnnotationPainter>();
        private readonly GH_Canvas _canvas;
        internal static void Attach(GH_Canvas canvas)
        {
            if (canvas != null && !canvas.IsDisposed && !Painters.ContainsKey(canvas))
                Painters.Add(canvas, new NativeAnnotationPainter(canvas));
        }
        internal static void Detach(GH_Canvas canvas) { if (canvas != null && Painters.TryGetValue(canvas, out var painter)) painter.Dispose(); }
        private NativeAnnotationPainter(GH_Canvas canvas)
        {
            _canvas = canvas;
            canvas.CanvasPrePaintWires += Paint;
            canvas.Disposed += Disposed;
        }
        private void Paint(GH_Canvas canvas) => Draw(canvas.Document?.Objects, canvas.Graphics, canvas.Viewport.Zoom);
        // Shared by the canvas callback and bitmap render tests. GH's export tile path
        // calls Regen_DrawMiddleGround too, with the tile projection already applied.
        internal static void Draw(IEnumerable<IGH_DocumentObject> objects, Graphics graphics, float zoom)
        {
            if (objects == null || graphics == null) return;
            foreach (var shape in objects.OfType<NativeShapeObject>())
            {
                try { ((NativeShapeAttributes)shape.Attributes).DrawBehindWires(graphics, zoom); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw background paint skipped: " + ex); }
            }
        }
        private void Disposed(object sender, EventArgs e) => Dispose();
        public void Dispose()
        {
            _canvas.CanvasPrePaintWires -= Paint;
            _canvas.Disposed -= Disposed;
            Painters.Remove(_canvas);
        }
    }
}
