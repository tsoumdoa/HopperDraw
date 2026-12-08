using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper.Kernel.Undo;
namespace hopperdraw
{
    internal static class AnnotationCommands
    {
        internal static bool Apply(IEnumerable<NativeShapeObject> objects, string name, Action<DrawShape> edit)
            => Replace(objects, name, shape => { edit(shape); return shape; });
        internal static bool Replace(IEnumerable<NativeShapeObject> objects, string name, Func<DrawShape,DrawShape> edit)
        {
            var changes = objects.Where(o => !o.IsOpaque).Distinct().Select(o =>
            {
                o.Attributes.PerformLayout(); var candidate = edit(ShapeSnapshot.Clone(o.Shape));
                return new { Object = o, Shape = candidate };
            }).Where(p => !ShapeSnapshot.Same(p.Object.Shape, p.Shape)).ToArray();
            if (changes.Length == 0) return false;
            var document = changes[0].Object.OnPingDocument();
            var record = new GH_UndoRecord("HopperDraw: " + name);
            foreach (var p in changes) record.AddAction(new NativeShapeUndoAction(p.Object));
            if (document != null && document.UndoUtil.RecordEvent(record) == Guid.Empty) return false;
            foreach (var p in changes) p.Object.ReplaceShape(p.Shape);
            return true;
        }
        internal static void Layer(IEnumerable<NativeShapeObject> objects, bool onTop)
        {
            var changed = objects.Where(o => !o.IsOpaque && o.OnTop != onTop).ToArray();
            if (changed.Length == 0) return;
            var record = new GH_UndoRecord("HopperDraw: Change layer");
            foreach (var o in changed) record.AddAction(new NativeShapeUndoAction(o));
            var document = changed[0].OnPingDocument();
            if (document != null && document.UndoUtil.RecordEvent(record) == Guid.Empty) return;
            foreach (var o in changed) { o.OnTop = onTop; o.ReplaceShape(o.Shape); }
        }
    }
}
