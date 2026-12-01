using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Undo;

namespace hopperdraw
{
    internal static class NativeAnnotations
    {
        internal static bool Add(GH_Document document, IEnumerable<NativeShapeObject> shapes, string name)
        {
            if (document == null) return false;
            var array = shapes.ToArray();
            if (array.Length == 0) return false;
            var record = document.UndoUtil.CreateAddObjectEvent("HopperDraw: " + name, array);
            var added = new List<NativeShapeObject>();
            foreach (var shape in array)
            {
                if (!document.AddObject(shape, false))
                {
                    foreach (var rollback in added) document.RemoveObject(rollback, false);
                    return false;
                }
                added.Add(shape);
            }
            if (document.UndoUtil.RecordEvent(record) == Guid.Empty)
            {
                foreach (var rollback in added) document.RemoveObject(rollback,false);
                return false;
            }
            foreach (var obj in document.Objects) obj.Attributes.Selected = false;
            foreach (var shape in array) shape.Attributes.Selected = true;
            document.IsModified = true;
            Instances.ActiveCanvas?.Invalidate();
            return true;
        }
    }

    internal sealed class NativeShapeUndoAction : GH_ObjectUndoAction
    {
        private DrawShape _shape;
        private bool _onTop;
        internal NativeShapeUndoAction(NativeShapeObject obj) : base(obj.InstanceGuid)
        { obj.Attributes.PerformLayout(); _shape = ShapeSnapshot.Clone(obj.Shape); _onTop = obj.OnTop; }
        public override bool ExpiresSolution => false;
        protected override void Object_Undo(GH_Document document, IGH_DocumentObject obj) => Swap((NativeShapeObject)obj);
        protected override void Object_Redo(GH_Document document, IGH_DocumentObject obj) => Swap((NativeShapeObject)obj);
        internal void Swap(NativeShapeObject obj)
        {
            obj.Attributes.PerformLayout();
            var current = ShapeSnapshot.Clone(obj.Shape); bool layer = obj.OnTop;
            obj.OnTop = _onTop; obj.ReplaceShape(_shape); _shape = current; _onTop = layer;
        }
    }
}
