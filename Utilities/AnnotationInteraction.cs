using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;
using Grasshopper.Kernel.Undo;
using Rhino.Geometry;
namespace hopperdraw
{
    // Captures drawing and selected geometry/text handles only; body dragging is always GH's.
    internal sealed class AnnotationInteraction : GH_AbstractInteraction
    {
        private readonly CanvasAnnotationController _controller;
        private readonly DrawingSession _session;
        private readonly NativeShapeObject _object;
        private readonly int _handle;
        private readonly DrawShape _before;
        private readonly Grasshopper.Kernel.GH_Document _document;
        private readonly NativeShapeUndoAction _undo;
        private bool _done,_down,_autoPan,_doubleClick,_autoWidth;
        private readonly GH_CanvasMouseEvent _press;
        private bool Context => _press.Button==MouseButtons.Right;
        private DrawShape _pendingShape;
        internal bool IsDrawing => _object == null;
        internal bool Done => _done;
        internal bool HasDraft => _pendingShape != null || _session.Draft.Active;
        internal AnnotationInteraction(CanvasAnnotationController controller,GH_Canvas canvas,GH_CanvasMouseEvent e,NativeShapeObject obj=null,int handle=-1) : base(canvas,e,false)
        {
            _press=e; _controller=controller; _session=controller.Session; _document=canvas.Document; _object=obj; _handle=handle;
            if(obj!=null) { obj.Attributes.PerformLayout(); _before=ShapeSnapshot.Clone(obj.Shape); _undo=new NativeShapeUndoAction(obj); }
        }
        public override GH_ObjectResponse RespondToMouseDown(GH_Canvas sender,GH_CanvasMouseEvent e)
        {
            if(_down || _done) return GH_ObjectResponse.Handled; _down=true;
            _doubleClick=e.Clicks>=2;
            if(_object!=null) _controller.AssignCursor(SelectionChrome.CursorFor(_before,_handle));
            if(!Context && _object!=null && _doubleClick && _before is TextShape && TextShape.IsSideHandle(_handle))
            {
                _autoWidth=true;
                var proposal=(TextShape)ShapeSnapshot.Clone(_before); proposal.AutoWidth(_handle);
                _object.ReplaceShape(proposal,false);
            }
            if(!Context && _object==null && e.Clicks<2)
            {
                _session.BeginDraft();
                _pendingShape=_session.Draft.Down(_session.GeometryMode,P(e.CanvasLocation),e.ControlLocation,e.Clicks,Shift,_session.CanvasScale,_session.Smoothing);
            }
            return GH_ObjectResponse.Handled;
        }
        private static bool Shift => (Control.ModifierKeys & Keys.Shift)!=0;
        public override GH_ObjectResponse RespondToMouseMove(GH_Canvas sender,GH_CanvasMouseEvent e)
        {
            if(_done) return GH_ObjectResponse.Handled;
            if(_autoWidth) return GH_ObjectResponse.Handled;
            if(Context)
            {
                if(AnnotationDraft.Moved(ControlPointDown,e.ControlLocation,SystemInformation.DragSize))
                {
                    _done=true;
                    GH_AbstractInteraction navigation=(Control.ModifierKeys & Keys.Control)!=0 ? (GH_AbstractInteraction)new GH_ZoomInteraction(sender,_press) : new GH_PanInteraction(sender,_press);
                    sender.ActiveInteraction=navigation; navigation.RespondToMouseMove(sender,e);
                }
                return GH_ObjectResponse.Handled;
            }
            if(!_autoPan && AnnotationDraft.Moved(ControlPointDown,e.ControlLocation,SystemInformation.DragSize)) { sender.StartAutoPan(); _autoPan=true; }
            if(_object!=null)
            {
                // Chrome sits outside the geometry and the press can be anywhere in the hit target.
                // Apply the pointer delta to the original handle so neither causes an initial jump.
                var origin=_before is FrameShape ? VisualCorner(_before.GetPoints(),_handle) : _before.EditHandles[_handle];
                var point=new Point3d(origin.X+((double)e.CanvasLocation.X-_press.CanvasLocation.X),origin.Y+((double)e.CanvasLocation.Y-_press.CanvasLocation.Y),0);
                // A stationary side press must not turn auto width into a wrapped box. Returning
                // to the press also restores archived sizes that are between quantisation steps.
                var proposal=e.CanvasLocation==_press.CanvasLocation ? ShapeSnapshot.Clone(_before) : Edit(_before,_handle,point,Shift);
                if(ShapeRenderer.ValidPoints(proposal.GetPoints()) && (!(proposal is TextShape t) || !t.BoxWidth.HasValue || TextShape.ValidBox(t.Anchor.X,t.BoxWidth.Value))) _object.ReplaceShape(proposal, false);
            }
            else if(_session.Draft.Held)
                _session.Draft.Sample(P(e.CanvasLocation),sender.Viewport.ProjectPoint(_session.Draft.Points.Last().ToPointF()),e.ControlLocation);
            sender.Invalidate(); return GH_ObjectResponse.Handled;
        }
        // 0 top-left, 1 top-right, 2 bottom-right, 3 bottom-left of the points' bounding box (canvas Y down).
        internal static PointF VisualCorner(PointF[] points,int corner)
        {
            float l=points.Min(q=>q.X),r=points.Max(q=>q.X),t=points.Min(q=>q.Y),b=points.Max(q=>q.Y);
            return new PointF(corner==0 || corner==3 ? l : r, corner<2 ? t : b);
        }
        internal static DrawShape Edit(DrawShape before,int handle,Point3d point,bool shift)
        {
            var proposal=ShapeSnapshot.Clone(before); var points=proposal.GetPoints();
            if(proposal is TextShape text) text.MovePoint(handle,point);
            else if(proposal is EllipseShape ellipse)
            {
                var a=P(points[(handle+2)%4]);
                if(shift) point=GeometryUtilities.SnapToAspectRatio(a,point,Math.Abs((points[1].X-points[0].X)/Math.Max(.001,Math.Abs(points[3].Y-points[0].Y))));
                ellipse.MovePoint(handle,point);
            }
            else if(proposal is FrameShape frame)
            {
                // Chrome handles are numbered by screen corner; a frame drawn in any direction (or
                // loaded unsorted) stores its corners in drag order, so map through the sorted box.
                var fixedPoint=VisualCorner(points,(handle+2)%4); var a=P(fixedPoint);
                if(shift) point=GeometryUtilities.SnapToAspectRatio(a,point,Math.Abs((points[1].X-points[0].X)/Math.Max(.001,Math.Abs(points[3].Y-points[0].Y))));
                frame.TopLeft=new Point3d(Math.Min(a.X,point.X),Math.Min(a.Y,point.Y),0);
                frame.TopRight=new Point3d(Math.Max(a.X,point.X),Math.Min(a.Y,point.Y),0);
                frame.BottomRight=new Point3d(Math.Max(a.X,point.X),Math.Max(a.Y,point.Y),0);
                frame.BottomLeft=new Point3d(Math.Min(a.X,point.X),Math.Max(a.Y,point.Y),0);
            }
            else
            {
                if(shift && points.Length>1)
                {
                    bool closed=proposal is PolylineShape poly && poly.Closed || proposal is CurveShape curve && curve.Closed;
                    int anchor=proposal is LineShape ? 1-handle : handle>0 ? handle-1 : closed ? points.Length-1 : 1;
                    point=GeometryUtilities.SnapAngle(P(points[anchor]),point);
                }
                proposal.MovePoint(handle,point);
            }
            return proposal;
        }
        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender,GH_CanvasMouseEvent e)
        {
            _doubleClick=true;
            if(!_done && !Context && _object==null)
            {
                if(_pendingShape==null && DrawingTool.LineLike(_session.DrawMode)) _pendingShape=_session.Draft.Finish(_session.GeometryMode,false);
            }
            return GH_ObjectResponse.Handled;
        }
        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender,GH_CanvasMouseEvent e)
        {
            if(_done || e.Button!=_press.Button) return GH_ObjectResponse.Handled;
            _done=true; StopPan();
            if(Context)
            {
                // The press was captured only because a draft existed. Navigation takes over on drag.
                _controller.SuppressContextMenu();
                if(!AnnotationDraft.Moved(ControlPointDown,e.ControlLocation,SystemInformation.DragSize))
                    _session.EndDraft(FinishDisposition.FollowLock);
                return GH_ObjectResponse.Release;
            }
            if(_object!=null)
            {
                if(!ShapeSnapshot.Same(_before,_object.Shape))
                {
                    var record=new GH_UndoRecord("HopperDraw: Edit annotation handle"); record.AddAction(_undo);
                    if(sender.Document!=null)
                    {
                        if(sender.Document.UndoUtil.RecordEvent(record)==Guid.Empty) _object.ReplaceShape(_before, false);
                        else sender.Document.IsModified=true;
                    }
                }
            }
            else
            {
                var completed=_pendingShape ?? (_doubleClick ? null : _session.Draft.Up(_session.GeometryMode,P(e.CanvasLocation),e.ControlLocation,Shift,SystemInformation.DragSize,_session.CanvasScale));
                var placement=_session.Draft.TakePlacement();
                if(placement!=null) { var text=new TextShape(); _session.ApplyPen(text); placement.Fit(text); _controller.PlaceTextAfterRelease(_session,text); }
                else
                {
                    if(completed!=null) _controller.FinishedLeftClick();
                    _session.CompleteDraft(completed);
                }
            }
            sender.Invalidate(); return GH_ObjectResponse.Release;
        }
        internal DrawShape TakeDraft()
        {
            if(!IsDrawing) { Cancel(); return null; }
            if(_done) return _session.Draft.End(_session.GeometryMode);
            _done=true; StopPan();
            var shape=_pendingShape ?? _session.Draft.End(_session.GeometryMode);
            _pendingShape=null; return shape;
        }
        internal void Cancel(bool restore = true)
        {
            if(_done) return; _done=true; StopPan();
            if(_object!=null)
            {
                // Ignore stale gestures after undo, deletion, or a switch to another document.
                if(restore && ReferenceEquals(m_canvas.Document,_document) && (_document==null || ReferenceEquals(_object.OnPingDocument(),_document)))
                    _object.ReplaceShape(_before, false);
            }
            else if(!Context) _session.Draft.Cancel();
        }
        private void StopPan() { if(_autoPan) { m_canvas.StopAutoPan(); _autoPan=false; } }
        public override void Destroy()
        {
            var canvas=m_canvas; Cancel(); _controller.ResetCursor(); base.Destroy();
            if(canvas!=null && !canvas.IsDisposed && canvas.IsHandleCreated) canvas.BeginInvoke(new Action(_controller.RefreshCursor));
        }
        private static Point3d P(PointF p) => new Point3d(p.X,p.Y,0);
    }
}
