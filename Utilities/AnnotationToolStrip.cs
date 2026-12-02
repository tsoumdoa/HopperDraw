using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI.Canvas;
namespace hopperdraw
{
    // Canvas child with no focus/TabStop: keys continue to target the canvas while clicking tools.
    internal sealed class AnnotationToolStrip : StyleSurface
    {
        private const string Setting = "HopperDraw.ToolStrip.Visible";
        private static event Action VisibilityChanged;
        private static bool? _shown;
        private static bool Shown => _shown ?? (_shown=Instances.Settings.GetValue(Setting,true)).Value;
        private readonly GH_Canvas _canvas;
        private readonly DrawingSession _session;
        private static readonly int[] Modes=new[]{-1}.Concat(DrawingTool.All.Select(t=>t.Index)).ToArray();
        private int _hover=-1,_pressed=-1;
        private static readonly SolidBrush KeyInk=new SolidBrush(Color.FromArgb(140,140,140));
        private static readonly StringFormat KeyFormat=new StringFormat { Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Far };
        internal AnnotationToolStrip(GH_Canvas canvas,DrawingSession session)
        {
            _canvas=canvas; _session=session; canvas.Controls.Add(this);
            VisibilityChanged+=Sync; canvas.HandleCreated+=HostReady; canvas.ParentChanged+=HostReady;
            Sync(); SyncMenu();
        }
        private void HostReady(object sender,EventArgs e)
        {
            if(!_canvas.IsDisposed && _canvas.IsHandleCreated) _canvas.BeginInvoke(new Action(()=> { Sync(); SyncMenu(); }));
        }
        internal void Sync()
        {
            if(IsDisposed || _canvas.IsDisposed) return;
            float s=S; int width=(int)Math.Ceiling(((Modes.Length+1)*34+8)*s),height=(int)Math.Ceiling(42*s);
            SetBounds(Math.Max(0,(_canvas.ClientSize.Width-width)/2),(int)(12*s),Math.Min(width,_canvas.ClientSize.Width),height);
            Backdrop=CanvasAnnotationController.CanvasBack(); Visible=Shown;
            Invalidate();
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Sync();
        }
        internal void SyncMenu()
        {
            var menu=_canvas.FindForm()?.MainMenuStrip;
            var view=menu?.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i=>i.Name=="mnuView" || i.Text.Replace("&","")=="View");
            if(view==null || view.DropDownItems.ContainsKey(Setting)) return;
            var item=new ToolStripMenuItem("HopperDraw tool strip") { Name=Setting,Checked=Shown,CheckOnClick=true };
            item.Click+=(s,e)=>
            {
                _shown=item.Checked; Instances.Settings.SetValue(Setting,item.Checked);
                VisibilityChanged?.Invoke();
            };
            view.DropDownOpening+=(s,e)=>item.Checked=Shown;
            view.DropDownItems.Add(item);
        }
        private RectangleF Cell(int index) => new RectangleF((4+index*34)*S,4*S,32*S,34*S);
        private int At(Point p) => Enumerable.Range(0,Modes.Length+1).Where(i=>Cell(i).Contains(p)).DefaultIfEmpty(-1).First();
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hit=At(e.Location);
            if(hit!=_hover) { _hover=hit; Invalidate(); }
            Tip(hit<0 ? null : hit==Modes.Length ? "Lock tool · press its key again to toggle" : Modes[hit]<0 ? "Select (V)" : DrawingTool.Get(Modes[hit]).Name+" ("+DrawingTool.Get(Modes[hit]).Key+")");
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
            for(int i=0;i<=Modes.Length;i++)
            {
                var box=Cell(i); bool selected=i==Modes.Length ? _session.Locked : _session.DrawMode==Modes[i];
                if(selected || i==_hover) FillRounded(e.Graphics,box,5*S,selected ? Color.FromArgb(220,232,255) : Color.FromArgb(235,235,235));
                if(i<Modes.Length)
                {
                    var glyph=Centered(box,17*S,17*S); glyph.Offset(-2*S,-2*S);
                    ToolGlyph.Draw(e.Graphics,Modes[i],glyph,Ink,1.6f*S);
                    var letter=Modes[i]<0 ? 'V' : DrawingTool.Get(Modes[i]).Key;
                    e.Graphics.DrawString(letter.ToString(),UiFont(FontStyle.Regular,8.5f),KeyInk,
                        new RectangleF(box.X,box.Y,box.Width-2.5f*S,box.Height-1.5f*S),KeyFormat);
                }
                else
                {
                    var center=Centered(box,14*S,18*S);
                    using(var pen=new Pen(Ink,1.6f*S))
                    {
                        e.Graphics.DrawRectangle(pen,center.X,center.Y+7*S,center.Width,10*S);
                        if(_session.Locked) e.Graphics.DrawArc(pen,center.X+3*S,center.Y,8*S,13*S,180,180);
                        else e.Graphics.DrawArc(pen,center.X+7*S,center.Y,8*S,13*S,180,180);
                    }
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { VisibilityChanged-=Sync; _canvas.HandleCreated-=HostReady; _canvas.ParentChanged-=HostReady; }
            base.Dispose(disposing);
        }
    }
}
