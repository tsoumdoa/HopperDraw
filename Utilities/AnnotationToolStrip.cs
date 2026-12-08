using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper.GUI.Canvas;
namespace hopperdraw
{
    // Canvas child with no focus/TabStop: keys continue to target the canvas while clicking tools.
    internal sealed class AnnotationToolStrip : StyleSurface
    {
        private readonly GH_Canvas _canvas;
        private readonly DrawingSession _session;
        private static readonly int[] Modes=new[]{-1}.Concat(DrawingTool.All.Select(t=>t.Index)).ToArray();
        private int _hover=-1,_pressed=-1;
        private static readonly SolidBrush KeyInk=new SolidBrush(Color.FromArgb(140,140,140));
        private static readonly StringFormat KeyFormat=new StringFormat { Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Far };
        internal AnnotationToolStrip(GH_Canvas canvas,DrawingSession session)
        {
            _canvas=canvas; _session=session; JoinTop=true; canvas.Controls.Add(this);
            canvas.HandleCreated+=HostReady; canvas.ParentChanged+=HostReady;
        }
        private void HostReady(object sender,EventArgs e)
        {
            if(!_canvas.IsDisposed && _canvas.IsHandleCreated) _canvas.BeginInvoke(new Action(_session.Controller.SyncBar));
        }
        internal void Sync()
        {
            if(IsDisposed || _canvas.IsDisposed) return;
            Bounds=new DockLayout(_canvas.ClientSize,S).Tools;
            Backdrop=CanvasAnnotationController.CanvasBack(); Visible=_session.Eligible && _session.Activation.Open;
            Invalidate();
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            _session.Controller.SyncBar();
        }
        private RectangleF Cell(int index) => DockLayout.ToolCell(index,Modes.Length+1,Width,S);
        private int At(Point p) => Enumerable.Range(0,Modes.Length+1).Where(i=>Cell(i).Contains(p)).DefaultIfEmpty(-1).First();
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hit=At(e.Location);
            if(hit!=_hover) { _hover=hit; Invalidate(); }
            Tip(hit<0 ? null : hit==Modes.Length ? "Lock tool \u00B7 press its key again to toggle" : Modes[hit]<0 ? "Select (V)" : DrawingTool.Get(Modes[hit]).Name+" ("+DrawingTool.Get(Modes[hit]).Key+")");
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { _hover=-1; Tip(null); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if(e.Button==MouseButtons.Left) { _pressed=At(e.Location); Capture=true; } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int hit=At(e.Location); bool apply=e.Button==MouseButtons.Left && hit>=0 && hit==_pressed;
            _pressed=-1; Capture=false;
            if(apply) { if(hit==Modes.Length) _session.ToggleLock(); else _session.SetTool(Modes[hit]); }
            base.OnMouseUp(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            PaintPanel(e.Graphics);
            using(var edge=new Pen(Edge)) e.Graphics.DrawLine(edge,8*S,0,Width-8*S,0);
            using(var separator=new Pen(Edge))
                foreach(int after in new[]{0,3,5,6})
                {
                    var a=Cell(after); var b=Cell(after+1); float x=(a.Right+b.Left)/2;
                    e.Graphics.DrawLine(separator,x,11*S,x,29*S);
                }
            for(int i=0;i<=Modes.Length;i++)
            {
                var box=Cell(i); bool selected=i==Modes.Length ? _session.Locked : _session.DrawMode==Modes[i];
                if(selected || i==_hover) FillRounded(e.Graphics,box,5*S,selected ? Color.FromArgb(220,232,255) : Color.FromArgb(235,235,235));
                if(i<Modes.Length)
                {
                    float fit=Math.Min(1,box.Width/(32*S));
                    var glyph=Centered(box,17*S*fit,17*S*fit); glyph.Offset(-2*S*fit,-2*S);
                    ToolGlyph.Draw(e.Graphics,Modes[i],glyph,Ink,1.6f*S);
                    if(_session.Locked && Modes[i]>=0 && _session.DrawMode==Modes[i])
                        using(var dot=new SolidBrush(Accent)) e.Graphics.FillEllipse(dot,DockLayout.LockDot(box,S));
                    var letter=Modes[i]<0 ? 'V' : DrawingTool.Get(Modes[i]).Key;
                    e.Graphics.DrawString(letter.ToString(),UiFont(FontStyle.Regular,8.5f*fit),KeyInk,
                        new RectangleF(box.X,box.Y,box.Width-2.5f*S,box.Height-1.5f*S),KeyFormat);
                }
                else
                {
                    // No key letter: centred across the cell, on the same glyph row as the tools.
                    float fit=Math.Min(1,box.Width/(32*S));
                    var glyph=Centered(box,17*S*fit,17*S*fit); glyph.Offset(0,-2*S);
                    ToolGlyph.DrawLock(e.Graphics,_session.Locked,glyph,Ink,1.6f*S);
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { _canvas.HandleCreated-=HostReady; _canvas.ParentChanged-=HostReady; }
            base.Dispose(disposing);
        }
    }
}
