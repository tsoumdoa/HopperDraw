using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        internal DrawingSession(GH_Canvas canvas, CanvasAnnotationController controller) { Canvas = canvas; Controller = controller; }
        internal bool Eligible => Controller.GateEligible;
        internal readonly DrawingActivation Activation = new DrawingActivation();
        internal void CloseStrip() { Activation.Close(); ExitDrawing(); }
        internal GH_Document OnPingDocument() => Canvas.Document;
        internal Color BorderColor => Color.Black;
        internal float LineThickness => 8;
        internal bool HasTool => DrawMode >= 0;
        internal bool Locked { get; private set; }
        internal int DrawMode { get; private set; } = -1;
        internal float CanvasScale => 1 / Math.Max(.01f, Canvas.Viewport.Zoom);
        internal readonly DrawShape PenStyle = new FrameShape();
        internal TextShape TextPen = new TextShape();
        internal SmoothingLevel Smoothing = SmoothingLevel.Medium;
        internal Color? PendingColorOverride => PenStyle.OverrideColor;
        internal float CurrentThicknessMultiplier => PenStyle.ThicknessMultiplier;
        internal DashStyle CurrentLineType => PenStyle.LineType;
        internal void Redraw() { Controller.FeedbackChanged(); Canvas.Invalidate(); }
        internal void Pen(Color? color, float width, DashStyle dash) { PenStyle.OverrideColor = color; PenStyle.ThicknessMultiplier = width; PenStyle.LineType = dash; Redraw(); }
        internal void ApplyPen(DrawShape shape)
        {
            if (shape is TextShape text) { TextPen.CopyStyleTo(text); TextPen.CopyTextStyleTo(text); }
            else { PenStyle.CopyStyleTo(shape); if (!shape.SupportsFill) { shape.FillColor = null; shape.HatchBackground = null; } if (!shape.SupportsCloud) shape.CloudSize = 0; }
        }
        internal void PenFrom(DrawShape shape) { if (shape is TextShape t) { t.CopyStyleTo(TextPen); t.CopyTextStyleTo(TextPen); } else shape.CopyStyleTo(PenStyle); Redraw(); }
        internal void ResetPen() { new FrameShape().CopyStyleTo(PenStyle); TextPen = new TextShape(); Smoothing = SmoothingLevel.Medium; Redraw(); }
        internal void ExitDrawing() { Draft.Cancel(); DrawMode=-1; Controller.ResetCursor(); Redraw(); }
        internal void SetTool(int mode)
        {
            if(!DrawingTool.Valid(mode)) return;
            Activation.Remember(mode);
            Controller.EndEditing(true); EndDraft(FinishDisposition.KeepTool); DrawMode=mode; Redraw();
        }
        internal void ToolKey(int mode) { if(mode>=0 && DrawMode==mode) ToggleLock(); else SetTool(mode); }
        internal void ToggleLock() { Locked=!Locked; Redraw(); }
        internal void Finished() { if(!Locked) ExitDrawing(); else Redraw(); }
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
            if (NativeAnnotations.Add(Canvas.Document, new[] { new NativeShapeObject(shape, Color.Black, 8) }, "Create annotation"))
            {
                if (disposition == FinishDisposition.FollowLock) Finished(); else Redraw();
            }
        }
    }
}
