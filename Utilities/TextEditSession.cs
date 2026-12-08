using System;
using System.Linq;
using Grasshopper.Kernel;
namespace hopperdraw
{
    internal sealed class TextEditSession
    {
        internal readonly DrawingSession Owner;
        internal readonly object Document;
        internal readonly Guid TargetId;
        internal readonly TextShape Draft;
        internal string Buffer;
        internal bool StyleEdited;
        internal bool Ended { get; private set; }
        internal bool IsNew { get; }
        internal TextEditSession(DrawingSession owner, object document, TextShape shape, bool isNew)
        { Owner=owner; Document=document; TargetId=shape.PersistentId; IsNew=isNew; Draft=(TextShape)ShapeSnapshot.Clone(shape); Buffer=shape.Text; }
        internal void Abort() { Ended=true; }
        internal bool Commit(object currentDocument, bool eligible)
        {
            if (Ended) return false; Ended=true;
            if (!eligible || !ReferenceEquals(Document,currentDocument)) return false;
            var doc=(GH_Document)currentDocument;
            var obj=IsNew ? null : doc.Objects.OfType<NativeShapeObject>().FirstOrDefault(o=>!o.IsOpaque && o.Shape.PersistentId==TargetId);
            if (!IsNew && obj==null) return false;
            string text=TextShape.NormalizeNewlines(Buffer);
            if (text.Length>TextLayoutService.MaxTextLength) text=text.Substring(0,TextLayoutService.MaxTextLength);
            if (IsNew)
            {
                if (string.IsNullOrWhiteSpace(text)) return false;
                Draft.Text=text;
                return NativeAnnotations.Add(doc,new[]{new NativeShapeObject(Draft, System.Drawing.Color.Black,8) { OnTop = Owner?.OnTop ?? false }},"Create text");
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                var record=doc.UndoUtil.CreateRemoveObjectEvent("HopperDraw: Delete text",new[]{obj});
                if(doc.UndoUtil.RecordEvent(record)==Guid.Empty) return false;
                return doc.RemoveObject(obj,false);
            }
            return AnnotationCommands.Apply(new[]{obj},"Edit text",s=>
            {
                var live=(TextShape)s; live.Text=text;
                if(StyleEdited) { Draft.CopyStyleTo(live); Draft.CopyTextStyleTo(live); if(live.BoxWidth.HasValue) live.BoxWidth=live.ClampBoxWidth(live.BoxWidth.Value); }
            });
        }
    }
}
