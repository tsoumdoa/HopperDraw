using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;
using Grasshopper.Kernel;

namespace hopperdraw
{
    internal sealed class CanvasAnnotationController : IMessageFilter
    {
        private static readonly Dictionary<GH_Canvas, CanvasAnnotationController> Controllers = new Dictionary<GH_Canvas, CanvasAnnotationController>();
        private readonly GH_Canvas _canvas;
        private CanvasDrawingShortcut.Registration _hook;
        private DrawingGate.DocumentState _gate;
        private readonly Func<bool> _gateOverride;
        internal bool GateEligible => _gateOverride?.Invoke() ?? DrawingGate.CanEdit(_canvas.Document);
        private bool _enabled, _gateRefreshPending;
        private void ObserveGate()
        {
            if (_gate != null) _gate.Changed -= RefreshGate;
            _gate = DrawingGate.Observe(_canvas.Document);
            if (_gate != null) _gate.Changed += RefreshGate;
            RefreshGate();
        }
        // Never release the NativeWindow while its WndProc is passing a key through.
        private void QueueGateRefresh()
        {
            if (_gateRefreshPending || _disposed || _canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            _gateRefreshPending = true;
            _canvas.BeginInvoke(new Action(() => { _gateRefreshPending = false; if (!_disposed) RefreshGate(); }));
        }
        internal void RefreshGate()
        {
            // A context change can finish loading shapes without an ObjectsAdded event.
            _selected = null;
            bool enabled = Session.Eligible;
            if (enabled == _enabled) return;
            _enabled = enabled;
            if (enabled)
            {
                _hook = CanvasDrawingShortcut.Register(_canvas);
                if (_hook != null)
                {
                    _hook.Mouse = Message;
                    _hook.Command = Command;
                    _hook.Lost = Lost;
                    _hook.Drawing = () => Session.HasTool || Session.Draft.Active || _text != null;
                    _hook.InterruptGesture = Session.Activation.ResetGesture;
                    _hook.ContextMenu = ConsumeContextMenu;
                }
                ObserveRhinoEscape(true);
            }
            else
            {
                // The gate has already changed. Finish the still-valid editor in this
                // document before tearing down input; normal eligibility would reject it.
                _textEpoch++; EndText(true, false, true); Lost(); Session.CloseStrip();
                _hook?.Dispose(); _hook = null; ObserveRhinoEscape(false); _bar.CloseFlyout();
            }
            FeedbackChanged(); SyncBar(); _canvas.Invalidate();
        }
        private TextEditSession _text;
        private TextEditorControl _editor;
        private bool _endingText;
        private int _textEpoch;
        private GH_Document _textDocument;
        private void ObserveTextDocument()
        {
            if (_textDocument != null)
            {
                _textDocument.UndoStateChanged -= TextUndoChanged;
                _textDocument.ObjectsAdded -= ObjectsChanged;
                _textDocument.ObjectsDeleted -= ObjectsChanged;
            }
            _textDocument = _canvas.Document;
            if (_textDocument != null)
            {
                _textDocument.UndoStateChanged += TextUndoChanged;
                _textDocument.ObjectsAdded += ObjectsChanged;
                _textDocument.ObjectsDeleted += ObjectsChanged;
            }
        }
        internal void PlaceTextAfterRelease(DrawingSession owner, TextShape shape)
        {
            int epoch = _textEpoch; var document = _canvas.Document;
            _canvas.BeginInvoke(new Action(() =>
            {
                if (!_canvas.IsDisposed && epoch == _textEpoch && ReferenceEquals(document,_canvas.Document)) BeginText(owner,shape,true);
            }));
        }
        internal void BeginText(DrawingSession owner, TextShape shape, bool isNew)
        {
            EndText(true);
            if (!owner.Eligible || !ReferenceEquals(owner.OnPingDocument(), _canvas.Document)) return;
            if (!isNew) { shape = _canvas.Document.Objects.OfType<NativeShapeObject>().Select(o => o.Shape).OfType<TextShape>().FirstOrDefault(t => t.PersistentId == shape.PersistentId); if (shape == null) return; }
            DrawingOwner?.Draft.Cancel();

            var session = new TextEditSession(owner, _canvas.Document, shape, isNew);
            var font = TextLayoutService.Font(shape, (float)_canvas.Viewport.Zoom);
            TextEditorControl editor = null;
            try
            {
                editor = new TextEditorControl();
                editor.Font = font;
                // The model stores LF; a Win32 multiline EDIT control only breaks lines on CRLF.
                editor.Text = EditorText(shape.Text);
                editor.WordWrap = shape.BoxWidth.HasValue;
                _editor = editor;
                _text = session;
                if (!isNew) ShapeRenderer.EditingText.Add(session.TargetId);
                editor.Commit = () => EndText(true, true);
                editor.EscapeCommit = () => ResolveEscape(true);
                editor.Dismiss = () => _bar.FlyoutOpen && ResolveEscape(true);
                editor.Format = FormatKey;
                editor.Updating = EditorUpdating;
                editor.LostFocus += EditorLostFocus;
                editor.TextChanged += EditorTextChanged;
                LayoutEditor();
                _canvas.Controls.Add(editor);
                // The handle now exists: line count and wrapping are the control's own.
                LayoutEditor();
                _bar.Raise(); editor.BringToFront(); editor.Focus(); editor.SelectAll();
                _canvas.BeginInvoke(new Action(() => { if (ReferenceEquals(_editor, editor) && !editor.IsDisposed && !editor.ContainsFocus) editor.Focus(); }));
                Application.AddMessageFilter(this);
                FeedbackChanged(); _canvas.Invalidate();
            }
            catch
            {
                if (_text == session) EndText(false);
                else { editor?.Dispose(); font.Dispose(); }
                throw;
            }
        }
        private static Color Over(Color top, Color under)
        {
            float a = top.A / 255f;
            return Color.FromArgb((int)Math.Round(top.R * a + under.R * (1 - a)), (int)Math.Round(top.G * a + under.G * (1 - a)), (int)Math.Round(top.B * a + under.B * (1 - a)));
        }
        // The skin is only loaded inside Grasshopper; its default background stands in elsewhere.
        internal static Color CanvasBack()
        {
            var skin = GH_Skin.canvas_back;
            return skin.A == 0 ? Color.FromArgb(212, 208, 200) : Color.FromArgb(255, skin);
        }
        // A native text box cannot be transparent, so it takes the colour the canvas shows behind the text:
        // the canvas background, under the text box's own fill when it has one.
        internal static Color EditorBack(TextShape draft, Color canvas)
        {
            var back = Color.FromArgb(255, canvas);
            if (!draft.FillColor.HasValue || !(draft.FillOpacity > 0)) return back;
            var layer = draft.Hatch == HatchPattern.None ? draft.FillColor : draft.HatchBackground;
            return layer.HasValue ? Over(HatchRenderer.Ink(layer.Value, draft.FillOpacity), back) : back;
        }
        // Places the editor exactly over the text it stands in for: the content box of the draft's layout, grown
        // to whatever the control itself needs so that nothing scrolls. Runs on every text and style change.
        private void LayoutEditor()
        {
            if (_text == null || _editor == null) return;
            var draft = _text.Draft; var layout = draft.Layout;
            float zoom = (float)_canvas.Viewport.Zoom, em = layout.Em * zoom;
            var origin = _canvas.Viewport.ProjectPoint(new PointF(layout.Bounds.Left + layout.Padding, layout.Bounds.Top + layout.Padding));
            var back = EditorBack(draft, CanvasBack());
            if (_editor.BackColor != back) _editor.BackColor = back;
            var ink = Over(draft.TextColorOverride ?? _text.Owner.BorderColor, back);
            if (_editor.ForeColor != ink) _editor.ForeColor = ink;
            int Clamp(float value, int min) => float.IsNaN(value) ? min : (int)Math.Max(min, Math.Min(10000, Math.Ceiling(value)));
            int x = (int)Math.Round(origin.X), y = (int)Math.Round(origin.Y);
            float width = (layout.Bounds.Width - 2 * layout.Padding) * zoom;
            // Unwrapped text needs room for the caret after the last character, or the control scrolls sideways.
            if (!draft.BoxWidth.HasValue) width = Math.Max(width, _editor.ContentSize.Width) + Math.Max(4, .3f * em);
            _editor.SetBounds(x, y, Clamp(width, 4), _editor.Height);
            // Wrapping follows the width just set.
            _editor.Height = Clamp(Math.Max((layout.Bounds.Height - 2 * layout.Padding) * zoom, _editor.ContentSize.Height), 4);
            _editor.ResetScroll();
        }
        // The edited text's own box on screen, and that box grown to hold the native editor.
        private RectangleF TextFrame()
        {
            var layout = _text.Draft.Layout; float zoom = (float)_canvas.Viewport.Zoom;
            var corner = _canvas.Viewport.ProjectPoint(layout.Bounds.Location);
            return new RectangleF(corner.X, corner.Y, layout.Bounds.Width * zoom, layout.Bounds.Height * zoom);
        }
        private RectangleF EditorFrame() => RectangleF.Union(TextFrame(), RectangleF.Inflate(_editor.Bounds, 1, 1));
        // A polygon, so a clouded text keeps its corners here as it does once committed.
        private readonly PolylineShape _frameSample = new PolylineShape(new System.Collections.Generic.List<Rhino.Geometry.Point3d>(new Rhino.Geometry.Point3d[4]), true);
        // The editor hides the stored text, so the canvas paints the edited text's box (fill and border, live as
        // the style changes) and a thin editing frame around it.
        internal void PaintEditorFrame(Graphics g)
        {
            if (_text == null || _editor == null || g == null) return;
            var state = g.Save();
            try
            {
                g.ResetTransform(); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.None;
                var draft = _text.Draft; var frame = EditorFrame();
                float zoom = (float)_canvas.Viewport.Zoom, s = Math.Max(1, g.DpiX / 96f), stroke = 0;
                var sample = _frameSample;
                // Lobes depend on the box, so a cloud must use the size it will have once committed.
                var box = AnnotationGeometry.Clouded(draft) ? TextFrame() : frame;
                sample.Points[0] = new Rhino.Geometry.Point3d(box.Left, box.Top, 0); sample.Points[1] = new Rhino.Geometry.Point3d(box.Right, box.Top, 0);
                sample.Points[2] = new Rhino.Geometry.Point3d(box.Right, box.Bottom, 0); sample.Points[3] = new Rhino.Geometry.Point3d(box.Left, box.Bottom, 0);
                draft.CopyStyleTo(sample); sample.HatchScale = draft.HatchScale * zoom; sample.CloudSize = draft.CloudSize * zoom;
                using (var path = AnnotationGeometry.Boundary(sample))
                {
                    HatchRenderer.Paint(g, sample, path);
                    if (draft.StrokeVisible)
                    {
                        stroke = StyleValidation.EffectiveWidth(_text.Owner.LineThickness, draft.ThicknessMultiplier) * zoom;
                        using (var pen = new Pen(draft.OverrideColor ?? _text.Owner.BorderColor, stroke) { DashStyle = StyleValidation.SafeDash(draft.LineType), LineJoin = AnnotationGeometry.Clouded(draft) ? System.Drawing.Drawing2D.LineJoin.Round : System.Drawing.Drawing2D.LineJoin.Miter })
                            if (path.PointCount > 0) g.DrawPath(pen, path);
                    }
                }
                // Whole-pixel line on whole pixels (pixel centres are integers with the offset mode set above): a
                // hairline frame must not smear across two rows.
                float outset = stroke / 2 + 3 * s, line = (float)Math.Max(1, Math.Round(1.25f * s)), half = line % 2 == 1 ? 0 : .5f;
                var around = RectangleF.Inflate(frame, outset, outset);
                around = new RectangleF((float)Math.Floor(around.X) + half, (float)Math.Floor(around.Y) + half, (float)Math.Ceiling(around.Width), (float)Math.Ceiling(around.Height));
                using (var pen = new Pen(Color.FromArgb(0, 120, 215), line))
                using (var outline = StyleSurface.Rounded(around, 3 * s))
                    g.DrawPath(pen, outline);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("DrawingSession editor frame skipped: " + ex.Message); }
            finally { g.Restore(state); }
        }
        private void SyncEditor()
        {
            if (_text == null || _editor == null) return;
            _text.Buffer = _editor.Text; _text.Draft.Text = _editor.Text;
            LayoutEditor();
        }
        // Before the new text is drawn: grow first so a new line or character never shows scrolled.
        private void EditorUpdating() { SyncEditor(); }
        private void EditorTextChanged(object sender, EventArgs e)
        {
            SyncEditor();
            // Typing dismisses an open style flyout; the frame follows the text.
            _bar.CloseFlyout(); _canvas.Invalidate();
        }
        // The style bar or a format key restyled the draft: the editor shows it immediately.
        private void TextStyleChanged()
        {
            if (_text == null || _editor == null) return;
            var old = _editor.Font;
            _editor.Font = TextLayoutService.Font(_text.Draft, (float)_canvas.Viewport.Zoom);
            old.Dispose();
            LayoutEditor(); _canvas.Invalidate();
        }
        private StyleTarget TextTarget()
        {
            return new TextEditTarget(_text, _text.Owner.CurrentStyle, TextStyleChanged);
        }
        private bool FormatKey(Keys data)
        {
            if (_text == null || !StyleKeys.Match(data, true, out var key)) return false;
            // Always consumed while typing: an unused chord must not reach the text box as a control character.
            string result = TextTarget().Run(key);
            if (result != null) Notice(result);
            SyncBar(); return true;
        }
        // The number palette targets the current pen or directly selected annotations.
        private bool RunStyleKey(Keys data)
        {
            if (!StyleKeys.Match(data, false, out var key)) return false;
            string result = BarState()?.Target.Run(key);
            if (result == null) return false;
            Notice(result); SyncBar(); _canvas.Invalidate();
            return true;
        }
        private void EditorLostFocus(object sender, EventArgs e) { if (!_styleModal) EndText(true, true); }
        private readonly StyleBar _bar;
        private bool _barPending, _styleModal;
        private int _barSignature;
        internal StyleBar Bar => _bar;
        private StyleBarState BarState()
        {
            if (!Session.Eligible) return null;
            var drawing = DrawingOwner;
            StyleTarget target = null;
            if (_text != null) target = TextTarget();
            else if (Selected.Any()) target = new SelectionTarget(Selected, Session.CurrentStyle);
            else if (drawing != null) target = new PenTarget(drawing);
            else if (Session.Activation.Open) target = new PenTarget(Session);
            if (target == null || target.Shapes.Length == 0) return null;
            return new StyleBarState
            {
                Target = target, Typing = _text != null, ToolsOpen = Session.Activation.Open,
                Caption = StyleBarState.CaptionFor(target, drawing?.DrawMode ?? -1, _text != null)
            };
        }
        // Everything that decides which bar is shown. Style values are not included: every style change goes
        // through FeedbackChanged or the bar itself.
        private int BarSignature()
        {
            unchecked
            {
                var drawing = DrawingOwner;
                int hash = _text == null ? 17 : RuntimeHelpers.GetHashCode(_text);
                hash = hash * 31 + (drawing == null ? 0 : RuntimeHelpers.GetHashCode(drawing));
                hash = hash * 31 + (drawing?.DrawMode ?? -1);
                hash = hash * 31 + (Session.Activation.Open ? 1 : 0);
                hash = hash * 31 + _canvas.ClientSize.Width; hash = hash * 31 + _canvas.ClientSize.Height; hash = hash * 31 + _canvas.DeviceDpi;
                if (_enabled && _text == null)
                    foreach (var obj in Selected) hash = hash * 31 + obj.InstanceGuid.GetHashCode();
                return hash;
            }
        }
        private void QueueBar()
        {
            if (_barPending || _canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            _barPending = true;
            _canvas.BeginInvoke(new Action(() => { _barPending = false; SyncBar(); }));
        }
        internal void SyncBar()
        {
            if (_canvas.IsDisposed || _bar.IsDisposed) return;
            try
            {
                // Recorded first: a bar that fails must not be retried on every paint.
                _barSignature = BarSignature();
                _bar.Backdrop = CanvasBack();
                _bar.Sync();
                _tools?.Sync();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("DrawingSession style bar skipped: " + ex); }
        }
        private void CanvasResized(object sender, EventArgs e) => QueueBar();
        // The custom colour dialog takes focus and clicks; neither may end the text being styled.
        private void StyleModal(bool open)
        {
            _styleModal = open;
            if (open || _canvas.IsDisposed) return;
            if (_editor != null && !_editor.IsDisposed) _editor.Focus(); else RestoreCanvasFocus();
        }
        private void TextUndoChanged(object sender, GH_DocUndoEventArgs e)
        { if (e.Operation == GH_UndoOperation.Undo || e.Operation == GH_UndoOperation.Redo) { Lost(false); _textEpoch++; EndText(false); Session.Draft.Cancel(); ObserveGate(); QueueBar(); } }
        // New text follows the lock on completion; editing existing text always returns to Select.
        private void EndText(bool commit, bool finished = false, bool gateClosing = false)
        {
            if (_text == null || _endingText) return;
            _endingText = true;
            var session = _text; var editor = _editor;
            _text = null; _editor = null;
            try
            {
                Application.RemoveMessageFilter(this);
                ShapeRenderer.EditingText.Remove(session.TargetId); _bar.CloseFlyout();
                try
                {
                    session.Buffer = editor.Text;
                    bool eligible = session.Owner.Eligible || gateClosing;
                    if (commit) session.Commit(_canvas.Document, eligible); else session.Abort();
                }
                finally
                {
                    editor.LostFocus -= EditorLostFocus; editor.TextChanged -= EditorTextChanged;
                    // Esc / Ctrl+Enter / a canvas click end the edit while the editor still has focus. Removing a
                    // focused child lets Windows move focus to an arbitrary sibling (live Rhino: not the canvas), so
                    // drawing-mode keys (Escape, tool keys) stopped working and a click would place new text.
                    bool hadFocus = editor.ContainsFocus;
                    // Remove immediately; defer disposal until after this message/filter has returned.
                    _canvas.Controls.Remove(editor);
                    if (hadFocus) RestoreCanvasFocus();
                    if (!_canvas.IsDisposed && _canvas.IsHandleCreated) _canvas.BeginInvoke(new Action(() => { var font = editor.Font; editor.Dispose(); font.Dispose(); }));
                    else { var font = editor.Font; editor.Dispose(); font.Dispose(); }
                    FeedbackChanged(); _canvas.Invalidate();
                }
            }
            finally { _endingText = false; }
            if (finished || commit)
            {
                if (session.IsNew) Session.Finished(); else Session.ExitDrawing();
            }
        }
        internal static string EditorText(string model) => TextShape.NormalizeNewlines(model).Replace("\n", "\r\n");
        public bool PreFilterMessage(ref Message m)
        {
            if (_text == null) return false;
            // Document switches and undo cancel the editor; deletion also invalidates its target.
            if (!ReferenceEquals(_text.Document,_canvas.Document)) { EndText(false); return false; }
            if (!_text.Owner.Eligible) { RefreshGate(); return false; }
            // Styling is part of the edit: presses on the style bar, its flyout or its colour dialog never end it.
            if (_styleModal || _bar.Owns(m.HWnd)) return false;
            bool press = m.Msg == 0x201 || m.Msg == 0x204 || m.Msg == 0x207 || m.Msg == 0x20b, wheel = m.Msg == 0x20a;
            if (!press && !wheel) return false;
            if (press && m.HWnd != _editor.Handle || wheel && m.HWnd == _canvas.Handle) EndText(true, m.Msg == 0x201);
            return false;
        }
        private void ViewportChanged(object sender, GH_CanvasViewportChangedEventArgs e) => EndText(true);
        private Cursor _ownedCursor;
        private bool _refreshingCursor, _cursorRefreshPending;
        private readonly DrawingCursorCache _cursors = new DrawingCursorCache();
        private readonly AnnotationHintClock _hints;
        internal void Notice(string text) { _hints.Update(DrawingOwner,DrawingOwner?.DrawMode??-1,DrawingOwner?.Draft.Active==true || _text!=null); _hints.Notice(text); }
        // Explicit state changes (tool, mode, DPI, editor) refresh hints and the stationary-pointer cursor.
        internal void FeedbackChanged()
        {
            UpdateHints(); QueueBar(); _editor?.BringToFront();
            if (_cursorRefreshPending || _canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            _cursorRefreshPending = true;
            _canvas.BeginInvoke(new Action(() =>
            {
                _cursorRefreshPending = false;
                RefreshCursor();
            }));
        }
        // Paint and fade ticks only update hint state: they must never drive cursor or hover changes.
        private void UpdateHints()
        {
            var owner=DrawingOwner;
            _hints.Update(owner,owner?.DrawMode??-1,owner?.Draft.Active==true || _text!=null);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        private void DpiChanged(object sender,EventArgs e) { FeedbackChanged(); _canvas.Invalidate(); }
        internal void AssignCursor(Cursor cursor) { _ownedCursor=cursor; _canvas.Cursor=cursor; }
        internal void ResetCursor()
        {
            if(_ownedCursor==null) return;
            if(ReferenceEquals(_canvas.Cursor,_ownedCursor))
            {
                // A disposed canvas can still hold the Cursor object; detach before freeing its native handle.
                if(_canvas.IsDisposed) _canvas.Cursor=Cursors.Default;
                else { Instances.CursorServer.ResetCursor(_canvas); if(ReferenceEquals(_canvas.Cursor,_ownedCursor)) _canvas.Cursor=Cursors.Default; }
            }
            _ownedCursor=null;
        }
        internal void RefreshCursor()
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT || _refreshingCursor || _cursors.IsDisposed || _canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            // Only when the canvas window itself is under the pointer: never over the inline editor (a child),
            // a context menu, a colour dialog or any popup overlapping the canvas rectangle.
            if(WindowFromPoint(Cursor.Position)!=_canvas.Handle) return;
            _refreshingCursor=true;
            try { var p=_canvas.PointToClient(Control.MousePosition); Hover(_canvas,new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,0)); }
            finally { _refreshingCursor=false; }
        }
        // One physical Escape can arrive through both the HWND/editor route and Rhino's EscapeKeyPressed.
        private int _lastEscapeTick = Environment.TickCount - 10000;
        private bool _rhinoEscapeAwaitingHwnd, _rhinoExpectsHwnd;
        private bool FreshEscape(bool hwnd = false)
        {
            int now = Environment.TickCount;
            bool nearby = unchecked((uint)(now - _lastEscapeTick)) < 250;
            // Pair a Rhino-first delivery with its HWND counterpart. Later HWND presses are
            // always fresh, however quickly they arrive; this is not a keyboard debounce.
            if (hwnd && _rhinoEscapeAwaitingHwnd && nearby) { _rhinoEscapeAwaitingHwnd = false; return false; }
            if (!hwnd && nearby) return false;
            _rhinoEscapeAwaitingHwnd = !hwnd && _rhinoExpectsHwnd;
            _lastEscapeTick = now; return true;
        }
        private bool ResolveEscape(bool hwnd)
        {
            if (!FreshEscape(hwnd)) return true;
            // Slow work (adding a shape, repainting) must not let this press's other copy look fresh.
            try
            {
                var handled = ResolveFreshEscape();
                // Rhino can deliver Escape without a corresponding canvas keydown.
                if (handled && !hwnd) CanvasDrawingShortcut.NotifyClaim(_canvas, Keys.Escape);
                return handled;
            }
            finally { _lastEscapeTick = Environment.TickCount; }
        }
        private bool ResolveFreshEscape()
        {
            if (_bar.CloseFlyout()) return true;
            if (_text != null) { EndText(true, true); return true; }
            if (_canvas.ActiveInteraction is AnnotationInteraction active)
            {
                if (!active.IsDrawing) { active.Cancel(); _canvas.ActiveInteraction = null; return true; }
                if (active.HasDraft) { Session.EndDraft(FinishDisposition.KeepTool); return true; }
                active.Cancel(); _canvas.ActiveInteraction = null;
            }
            if (DrawingOwner != null)
            {
                if (Session.Draft.Active) Session.EndDraft(FinishDisposition.KeepTool);
                else Session.ExitDrawing();
                return true;
            }
            if (Session.Activation.Open)
            {
                if (Session.Activation.EscapeSelect()) Session.CloseStrip();
                return true;
            }
            return false;
        }
        internal DrawShape TakeDraft()
        {
            if (_canvas.ActiveInteraction is AnnotationInteraction active)
            {
                bool finished = active.Done; // inside its own mouse-up: GH releases it on Release
                var shape = active.TakeDraft(); if (!finished) _canvas.ActiveInteraction = null; return shape;
            }
            return Session.Draft.End(Session.GeometryMode);
        }
        private bool _suppressContextMenu;
        private bool _finishedLeftClick;
        internal void FinishedLeftClick() => _finishedLeftClick = true;
        internal void SuppressContextMenu() => _suppressContextMenu = true;
        private bool ConsumeContextMenu() { bool handled = _suppressContextMenu; _suppressContextMenu = false; return handled; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetFocus();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        private void RestoreCanvasFocus()
        {
            if (_canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            _canvas.Focus();
            // Host focus handling can run after this message; re-assert once if focus landed nowhere useful.
            _canvas.BeginInvoke(new Action(() => { if (!_canvas.IsDisposed && _text == null && !_canvas.Focused && CanvasOwnsKeyboard()) _canvas.Focus(); }));
        }
        // Keyboard input belongs to this canvas when it, or a container of it (the editor form/panels), holds focus,
        // or nothing does while its form is active. A focused text field elsewhere (GH search, panel editor) does not.
        private bool CanvasOwnsKeyboard()
        {
            if (_canvas.IsDisposed || !_canvas.IsHandleCreated) return false;
            var focus = GetFocus();
            if (focus == _canvas.Handle) return true;
            if (focus == IntPtr.Zero) return Form.ActiveForm != null && ReferenceEquals(Form.ActiveForm, _canvas.FindForm());
            return IsChild(focus, _canvas.Handle);
        }
        private bool _rhinoEscape;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void ObserveRhinoEscape(bool on)
        {
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT || on == _rhinoEscape || !Rhino.Runtime.HostUtils.RunningInRhino) return;
                if (on) Rhino.RhinoApp.EscapeKeyPressed += RhinoEscape; else Rhino.RhinoApp.EscapeKeyPressed -= RhinoEscape;
                _rhinoEscape = on;
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw Escape hook unavailable: " + ex.Message); }
        }
        private void RhinoEscape(object sender, EventArgs e)
        {
            if (_canvas.IsDisposed || !_canvas.IsHandleCreated) return;
            // Sample focus at delivery, not in the deferred callback: an HWND copy of this press only
            // exists when the canvas or its editor had the keyboard. Off the UI thread, assume it may.
            bool expectsHwnd = true;
            try { if (!_canvas.InvokeRequired) expectsHwnd = _canvas.Focused || (_editor != null && _editor.ContainsFocus); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw Escape focus sample skipped: " + ex.Message); }
            _canvas.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_canvas.IsDisposed || CanvasDrawingShortcut.MenuActive) return;
                    _rhinoExpectsHwnd = expectsHwnd;
                    if (_bar.FlyoutOpen) { ResolveEscape(false); return; }
                    if (_text != null)
                    {
                        // Only the editor this canvas owns, and only while it has focus.
                        if (_editor != null && _editor.ContainsFocus) ResolveEscape(false);
                        return;
                    }
                    if (!CanvasOwnsKeyboard()) return;
                    if (!_canvas.Focused) _canvas.Focus(); // later keys (tool keys) route through the canvas again
                    if (Command(Keys.Escape, false)) _canvas.Invalidate();
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw Escape skipped: " + ex); }
            }));
        }
        internal readonly DrawingSession Session;
        private bool _disposed;
        private bool _externalDrag;
        private void DragEntered(object sender, DragEventArgs e) { _externalDrag=true; }
        private void DragLeft(object sender, EventArgs e) { _externalDrag=false; }
        private void DragDropped(object sender, DragEventArgs e) { _externalDrag=false; }
        private readonly AnnotationToolStrip _tools;
        internal DrawingSession DrawingOwner => Session.HasTool && Session.Eligible ? Session : null;
        // Hover and overlay painting share a snapshot in document order. Native
        // attributes notify selection changes, so idle frames never rescan objects.
        private NativeShapeObject[] _selected;
        internal NativeShapeObject[] Selected => _selected ?? (_selected =
            _canvas.Document?.Objects.OfType<NativeShapeObject>().Where(o => o.Attributes.Selected && !o.IsOpaque).ToArray()
            ?? Array.Empty<NativeShapeObject>());
        internal static CanvasAnnotationController Attach(GH_Canvas canvas, Func<bool> gate = null)
        {
            if (canvas == null || canvas.IsDisposed) return null;
            if (!Controllers.TryGetValue(canvas, out var controller))
            { controller = new CanvasAnnotationController(canvas, gate); Controllers.Add(canvas, controller); }
            return controller;
        }
        internal static void Detach(GH_Canvas canvas) { if (Controllers.TryGetValue(canvas, out var controller)) controller.Dispose(); }
        internal static int Count => Controllers.Count;
        internal static bool OpenFromComponent(GH_Canvas canvas, HopperDrawComponent component)
        {
            if (canvas == null || canvas.IsDisposed || component.Locked ||
                !ReferenceEquals(component.OnPingDocument(), canvas.Document) || !DrawingGate.CanEdit(canvas.Document)) return false;
            var controller = Attach(canvas);
            if (controller == null || !controller.Session.Activation.Activate(controller.Session.Eligible, controller.Session.SetTool)) return false;
            controller.ClaimPointer();
            return true;
        }
        internal static void EditNative(GH_Canvas canvas, NativeShapeObject obj)
        {
            var controller=Attach(canvas);
            if (controller != null && obj.Shape is TextShape text && !obj.IsOpaque) controller.BeginText(controller.Session,text,false);
        }
        // These controls intentionally leave keyboard focus on the canvas.
        private void ClaimPointer() => CanvasDrawingShortcut.NotifyClaim(_canvas, Keys.None);

