using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
namespace hopperdraw
{
    internal enum FinishDisposition { FollowLock, KeepTool }

    internal sealed class DrawingSession
    {
        internal readonly GH_Canvas Canvas;
        internal readonly CanvasAnnotationController Controller;
        internal readonly AnnotationDraft Draft = new AnnotationDraft();
        internal DrawingSession(GH_Canvas canvas, CanvasAnnotationController controller, CurrentStyle current = null) { Canvas = canvas; Controller = controller; CurrentStyle = current ?? CurrentStyle.Shared; }
        internal bool Eligible => Controller.GateEligible;
        internal readonly DrawingActivation Activation = new DrawingActivation();
        internal void CloseStrip() { Activation.Close(); ExitDrawing(); }
        internal GH_Document OnPingDocument() => Canvas.Document;
        internal Color BorderColor => Color.Black;
        internal float LineThickness => 8;
        internal bool HasTool => DrawMode >= 0;
        internal bool OnTop;
        internal bool Locked { get; private set; }
        internal int DrawMode { get; private set; } = -1;
        internal float CanvasScale => 1 / Math.Max(.01f, Canvas.Viewport.Zoom);
        internal readonly CurrentStyle CurrentStyle;
        internal TextShape TextPen { get { var text = new TextShape(); ApplyPen(text); return text; } }
        // Edges belong to the Line and Arrow tools. Cloud arc memory is separate from general style.
        internal bool RoundLine;
        internal int GeometryMode => DrawingTool.LineLike(DrawMode) ? (RoundLine ? 3 : 0) : DrawMode;
        // Arrowheads of the next line, kept while the tool stays armed.
        internal bool StartHead, EndHead;
        private void ResetHeads() { StartHead = false; EndHead = DrawMode == 8; }
        internal double PendingCloud;
        internal bool PendingCloudEdited;
        internal bool PendingCloudStroke;
        internal SmoothingLevel Smoothing = SmoothingLevel.Medium;
        internal void Redraw() { Controller.FeedbackChanged(); Canvas.Invalidate(); }
        internal void ApplyPen(DrawShape shape)
        {
            CurrentStyle.Apply(shape);
            if (shape.SupportsCloud) { shape.CloudSize = DrawMode == 7 && !PendingCloudEdited ? CurrentStyle.LastCloudSize : PendingCloud; if (CloudStroke) shape.StrokeVisible = true; }
            if (shape.SupportsHeads) { shape.StartHead = StartHead; shape.EndHead = EndHead; }
        }
        // A cloud is its outline: the Cloud tool always draws one, even when stroke-off is remembered.
        internal bool CloudStroke => PendingCloudStroke || DrawMode == 7 && !PendingCloudEdited;
        internal void ResetPen() { PendingCloud = 0; PendingCloudStroke = false; PendingCloudEdited = false; ResetHeads(); CurrentStyle.Reset(); }
        internal void ExitDrawing() { PendingCloud = 0; PendingCloudStroke = false; PendingCloudEdited = false; Draft.Cancel(); DrawMode=-1; ResetHeads(); Controller.ResetCursor(); Redraw(); }
        internal void SetTool(int mode) => ChangeTool(mode, true);
        // D D restores the tools row without changing the current selection's style target.
        internal void RestoreTool(int mode) => ChangeTool(mode, false);
        private void ChangeTool(int mode, bool explicitPick)
        {
            if(!DrawingTool.Valid(mode)) return;
            Activation.Remember(mode);
            Controller.EndEditing(true); EndDraft(FinishDisposition.KeepTool);
            // Choosing a drawing tool starts the next shape; leaving a finished locked tool
            // armed keeps its newly selected annotation as the style target until the next gesture.
            if(mode>=0 && explicitPick) DeselectAnnotations();
            PendingCloud = 0; PendingCloudStroke = false; PendingCloudEdited = false; DrawMode=mode; Draft.StaysOpen=mode==8; ResetHeads(); Redraw();
        }
        private void DeselectAnnotations()
        {
            if (Canvas.Document != null)
                foreach (var obj in Canvas.Document.Objects.OfType<NativeShapeObject>()) obj.Attributes.Selected = false;
        }
        internal void BeginDraft()
        {
            if (Draft.Active) return;
            DeselectAnnotations();
            Redraw();
        }
        internal void ToolKey(int mode) { if(mode>=0 && DrawMode==mode) ToggleLock(); else SetTool(mode); }
        internal void ToggleLock() { Locked=!Locked; Redraw(); }
        internal void Finished() { PendingCloud = 0; PendingCloudStroke = false; PendingCloudEdited = false; if(!Locked) ExitDrawing(); else Redraw(); }
        internal void EditText(TextShape text) => Controller.BeginText(this, text, false);
        internal void EndDraft(FinishDisposition disposition)
        {
            CompleteDraft(Controller.TakeDraft(), disposition);
            Redraw();
        }
        internal void CompleteDraft(DrawShape shape, FinishDisposition disposition = FinishDisposition.FollowLock)
        {
            if (shape == null) return;
            ApplyPen(shape);
            if (!shape.HasPaint(BorderColor)) { Controller.Notice("Shape has no visible paint"); return; }
            if (NativeAnnotations.Add(Canvas.Document, new[] { new NativeShapeObject(shape, Color.Black, 8) { OnTop = OnTop } }, "Create annotation"))
            {
                if (disposition == FinishDisposition.FollowLock) Finished(); else Redraw();
            }
        }
    }
}