        private CanvasAnnotationController(GH_Canvas canvas, Func<bool> gate)
        {
            _canvas=canvas; _gateOverride=gate; Session=new DrawingSession(canvas,this);
            try
            {
            _hints=new AnnotationHintClock(() => { if(!canvas.IsDisposed) { UpdateHints(); canvas.Invalidate(); } });
            _bar=new StyleBar { Source=BarState,Modal=StyleModal,PointerPressed=ClaimPointer };
            _bar.Attach(canvas);
            _tools=new AnnotationToolStrip(canvas,Session);
            _tools.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) ClaimPointer(); };
            canvas.DragEnter+=DragEntered; canvas.DragLeave+=DragLeft; canvas.DragDrop+=DragDropped;
            canvas.DocumentChanged+=DocumentChanged; canvas.ViewportChanged+=ViewportChanged;
            canvas.Disposed+=Disposed; canvas.MouseMove+=Hover; canvas.Resize+=CanvasResized;
            canvas.DpiChangedAfterParent+=DpiChanged; canvas.CanvasPostPaintOverlay+=PaintHud;
            NativeShapeObject.SelectionChanged+=SelectionChanged;
            Session.CurrentStyle.Changed+=CurrentStyleChanged;
            ObserveTextDocument(); ObserveGate();
            }
            catch { Dispose(); throw; }
        }

        private void CurrentStyleChanged() { QueueBar(); _canvas.Invalidate(); }

        private bool CanActivate() => Session.Eligible && _text==null && _canvas.ActiveInteraction==null && _canvas.ActiveWidget==null && _canvas.ActiveObject==null && !_canvas.RecordPreviewBoundary;
        internal void EndEditing(bool commit) => EndText(commit);
        private void SelectionChanged(NativeShapeObject obj)
        {
            if (!ReferenceEquals(obj.OnPingDocument(), _canvas.Document)) return;
            _selected = null;
            QueueBar();
        }
        private void ObjectsChanged(object sender, GH_DocObjectEventArgs e)
        {
            bool shapesChanged = e.Objects.Any(obj => obj is NativeShapeObject);
            if (shapesChanged) _selected = null;
            Lost();
            if(shapesChanged && _text!=null && !_text.IsNew && !_canvas.Document.Objects.OfType<NativeShapeObject>().Any(o=>o.Shape.PersistentId==_text.TargetId)) EndText(false);
            QueueBar();
        }
        private void DocumentChanged(GH_Canvas sender, GH_CanvasDocumentChangedEventArgs e)
        { _textEpoch++; EndText(false); Lost(); Session.CloseStrip(); ObserveTextDocument(); ObserveGate(); QueueBar(); }
        private void Disposed(object sender,EventArgs e) => Dispose();
        internal void Dispose()
        {
            if(_disposed) return; _disposed=true;
            _textEpoch++; EndText(false); Lost();
            if(_textDocument!=null) { _textDocument.UndoStateChanged-=TextUndoChanged; _textDocument.ObjectsAdded-=ObjectsChanged; _textDocument.ObjectsDeleted-=ObjectsChanged; }
            _textDocument=null; _selected=null; _hook?.Dispose(); Controllers.Remove(_canvas);
            if (_gate != null) _gate.Changed -= RefreshGate;
            _gate = null;
            _canvas.DragEnter-=DragEntered; _canvas.DragLeave-=DragLeft; _canvas.DragDrop-=DragDropped;
            _canvas.DocumentChanged-=DocumentChanged; _canvas.ViewportChanged-=ViewportChanged;
            _canvas.Disposed-=Disposed; _canvas.MouseMove-=Hover; _canvas.Resize-=CanvasResized;
            _canvas.DpiChangedAfterParent-=DpiChanged; _canvas.CanvasPostPaintOverlay-=PaintHud;
            NativeShapeObject.SelectionChanged-=SelectionChanged;
            Session.CurrentStyle.Changed-=CurrentStyleChanged;
            _tools?.Dispose(); _bar?.Dispose(); ResetCursor(); _cursors.Dispose(); _hints?.Dispose(); ObserveRhinoEscape(false);
        }
        private void Lost() => Lost(true);
        private void Lost(bool restore)
        {
            Session.Activation.ResetGesture();
            // Capture loss comes after a normal release's WM_CONTEXTMENU, so this only ends an
            // interrupted right gesture's suppression; it must not swallow a later keyboard menu.
            _suppressContextMenu=false;
            if(_canvas.ActiveInteraction is AnnotationInteraction interaction) { interaction.Cancel(restore); _canvas.ActiveInteraction=null; }
            // Normal mouse-up releases WinForms capture between clicks; preserve an idle multipoint draft.
            ResetCursor();
        }
        private bool Eligible(Point client)
        {
            if(!CanActivate() || !_canvas.ModifiersEnabled || !_canvas.ClientRectangle.Contains(client) || (Control.ModifierKeys & Keys.Alt)!=0) return false;
            var point=_canvas.Viewport.UnprojectPoint(client);
            if(_canvas.Widgets.Any(w=>w.Visible && w.Contains(client,point))) return false;
            return _canvas.Document.SolutionState!=GH_ProcessStep.Process && _canvas.Document.SolutionState!=GH_ProcessStep.Aborted &&
                !(_canvas.Document.Owner!=null && client.X<100*_canvas.DeviceDpi/96f && client.Y<100*_canvas.DeviceDpi/96f);
        }
        internal static bool ComponentAt(GH_Document document,PointF point) => document!=null && NativeShapeAttributes.ComponentWins(document.Attributes,point);
        private void Message(int message, MouseEventArgs e, bool after)
        {
            try { RouteMessage(message,e,after); }
            catch (Exception ex) { InputFailed(ex); }
        }
        private void InputFailed(Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("HopperDraw input skipped: " + ex);
            try { Lost(); } finally { ResetCursor(); }
        }
        private void RouteMessage(int message, MouseEventArgs e, bool after)
        {
            // WM_CONTEXTMENU is sent while WM_RBUTTONUP is processed, so the flag armed on the
            // press must survive until then and is dropped afterwards; it can never go stale.
            if(after && message==0x205) { _suppressContextMenu=false; return; }
            if(after || e==null) return;
            bool finishingDoubleClick=message==0x203 && _finishedLeftClick;
            if(message==0x201 || message==0x203 || message==0x204 || message==0x20a) _finishedLeftClick=false;
            if(message==0x204) _suppressContextMenu=false;
            if(message==0x201 || message==0x203 || message==0x204 || message==0x20a) Session.Activation.ResetGesture();
            if(message==0x201 || message==0x203 || message==0x204 || message==0x20a) { _bar.CloseFlyout(); EndText(true,message==0x201 || message==0x203); }
            if((message!=0x201 && message!=0x203 && message!=0x204) || !Eligible(e.Location)) return;
            var mouse=new GH_CanvasMouseEvent(_canvas.Viewport,e); var p=mouse.CanvasLocation;
            // A last-point click may have accepted on the first release and already selected
            // the shape. Its native double-click tail still belongs to drawing, not GH search.
            if(finishingDoubleClick)
            {
                var tail=new AnnotationInteraction(this,_canvas,mouse);
                _canvas.ActiveInteraction=tail; tail.RespondToMouseDown(_canvas,mouse); return;
            }
            bool rightDraft=message==0x204 && DrawingOwner!=null && Session.Draft.Active;
            if(message==0x204 && !rightDraft) return;
            if(!rightDraft && ComponentAt(_canvas.Document,p)) return;
            // Selected handles have explicit regions, even when outside the shape's outline.
            var handleObject=DrawingOwner!=null || (Control.ModifierKeys & Keys.Control)!=0 ? null : Selected.Reverse().FirstOrDefault(o=>((NativeShapeAttributes)o.Attributes).HandleAt(p)>=0);
            int handle=handleObject==null ? -1 : ((NativeShapeAttributes)handleObject.Attributes).HandleAt(p);
            // A double-click on a text corner opens the editor (GH routes it to the attributes);
            // only side handles own double-click (auto width).
            if(message==0x203 && handleObject?.Shape is TextShape && handle>=0 && !TextShape.IsSideHandle(handle)) { handle=-1; handleObject=null; }
            var drawing=DrawingOwner;
            if(handle<0 && drawing==null || message==0x204 && drawing==null) return;
            if(message==0x204) { handle=-1; handleObject=null; }
            if(!rightDraft && handle<0 && message!=0x203 && CanvasObjectAt(p) && drawing?.Draft.MultiPoint!=true) return;
            ClaimPointer();
            var interaction=new AnnotationInteraction(this,_canvas,mouse,handleObject,handle);
            if(rightDraft) _suppressContextMenu=true; // this right press belongs to the draft, not to GH's menu
            _canvas.ActiveInteraction=interaction; interaction.RespondToMouseDown(_canvas,mouse);
        }
        private bool CanvasObjectAt(PointF p)
        {
            var hit=_canvas.Document?.RelevantObjectAtPoint(p,GH_RelevantObjectFilter.Attributes | GH_RelevantObjectFilter.Grips);
            return hit!=null && !(DrawingOwner!=null && hit.Object is NativeShapeObject);
        }
        private bool Command(Keys data) => Command(data, true);
        private bool Command(Keys data, bool hwnd)
        {
            bool eligible = Session.Eligible;
            if (eligible != _enabled) { QueueGateRefresh(); return false; }
            if (!eligible) return false;
            var key=data & Keys.KeyCode; var mods=data & Keys.Modifiers;
            if(key==Keys.Escape && _bar.FlyoutOpen) return ResolveEscape(hwnd);
            if(_text!=null)
            {
                if(key!=Keys.Escape && data!=(Keys.Control|Keys.Enter)) return false;
                if(key==Keys.Escape) return ResolveEscape(hwnd);
                EndText(true,true); return true;
            }
            if(!Session.Eligible || !_canvas.ModifiersEnabled || _canvas.RecordPreviewBoundary || _canvas.ActiveWidget!=null || _canvas.ActiveObject!=null) return false;
            if(key==Keys.Escape && _canvas.Document?.PreviewBoundary!=null) return false;
            if(key==Keys.Escape && (_canvas.ActiveInteraction==null || _canvas.ActiveInteraction is AnnotationInteraction)) return ResolveEscape(hwnd);
            if(ToolShortcut.Allowed(Control.MouseButtons,_canvas.Focused,CanvasDrawingShortcut.MenuActive,_canvas.ActiveInteraction!=null,_externalDrag))
            {
                if(Session.Activation.Route(data,Session.Eligible,Environment.TickCount,SystemInformation.DoubleClickTime,Session.ToolKey,Session.RestoreTool)) { FeedbackChanged(); return true; }
                if(RunStyleKey(data)) return true;
            }
            else Session.Activation.ResetGesture();
            if(_canvas.ActiveInteraction!=null) return false;
            if(DrawingOwner!=null && Session.Draft.Active && !Session.Draft.Held &&
                (data==(Keys.Control|Keys.Z) || mods==Keys.None && (key==Keys.Enter || key==Keys.Back)))
            {
                if(key==Keys.Back || key==Keys.Z) Session.Draft.Backspace(); else if(DrawingTool.LineLike(Session.DrawMode)) Session.CompleteDraft(Session.Draft.Finish(Session.GeometryMode,false));
                Session.Redraw(); return true;
            }
            return false;
        }
        private void Hover(object sender, MouseEventArgs e)
        {
            try { UpdateHover(e); }
            catch (Exception ex) { InputFailed(ex); }
        }
        private void UpdateHover(MouseEventArgs e)
        {
            if(_canvas.ActiveInteraction!=null || _canvas.ActiveObject!=null || _canvas.ActiveWidget!=null) return;
            // Component hit tests can visit every grip on the canvas. Without
            // an armed tool or a selected shape there is no cursor to display.
            if (!_enabled || (DrawingOwner == null && Selected.Length == 0)) { ResetCursor(); return; }
            Cursor cursor=null;
            if(Eligible(e.Location))
            {
                var p=_canvas.Viewport.UnprojectPoint(e.Location);
                if(!ComponentAt(_canvas.Document,p))
                {
                    if(DrawingOwner==null)
                    {
                        var selected=Selected;
                        for(int i=selected.Length-1;i>=0;i--)
                        {
                            int handle=((NativeShapeAttributes)selected[i].Attributes).HandleAt(p);
                            if(handle>=0) { cursor=SelectionChrome.CursorFor(selected[i].Shape,handle); break; }
                        }
                    }
                    else if(!CanvasObjectAt(p)) cursor=_cursors.Get(Session.DrawMode,_canvas.DeviceDpi);
                }
            }
            if(cursor==null) ResetCursor(); else AssignCursor(cursor);
            if(DrawingOwner!=null && DrawingOwner.Draft.Active) _canvas.Invalidate();
        }
        private void PaintHud(GH_Canvas canvas)
        {
            UpdateHints(); if(BarSignature()!=_barSignature) QueueBar();
            PaintEditorFrame(canvas.Graphics);
            var drawing=DrawingOwner;
            try
            {
            if(drawing!=null && drawing.Draft.Active)
            {
                var mouse=canvas.Viewport.UnprojectPoint(canvas.PointToClient(Control.MousePosition));
                var point=new Rhino.Geometry.Point3d(mouse.X,mouse.Y,0);
                var preview=drawing.Draft.Preview(drawing.GeometryMode,point,(Control.ModifierKeys & Keys.Shift)!=0);
                if(preview!=null) { if(drawing.DrawMode==5) drawing.TextPen.CopyStyleTo(preview); else drawing.ApplyPen(preview); ShapeRenderer.Render(canvas.Graphics,preview,Color.Black,8); ShapeRenderer.Ghost(canvas.Graphics,preview,Color.Black,drawing.CanvasScale); }
                if(drawing.Draft.NearStart(point,drawing.CanvasScale)) using(var ring=new Pen(Color.LimeGreen,2*drawing.CanvasScale))
                { var first=drawing.Draft.Points[0]; float r=9*drawing.CanvasScale; canvas.Graphics.DrawEllipse(ring,(float)first.X-r,(float)first.Y-r,2*r,2*r); }
            }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw draft preview skipped: " + ex); }
            float clearance=_bar.Visible ? canvas.ClientSize.Height-_bar.Top : 8*canvas.DeviceDpi/96f;
            AnnotationFeedback.Hint(canvas,drawing,_hints,_text!=null,clearance);
        }
    }
}
