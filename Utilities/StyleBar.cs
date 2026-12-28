using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace hopperdraw
{
    // What the bar shows right now. The host builds a fresh one for every refresh; null hides the bar.
    internal sealed class StyleBarState
    {
        internal StyleTarget Target;
        internal string Caption;
        internal bool ToolsOpen;
        internal static string CaptionFor(StyleTarget target, int mode, bool editing = false)
        {
            if (editing) return "Text";
            if (target is PenTarget) return mode < 0 ? "Next shape" : "Next " + DrawingTool.Get(mode).Name.ToLowerInvariant();
            var shapes = target.Shapes;
            if (shapes.Length != 1) return shapes.Length + " shapes";
            var shape = shapes[0];
            return shape is TextShape ? "Text" : shape is FrameShape ? (shape.CloudSize>0 ? "Cloud" : "Rectangle") : shape is EllipseShape ? "Ellipse" : shape.HasHeads ? "Arrow" : "Line";
        }
        internal bool Typing;        // a text is being typed: plain keys are text, only the Ctrl chords remain
    }

    // Shared base of the bar and its flyout: a child window of the canvas that never takes keyboard focus, so
    // the canvas keeps its tool keys and an open text editor keeps its caret while styles are clicked.
    internal abstract class StyleSurface : Control
    {
        internal static readonly Color Panel = Color.FromArgb(251, 251, 251), Edge = Color.FromArgb(70, 0, 0, 0),
            Ink = Color.FromArgb(48, 48, 48), Muted = Color.FromArgb(120, 120, 120), Faint = Color.FromArgb(190, 190, 190),
            Hot = Color.FromArgb(20, 0, 0, 0), Down = Color.FromArgb(40, 0, 0, 0),
            Accent = Color.FromArgb(0, 99, 177), AccentFill = Color.FromArgb(40, 0, 120, 215);
        private static readonly string Family = MessageFamily();
        private static string MessageFamily() { using (var font = SystemFonts.MessageBoxFont) return font.FontFamily.Name; }
        private readonly Dictionary<(int dpi, FontStyle style, float size), Font> _fonts = new Dictionary<(int, FontStyle, float), Font>();
        private readonly ToolTip _tips = new ToolTip();
        private string _tip;
        // Painted behind the rounded corners: a child window cannot be translucent, so it borrows the canvas colour.
        internal Color Backdrop = SystemColors.Control;

        protected StyleSurface()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserMouse, true);
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
            TabStop = false; Visible = false;
            // Explicit: a child otherwise inherits the canvas cursor (the drawing crosshair).
            Cursor = Cursors.Default;
        }
        internal float S => Math.Max(1, DeviceDpi / 96f);
        protected Font UiFont(FontStyle style = FontStyle.Regular, float size = 12)
        {
            var key = (DeviceDpi, style, size);
            if (!_fonts.TryGetValue(key, out var font)) { font = new Font(Family, size * S, style, GraphicsUnit.Pixel); _fonts.Add(key, font); }
            return font;
        }
        protected void Tip(string text)
        {
            if (text == _tip) return;
            _tip = text; _tips.SetToolTip(this, text ?? "");
        }
        internal bool JoinTop, JoinBottom;
        protected void PaintPanel(Graphics g)
        {
            g.Clear(Backdrop); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var path = Rounded(new RectangleF(.5f, JoinTop ? -8*S : .5f, Width - 1, Height - 1 + (JoinTop ? 8*S : 0) + (JoinBottom ? 8*S : 0)), 8 * S))
            using (var fill = new SolidBrush(Panel))
            using (var edge = new Pen(Edge))
            { g.FillPath(fill, path); g.DrawPath(edge, path); }
        }
        internal static GraphicsPath Rounded(RectangleF b, float radius)
        {
            var path = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(b.Width, b.Height));
            if (d <= 0) { path.AddRectangle(b); return path; }
            path.AddArc(b.Left, b.Top, d, d, 180, 90); path.AddArc(b.Right - d, b.Top, d, d, 270, 90);
            path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90); path.AddArc(b.Left, b.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }
        protected static void FillRounded(Graphics g, RectangleF b, float radius, Color color)
        {
            using (var path = Rounded(b, radius)) using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
        }
        protected static RectangleF Centered(RectangleF b, float width, float height) =>
            new RectangleF(b.Left + (b.Width - width) / 2, b.Top + (b.Height - height) / 2, width, height);
        protected override void WndProc(ref Message m)
        {
            // A right-click here must not bubble up as a context-menu request to the canvas.
            if (m.Msg == 0x7B) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _tips.Dispose(); foreach (var font in _fonts.Values) font.Dispose(); _fonts.Clear(); }
            base.Dispose(disposing);
        }
    }

    // One clickable (or heading) cell of a flyout. Bounds are device pixels inside the flyout.
    internal sealed class FlyoutCell
    {
        internal RectangleF Bounds;
        internal string Tip, Text;
        // Key: the shortcut of a clickable cell (added to its tooltip). Legend: its key cap, shown in a strip
        // under the cell. Hint: grey text at the right edge (the modifier of a heading's section, a row's key).
        internal string Key, Hint, Legend;
        // An empty legend reserves the same strip for unkeyed swatches in a keyed grid.
        internal RectangleF BodyBounds(float scale) => new RectangleF(Bounds.X, Bounds.Y, Bounds.Width,
            Bounds.Height - (Legend == null ? 0 : 14 * scale));
        internal RectangleF LegendBounds(float scale) => new RectangleF(Bounds.X, BodyBounds(scale).Bottom, Bounds.Width,
            Legend == null ? 0 : 14 * scale);
        internal bool Checked, Keep, Left;
        internal FontStyle Style = FontStyle.Regular;
        internal float TextSize = 12;
        internal Action Click;
        internal Action<Graphics, RectangleF> Draw;
    }

    // Flow layout in logical (96 dpi) units: cells wrap inside a fixed inner width, headings start a row.
    internal sealed class FlyoutLayout
    {
        internal const float Pad = 8, Gap = 4;
        internal readonly List<FlyoutCell> Cells = new List<FlyoutCell>();
        internal readonly float Scale, Inner;
        private float _x = Pad, _y = Pad, _row;
        internal FlyoutLayout(float scale, float inner = 192) { Scale = scale; Inner = inner; }
        private RectangleF Scaled(float x, float y, float w, float h) => new RectangleF(x * Scale, y * Scale, w * Scale, h * Scale);
        private void NewRow() { if (_row > 0) { _y += _row + Gap; _row = 0; } _x = Pad; }
        internal void Heading(string text, string hint = null)
        {
            NewRow();
            if (Cells.Count > 0) _y += 2;
            Cells.Add(new FlyoutCell { Bounds = Scaled(Pad, _y, Inner, 16), Text = text, Hint = hint, Left = true, TextSize = 11 });
            _y += 18;
        }
        internal FlyoutCell Add(float width, float height)
        {
            if (_x + width > Pad + Inner + .01f) NewRow();
            var cell = new FlyoutCell { Bounds = Scaled(_x, _y, width, height) };
            Cells.Add(cell); _x += width + Gap; _row = Math.Max(_row, height);
            return cell;
        }
        // Equal cells filling the inner width, `count` to a row.
        // Never degenerate on very narrow canvases: cells keep a minimum and wrap instead.
        internal float Share(int count) => Math.Max(12f, (Inner - (count - 1) * Gap) / count);
        internal Size Size => new Size((int)Math.Ceiling((Inner + 2 * Pad) * Scale),
            (int)Math.Ceiling((_y + (_row > 0 ? _row : -Gap) + Pad) * Scale));
    }

    // Popup panel above the bar. Also a child of the canvas, so it never activates or takes focus.
    internal sealed class StyleFlyout : StyleSurface
    {
        private readonly StyleBar _bar;
        private List<FlyoutCell> _cells = new List<FlyoutCell>();
        private int _hover = -1, _pressed = -1;
        private int _contentHeight;
        internal int ScrollOffset { get; private set; }
        internal int ViewportHeight => _contentHeight > Height ? Math.Max(0, Height - (int)(24 * S)) : Height;
        internal IReadOnlyList<FlyoutCell> Cells => _cells;
        internal StyleFlyout(StyleBar bar) { _bar = bar; }
        // anchor: centre of the opening button's top edge, in parent client pixels.
        internal void Open(FlyoutLayout layout, Point anchor)
        {
            _cells = layout.Cells; Backdrop = _bar.Backdrop;
            var size = layout.Size; var host = Parent?.ClientSize ?? size;
            int x = Math.Max(0, Math.Min(anchor.X - size.Width / 2, host.Width - size.Width));
            // Room above the bar, so a tall flyout scrolls instead of covering the bar.
            // With too little room (a tiny canvas) it overlaps the bar but stays inside the canvas.
            int height = Math.Min(Math.Min(size.Height, host.Height), Math.Max(Math.Min(size.Height, (int)(80 * S)), anchor.Y - (int)(6 * S)));
            int y = Math.Max(0, anchor.Y - height - (int)(6 * S));
            _contentHeight = size.Height;
            SetBounds(x, y, size.Width, height);
            // Clamp only: a refresh while open must keep hover and press state.
            ScrollOffset = Math.Max(0, Math.Min(ScrollOffset, _contentHeight - ViewportHeight));
            if (_hover >= _cells.Count) _hover = -1;
            if (!Visible) { Visible = true; BringToFront(); }
            Invalidate();
        }
        internal void Close()
        {
            Visible = false; _cells = new List<FlyoutCell>(); _hover = _pressed = -1; ScrollOffset = 0; Tip(null);
        }
        internal void ScrollBy(int pixels)
        {
            ScrollOffset = Math.Max(0, Math.Min(ScrollOffset + pixels, _contentHeight - ViewportHeight));
            _hover = _pressed = -1; Tip(null); Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(-(int)(e.Delta / 120f * 72 * S));
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
        }
        private int At(Point p)
        {
            if (p.Y >= ViewportHeight) return -1;
            p.Y += ScrollOffset;
            for (int i = 0; i < _cells.Count; i++) if (_cells[i].Click != null && _cells[i].Bounds.Contains(p)) return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int index = At(e.Location);
            if (index != _hover) { _hover = index; Tip(index < 0 ? null : Describe(_cells[index])); Invalidate(); }
        }
        internal static string Describe(FlyoutCell cell) => cell.Key == null ? cell.Tip : (cell.Tip ?? cell.Text) + " (" + cell.Key + ")";
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Tip(null); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            _bar.PointerPressed?.Invoke();
            // The footer provides click scrolling without taking focus from the canvas/text editor.
            if (e.Button == MouseButtons.Left && e.Y >= ViewportHeight)
            { ScrollBy((int)(72 * S) * (e.X < Width / 2 ? -1 : 1)); return; }
            if (e.Button == MouseButtons.Left) { _pressed = At(e.Location); Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int pressed = _pressed; _pressed = -1; Invalidate();
            if (e.Button == MouseButtons.Left && pressed >= 0 && pressed == At(e.Location)) _bar.Choose(_cells[pressed]);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; float s = S; PaintPanel(g);
            var saved = g.Save();
            g.SetClip(new Rectangle(0, 0, Width, ViewportHeight));
            g.TranslateTransform(0, -ScrollOffset);
            using (var ink = new SolidBrush(Ink))
            using (var muted = new SolidBrush(Muted))
            using (var keys = new SolidBrush(Color.FromArgb(150, 150, 150)))
            using (var ring = new Pen(Accent, 1.5f * s))
            using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var left = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                for (int i = 0; i < _cells.Count; i++)
                {
                    var cell = _cells[i];
                    if (cell.Click != null)
                    {
                        if (cell.Checked) FillRounded(g, cell.Bounds, 5 * s, AccentFill);
                        else if (i == _hover || i == _pressed) FillRounded(g, cell.Bounds, 5 * s, i == _pressed ? Down : Hot);
                    }
                    // The content sits above the key cap.
                    var body = cell.BodyBounds(s);
                    cell.Draw?.Invoke(g, body);
                    if (cell.Text != null)
                    {
                        var box = body;
                        if (cell.Left && cell.Click != null) { box.X += 8 * s; box.Width -= 8 * s; }
                        g.DrawString(cell.Text, UiFont(cell.Style, cell.TextSize), cell.Click == null ? muted : ink, box, cell.Left ? left : centre);
                    }
                    if (cell.Hint != null)
                        g.DrawString(cell.Hint, UiFont(FontStyle.Regular, 10), keys, cell.Click == null ? cell.Bounds : new RectangleF(body.Left, body.Top, body.Width - 8 * s, body.Height), right);
                    if (!string.IsNullOrEmpty(cell.Legend))
                        g.DrawString(cell.Legend, UiFont(FontStyle.Regular, 10), muted, cell.LegendBounds(s), centre);
                    if (cell.Checked) using (var path = Rounded(RectangleF.Inflate(cell.Bounds, -.75f * s, -.75f * s), 5 * s)) g.DrawPath(ring, path);
                }
            g.Restore(saved);
            if (ViewportHeight < Height)
                using (var brush = new SolidBrush(Muted))
                using (var line = new Pen(Edge))
                using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawLine(line, 8 * s, ViewportHeight, Width - 8 * s, ViewportHeight);
                    g.DrawString("↑ Up", UiFont(FontStyle.Regular, 10), brush, new RectangleF(0, ViewportHeight, Width / 2f, Height - ViewportHeight), centre);
                    g.DrawString("Down ↓", UiFont(FontStyle.Regular, 10), brush, new RectangleF(Width / 2f, ViewportHeight, Width / 2f, Height - ViewportHeight), centre);
                }
        }
    }

    // Always-visible style controls at the bottom centre of the canvas, replacing the passive tool chip:
    // tool buttons while drawing, typography while a text is targeted, and stroke/fill for the pen, the
    // selection or the text being typed. One click opens a flyout, one more applies; nothing here commits
    // an open text edit or cancels a draft.
    internal sealed class StyleBar : StyleSurface, IMessageFilter
    {
        internal enum Part { Caption, Size, Width, Bold, Italic, TextColor, Stroke, Fill, Dash, Edges, Layer, Divider }
        internal sealed class Item
        {
            internal Part Part; internal int Index; internal RectangleF Bounds; internal string Tip; internal bool Enabled = true;
        }
        private const float Pad = 4, Button = 28, Gap = 2, Inset = 12;
        private static readonly FrameShape Sample = new FrameShape();
        private readonly List<Item> _items = new List<Item>();
        private Item _hover, _pressed;
        private float _fit = 1;
        private Part? _open;
        private bool _filtering, _modal;
        internal readonly StyleFlyout Flyout;
        internal StyleBarState State { get; private set; }
        internal IReadOnlyList<Item> Items => _items;
        internal bool FlyoutOpen => _open.HasValue;
        // Host hook: builds the current state. The bar re-reads it after every action it performs.
        internal Func<StyleBarState> Source;
        // Raised around the modal custom-colour dialog so the host can keep an open text edit alive.
        internal Action<bool> Modal;
        // Every mouse-down on the bar or flyout interrupts a pending keyboard gesture, even on empty space.
        internal Action PointerPressed { get; set; }
        // Returns the chosen custom colour, or null when cancelled. Replaceable for tests.
        internal Func<Color, Color?> PickColor;

        internal StyleBar() { Flyout = new StyleFlyout(this); PickColor = AskColor; }
        internal void Attach(Control host) { host.Controls.Add(Flyout); host.Controls.Add(this); }
        internal bool Owns(IntPtr window) => IsHandleCreated && window == Handle || Flyout.IsHandleCreated && window == Flyout.Handle;
        internal void Raise() { if (Visible) BringToFront(); if (Flyout.Visible) Flyout.BringToFront(); }
        internal void Sync() => Present(Source?.Invoke());

        internal void Present(StyleBarState state)
        {
            State = state;
            if (state?.Target == null || Parent == null)
            {
                State = null; CloseFlyout(); _items.Clear(); _hover = _pressed = null; Tip(null);
                Visible = false; return;
            }
            JoinBottom = state.ToolsOpen;
            Arrange();
            if (_open.HasValue)
            {
                var item = _items.FirstOrDefault(i => i.Part == _open.Value && i.Enabled);
                if (item == null) CloseFlyout(); else ShowFlyout(item);
            }
            if (!Visible) { Visible = true; BringToFront(); if (Flyout.Visible) Flyout.BringToFront(); }
            Invalidate();
        }

        private void Arrange()
        {
            float s = S; var target = State.Target;
            Bounds = new DockLayout(Parent.ClientSize, s).Style;
            float x = 4;
            _items.Clear();
            void Add(Part part, float span, string tip, bool enabled = true, int index = 0)
            {
                _items.Add(new Item { Part = part, Index = index, Tip = tip, Enabled = enabled,
                    Bounds = new RectangleF(x, 5, span, 28) });
                x += span + 2;
            }
            void Divide() { Add(Part.Divider, 2, null); }
            Add(Part.Caption, 96, null, false);
            if (!target.AllText)
            {
                Add(Part.Stroke,34,"Stroke color " + StyleKeys.Digits + " / 0");
                Add(Part.Fill,34,target.FillShapes.Length > 0 ? "Fill color " + Keyed(StyleKeys.Digits,true) : "Fill applies to closed shapes and text boxes",target.FillShapes.Length>0); Divide();
                for(int i=0;i<4;i++) Add(Part.Width,26,StyleTarget.WidthNames[i] + " · " + (8*StyleTarget.Widths[i]) + " units",index:i);
                Divide(); Add(Part.Dash,28,"Line type");
                Add(Part.Edges,28,target.LineEdges ? "Edges: Sharp / Round · Arrowheads" : "Edges: Straight / Cloud",target.LineEdges || target.CloudShapes.Length>0);
                Add(Part.Layer,28,"Layer: Behind wires / On top", target is SelectionTarget || target is PenTarget);
            }
            if (target.Texts.Length > 0)
            {
                if (!target.AllText) Divide();
                Add(Part.TextColor, 26, target.AllText ? "Text color " + Keyed(StyleKeys.Digits) : "Text color"); Divide();
                for (int i=0;i<4;i++) Add(Part.Size,24,"Text size " + StyleTarget.WidthNames[i] + " · " + StyleTarget.TextSizes[i] + " units", index:i);
                Divide(); Add(Part.Bold,24,"Bold (Ctrl+B)"); Add(Part.Italic,24,"Italic (Ctrl+I)");
                if (target.AllText)
                {
                    Divide(); Add(Part.Stroke,28,"Box border: color, width, line type and edges"); Add(Part.Fill,28,"Box fill"); Add(Part.Edges,24,"Edges: Straight / Cloud",target.CloudShapes.Length>0);
                }
            }
            // Compact uniformly instead of dropping controls when the canvas is narrow.
            _fit = Math.Min(1, Width / (Math.Max(DockLayout.Width,x+2) * s));
            foreach(var item in _items)
            {
                var r=item.Bounds;
                item.Bounds=new RectangleF(r.X*s*_fit,r.Y*s,r.Width*s*_fit,r.Height*s);
            }
        }

        // A style key as it is pressed right now: on its own, or with Ctrl while a text is being typed; with
        // Shift for the fill.
        private string Keyed(string keys, bool fill = false) => StyleKeys.Label(keys, State != null && State.Typing, fill);
        // The modifier of a whole section, for its heading.
        private string Held(bool fill) => State.Typing ? (fill ? "Ctrl + Shift +" : "Ctrl +") : fill ? "Shift +" : null;
        private static bool Same(Item a, Item b) => a != null && b != null && a.Part == b.Part && a.Index == b.Index;
        internal Item At(Point p) => _items.FirstOrDefault(i => i.Part != Part.Divider && i.Bounds.Contains(p));
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var item = At(e.Location);
            if (!Same(item, _hover) && (item != null || _hover != null)) { _hover = item; Tip(item?.Tip); Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { _hover = null; Tip(null); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            PointerPressed?.Invoke();
            if (e.Button == MouseButtons.Left) { _pressed = At(e.Location); Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            var pressed = _pressed; _pressed = null; Invalidate();
            var released = At(e.Location);
            if (e.Button == MouseButtons.Left && Same(pressed, released)) Activate(released);
        }

        // Also the entry point for tests, which drive the bar without synthesising mouse input.
        internal void Activate(Item item)
        {
            if (State == null || item == null || !item.Enabled) return;
            var target = State.Target;
            switch (item.Part)
            {
                case Part.Size: target.TextSize(item.Index); break;
                case Part.Width: target.StrokeWidth(StyleTarget.Widths[item.Index]); break;
                case Part.Layer: target.ToggleLayer(); break;
                case Part.Bold: target.ToggleBold(); break;
                case Part.Italic: target.ToggleItalic(); break;
                case Part.Dash:
                case Part.Edges:
                case Part.TextColor:
                case Part.Stroke:
                case Part.Fill:
                    if (_open == item.Part) CloseFlyout();
                    else { if (_open.HasValue) Flyout.Close(); _open = item.Part; } // a different flyout starts unscrolled
                    break;
                case Part.Divider:
                    return;
                default: throw new ArgumentOutOfRangeException(nameof(item));
            }
            Sync();
        }
        internal void Choose(FlyoutCell cell)
        {
            if (State == null || cell?.Click == null) return;
            cell.Click();
            if (!cell.Keep) CloseFlyout();
            Sync();
        }

        internal bool CloseFlyout()
        {
            if (!_open.HasValue) return false;
            _open = null; Flyout.Close();
            if (_filtering) { Application.RemoveMessageFilter(this); _filtering = false; }
            Invalidate(); return true;
        }
        public bool PreFilterMessage(ref Message m)
        {
            // A press anywhere else dismisses the flyout; the press itself carries on to its target.
            bool press = m.Msg == 0x201 || m.Msg == 0x204 || m.Msg == 0x207 || m.Msg == 0x20b || m.Msg == 0xA1 || m.Msg == 0xA4;
            if (press && _open.HasValue && !_modal && !Owns(m.HWnd)) CloseFlyout();
            return false;
        }
        private void ShowFlyout(Item item)
        {
            var target = State.Target;
            float inner = Math.Min(192, Math.Max(24, Parent.ClientSize.Width / S - 2 * FlyoutLayout.Pad));
            var layout = new FlyoutLayout(S, inner);
            switch (item.Part)
            {
                case Part.Dash: BuildDash(layout, target); break;
                case Part.Edges: BuildEdges(layout, target); break;
                case Part.TextColor: BuildTextColor(layout, target); break;
                case Part.Stroke: BuildStroke(layout, target); break;
                case Part.Fill: BuildFill(layout, target); break;
                default: CloseFlyout(); return;
            }
            Flyout.Open(layout, new Point(Left + (int)(item.Bounds.Left + item.Bounds.Width / 2), Top));
            if (!_filtering) { Application.AddMessageFilter(this); _filtering = true; }
        }

        private Color? AskColor(Color initial)
        {
            _modal = true; Modal?.Invoke(true);
            try
            {
                using (var dialog = new ColorDialog { Color = initial, FullOpen = true })
                    return dialog.ShowDialog(FindForm()) == DialogResult.OK ? dialog.Color : (Color?)null;
            }
            finally { _modal = false; Modal?.Invoke(false); }
        }

        // Eleven matching inks/tints, with digits below the swatches. Zero aliases Black, or no fill.
        // Hatches keep a separate row of strong inks; recent/custom colours never get a key.
        // keyed: the number keys pick these swatches here. selected: the uniform current colour may be ticked
        // (false for mixed values or a hidden stroke).
        private void ColorCells(FlyoutLayout layout, StyleTarget target, bool keep, bool fill, bool keyed, Action none, bool noneChecked,
            bool selected, int? current, Action<Color?> choose)
        {
            float s = S; var basis = target.Basis;
            int columns = Math.Max(1, Math.Min(6, (int)((layout.Inner + FlyoutLayout.Gap) / 28)));
            FlyoutCell Cell(string tip, bool check, Action click, Action<Graphics, RectangleF> draw, string digit = null, bool reserveLegend = false)
            {
                var cell = layout.Add(layout.Share(columns), reserveLegend ? 38 : 24);
                cell.Tip = tip; cell.Checked = check; cell.Keep = keep; cell.Click = click; cell.Draw = draw;
                cell.Key = keyed && digit != null ? Keyed(digit, fill) : null;
                cell.Legend = reserveLegend ? digit ?? "" : null;
                return cell;
            }
            void Plain(Color color, string tip) => Cell(tip, selected && current == color.ToArgb(), () => choose(color), (g, r) => Swatch(g, r, color, s));
            foreach (var entry in AnnotationPalette.Entries)
            {
                var color = fill ? entry.Tint : entry.Ink;
                string digit = keyed ? entry.Key?.ToString(CultureInfo.InvariantCulture) : null;
                var cell = Cell(fill ? entry.TintName : entry.Name, selected && current == color.ToArgb(), () => choose(color),
                    (g, r) => Swatch(g, r, color, s), digit, keyed);
                if (!fill && keyed && entry.Key == 1) cell.Key += " / " + Keyed("0");
            }
            if (none != null) Cell("None", noneChecked, none, (g, r) => NoneSwatch(g, r, s), fill && keyed ? "0" : null, keyed);
            if (fill)
            {
                layout.Heading("As ink (for hatches)");
                foreach (var entry in AnnotationPalette.Entries.Take(6)) Plain(entry.Ink, entry.Name + " as ink");
            }
            layout.Heading("Recent · custom");
            foreach (var recent in AnnotationMenuBuilder.Recent.Where(r => !AnnotationPalette.Contains(r)).ToArray())
                Plain(recent, "Recent #" + recent.ToArgb().ToString("X8"));
            var start = current.HasValue ? Color.FromArgb(current.Value) : basis;
            Cell("Custom…", false, () => { var picked = PickColor?.Invoke(start); if (picked.HasValue) choose(picked.Value); }, (g, r) => CustomSwatch(g, r, s));
        }
        private void BuildStroke(FlyoutLayout layout, StyleTarget target)
        {
            var shapes = target.Shapes; float s = S;
            if (target is PenTarget pen && pen.Owner.DrawMode == 4)
            {
                layout.Heading("Smoothing");
                foreach (SmoothingLevel level in Enum.GetValues(typeof(SmoothingLevel)))
                {
                    var cell = layout.Add(layout.Share(3), 24);
                    cell.Text = level.ToString(); cell.Tip = "Pen smoothing: " + level;
                    cell.Checked = pen.Owner.Smoothing == level; cell.Keep = true;
                    cell.Click = () => { pen.Owner.Smoothing = level; pen.Owner.Redraw(); };
                }
            }
            bool live = StyleTarget.Uniform(shapes, x => x.StrokeVisible, out bool visible) && visible;
            bool hidden = StyleTarget.Uniform(shapes, x => x.StrokeVisible, out visible) && !visible;
            bool sameColor = StyleTarget.Uniform(shapes, x => x.OverrideColor?.ToArgb(), out int? color);
            // Number colors address glyphs when only text is selected.
            bool keyed = !target.AllText && !State.Typing;
            layout.Heading("Color");
            ColorCells(layout, target, true, false, keyed, target.StrokeNone, hidden, live && sameColor, color, target.StrokeColor);
            if (target.AllText)
            {
                layout.Heading("Border width");
                bool sameWidth = StyleTarget.Uniform(shapes, x => x.ThicknessMultiplier, out float width);
                for (int i = 0; i < StyleTarget.Widths.Length; i++)
                {
                    float value = StyleTarget.Widths[i]; var cell = layout.Add(layout.Share(4), 24);
                    cell.Text = StyleTarget.WidthNames[i]; cell.Tip = "Border width: " + (8 * value) + " units";
                    cell.Checked = live && sameWidth && width == value; cell.Keep = true;
                    cell.Click = () => target.StrokeWidth(value);
                }
                BuildDash(layout, target);
                BuildEdges(layout, target);
            }
            var reset = layout.Add(layout.Share(1), 24);
            reset.Text = "Reset style"; reset.Tip = "Restore the style for new shapes; keep the selection unchanged";
            reset.Click = target.ResetStyle;
        }
        private void BuildDash(FlyoutLayout layout, StyleTarget target)
        {
            var shapes=target.Shapes; float s=S;
            bool live=StyleTarget.Uniform(shapes,x=>x.StrokeVisible,out bool visible) && visible;
            layout.Heading("Line type");
            bool sameDash = StyleTarget.Uniform(shapes, x => x.LineType, out DashStyle dash);
            for (int i = 0; i < AnnotationMenuBuilder.DashNames.Length; i++)
            {
                var v = (DashStyle)i; var cell = layout.Add(layout.Share(5), 24);
                cell.Tip = AnnotationMenuBuilder.DashNames[i]; cell.Checked = live && sameDash && dash == v; cell.Keep = true;
                cell.Click = () => target.StrokeDash(v);
                cell.Draw = (g, r) => LineSample(g, r, Ink, 2 * s, v, s);
            }
        }
        private void BuildEdges(FlyoutLayout layout, StyleTarget target)
        {
            if(target.LineEdges)
            {
                layout.Heading("Edges");
                foreach(bool round in new[]{false,true})
                {
                    var cell=layout.Add(layout.Share(2),28);
                    cell.Text=round ? "Round" : "Sharp"; cell.Checked=target.Round==round; cell.Keep=true;
                    cell.Click=()=>target.SetRound(round);
                }
                layout.Heading("Arrowheads");
                float unit=S;
                foreach(var (start,end,tip) in new[]{(false,false,"No arrowheads"),(false,true,"Arrowhead at the end"),(true,false,"Arrowhead at the start"),(true,true,"Arrowheads at both ends")})
                {
                    var cell=layout.Add(layout.Share(4),28);
                    cell.Tip=tip; cell.Checked=target.Heads==(start,end); cell.Keep=true;
                    cell.Click=()=>target.SetHeads(start,end);
                    cell.Draw=(g,r)=>
                    {
                        // In logical pixels, so that the head keeps its proportions at every DPI.
                        var state=g.Save(); g.ScaleTransform(unit,unit);
                        float y=(r.Top+r.Height/2)/unit;
                        ShapeRenderer.Render(g,new LineShape(new Rhino.Geometry.Point3d(r.Left/unit+12,y,0),new Rhino.Geometry.Point3d(r.Right/unit-12,y,0))
                            { StartHead=start,EndHead=end,ThicknessMultiplier=.1875f },Ink,8);
                        g.Restore(state);
                    };
                }
                return;
            }
            float s=S;
            var clouds = target.CloudShapes;
            layout.Heading("Edges");
            bool sameCloud = StyleTarget.Uniform(clouds, x => x.CloudSize, out double cloud);
            for (int i = 0; i < StyleTarget.Clouds.Length; i++)
            {
                int index = i; double v = StyleTarget.Clouds[i];
                var cell = layout.Add(layout.Share(4), 42);
                string label = new[] { "Straight", "Cloud S", "Cloud M", "Cloud L" }[i];
                cell.Tip = index==0 ? "Straight" : "Cloud: " + StyleTarget.CloudNames[i];
                cell.Checked = sameCloud && cloud == v; cell.Keep = true;
                cell.Click = clouds.Length == 0 ? (Action)null : () => target.Cloud(v);
                cell.Draw = (g, r) =>
                {
                    // Fixed device-sized samples: canvas units would overwhelm these tiny cells.
                    var sample = new FrameShape(new Rhino.Geometry.Point3d(r.Left+10*s,r.Top+6*s,0),
                        new Rhino.Geometry.Point3d(r.Right-10*s,r.Top+6*s,0), new Rhino.Geometry.Point3d(r.Right-10*s,r.Top+17*s,0),
                        new Rhino.Geometry.Point3d(r.Left+10*s,r.Top+17*s,0)) { CloudSize = index == 0 ? 0 : (5+index*3)*s };
                    ShapeRenderer.Render(g, sample, Ink, s);
                    using (var brush = new SolidBrush(clouds.Length > 0 ? Ink : Muted))
                    using (var format = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawString(label, UiFont(FontStyle.Regular, 10), brush, new RectangleF(r.Left,r.Top+23*s,r.Width,13*s), format);
                };
            }
        }
        private void BuildFill(FlyoutLayout layout, StyleTarget target)
        {
            var shapes = target.FillShapes; float s = S;
            bool sameColor = StyleTarget.Uniform(shapes, x => x.FillColor?.ToArgb(), out int? color);
            layout.Heading("Color", Held(true));
            ColorCells(layout, target, true, true, true, () => target.FillColor(null), sameColor && !color.HasValue, sameColor, color, c => target.FillColor(c));
            layout.Heading("Opacity");
            bool sameOpacity = StyleTarget.Uniform(shapes, x => x.FillOpacity, out double opacity);
            for (int i = 0; i < StyleTarget.Opacities.Length; i++)
            {
                double v = StyleTarget.Opacities[i]; var cell = layout.Add(layout.Share(5), 22);
                cell.Text = (v * 100).ToString("0", CultureInfo.InvariantCulture) + "%"; cell.TextSize = 11;
                cell.Checked = sameOpacity && opacity == v; cell.Keep = true; cell.Click = () => target.FillOpacity(v);
            }
            layout.Heading("Hatch");
            bool sameHatch = StyleTarget.Uniform(shapes, x => x.Hatch, out HatchPattern hatch);
            for (int i = 0; i < StyleTarget.Hatches.Length; i++)
            {
                var v = StyleTarget.Hatches[i]; var cell = layout.Add(layout.Share(4), 26);
                cell.Tip = v == HatchPattern.None ? "Solid" : v.ToString(); cell.Checked = sameHatch && hatch == v; cell.Keep = true;
                cell.Click = () => target.Hatch(v);
                cell.Draw = (g, r) => HatchSample(g, r, v, s);
            }
        }
        private void BuildTextColor(FlyoutLayout layout, StyleTarget target)
        {
            bool same = StyleTarget.Uniform(target.Texts, t => t.TextColorOverride?.ToArgb(), out int? color);
            // With shapes selected as well, the number keys colour the strokes.
            bool keyed = target.AllText;
            layout.Heading("Text color", keyed ? Held(false) : null);
            ColorCells(layout, target, false, false, keyed, null, false, same, color, target.TextColor);
        }
        private static float SampleWidth(float multiplier) => Math.Min(6, Math.Max(.7f, multiplier * 1.4f));
        private static bool Light(Color color) => color.A < 60 || (color.R * 299 + color.G * 587 + color.B * 114) / 1000 > 215;
        private static void Swatch(Graphics g, RectangleF r, Color color, float s)
        {
            using (var path = Rounded(RectangleF.Inflate(r, -3 * s, -3 * s), 4 * s))
            using (var brush = new SolidBrush(color))
            using (var edge = new Pen(Color.FromArgb(Light(color) ? 110 : 50, 0, 0, 0)))
            { g.FillPath(brush, path); g.DrawPath(edge, path); }
        }
        private static void NoneSwatch(Graphics g, RectangleF r, float s)
        {
            var b = RectangleF.Inflate(r, -3 * s, -3 * s);
            using (var path = Rounded(b, 4 * s))
            using (var edge = new Pen(Color.FromArgb(110, 0, 0, 0)))
            using (var slash = new Pen(Color.FromArgb(215, 60, 60), 1.5f * s))
            {
                g.FillPath(Brushes.White, path);
                var clip = g.Save(); g.SetClip(path, CombineMode.Intersect); g.DrawLine(slash, b.Left, b.Bottom, b.Right, b.Top); g.Restore(clip);
                g.DrawPath(edge, path);
            }
        }
        private static void CustomSwatch(Graphics g, RectangleF r, float s)
        {
            var b = RectangleF.Inflate(r, -3 * s, -3 * s); float cx = b.Left + b.Width / 2, cy = b.Top + b.Height / 2;
            using (var path = Rounded(b, 4 * s))
            using (var edge = new Pen(Muted) { DashStyle = DashStyle.Dash })
            using (var plus = new Pen(Ink, 1.5f * s))
            { g.DrawPath(edge, path); g.DrawLine(plus, cx - 4 * s, cy, cx + 4 * s, cy); g.DrawLine(plus, cx, cy - 4 * s, cx, cy + 4 * s); }
        }
        private static void LineSample(Graphics g, RectangleF r, Color color, float width, DashStyle dash, float s)
        {
            float y = r.Top + r.Height / 2;
            // A near-white stroke would vanish on the panel: back it with a slightly wider grey line.
            if (Light(color)) using (var back = new Pen(Color.FromArgb(120, 0, 0, 0), width + 2 * s)) g.DrawLine(back, r.Left + 6 * s, y, r.Right - 6 * s, y);
            using (var pen = new Pen(color, width) { DashStyle = StyleValidation.SafeDash(dash) }) g.DrawLine(pen, r.Left + 6 * s, y, r.Right - 6 * s, y);
        }
        private static void FillSample(Graphics g, RectangleF box, DrawShape style, double hatchScale)
        {
            Sample.TopLeft = new Rhino.Geometry.Point3d(box.Left, box.Top, 0); Sample.TopRight = new Rhino.Geometry.Point3d(box.Right, box.Top, 0);
            Sample.BottomRight = new Rhino.Geometry.Point3d(box.Right, box.Bottom, 0); Sample.BottomLeft = new Rhino.Geometry.Point3d(box.Left, box.Bottom, 0);
            style.CopyStyleTo(Sample); Sample.StrokeVisible = false; Sample.HatchScale = hatchScale; Sample.CloudSize = 0;
            using (var path = AnnotationGeometry.Boundary(Sample)) HatchRenderer.Paint(g, Sample, path);
        }
        private static void HatchSample(Graphics g, RectangleF r, HatchPattern pattern, float s)
        {
            var box = RectangleF.Inflate(r, -4 * s, -4 * s);
            g.FillRectangle(Brushes.White, box);
            var style = new LineShape { FillColor = pattern == HatchPattern.None ? Color.FromArgb(150, 150, 150) : Ink, Hatch = pattern };
            FillSample(g, box, style, .6 * s);
            using (var edge = new Pen(Color.FromArgb(90, 0, 0, 0))) g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintPanel(e.Graphics);
            if (State == null) return;
            float fit=_fit;
            var saved=e.Graphics.Save();
            e.Graphics.TranslateTransform(0,Height*(1-fit)/2);
            e.Graphics.ScaleTransform(fit,fit);
            foreach (var item in _items) PaintItem(e.Graphics, item, fit);
            e.Graphics.Restore(saved);
        }
        internal bool Checked(Item item)
        {
            var target=State.Target;
            switch(item.Part)
            {
                case Part.Width: return StyleTarget.Uniform(target.Shapes,t=>t.ThicknessMultiplier,out float width) && width==StyleTarget.Widths[item.Index];
                case Part.Size: return StyleTarget.Uniform(target.Texts,t=>TextLayoutService.Em(t),out float size) && Math.Abs(size-StyleTarget.TextSizes[item.Index])<.01;
                case Part.Bold: return StyleTarget.Uniform(target.Texts,t=>t.Bold,out bool bold) && bold;
                case Part.Italic: return StyleTarget.Uniform(target.Texts,t=>t.Italic,out bool italic) && italic;
                case Part.Layer: return target.OnTop==true;
                case Part.Edges: return _open==item.Part || target.Round==true || target.CloudShapes.Any(s=>s.CloudSize>0);
                default: return _open==item.Part;
            }
        }
        private void PaintItem(Graphics g, Item item, float fit)
        {
            float s=S; var b=new RectangleF(item.Bounds.X/fit,5*S,item.Bounds.Width/fit,28*S); var target=State.Target;
            if(item.Part==Part.Divider)
            { using(var line=new Pen(Edge)) g.DrawLine(line,b.Left,b.Top+5*s,b.Left,b.Bottom-5*s); return; }
            bool on=Checked(item), pressed=Same(item,_pressed);
            if(on) FillRounded(g,b,4*s,AccentFill);
            else if(item.Enabled && (pressed || Same(item,_hover))) FillRounded(g,b,4*s,pressed?Down:Hot);
            Color ink=item.Part==Part.Caption ? Muted : !item.Enabled ? Faint : on ? Accent : Ink;
            using(var brush=new SolidBrush(ink))
            using(var pen=new Pen(ink,1.3f*s))
            using(var centre=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter })
            {
                float cx=b.Left+b.Width/2,cy=b.Top+b.Height/2;
                switch(item.Part)
                {
                    case Part.Caption: g.DrawString(State.Caption ?? CaptionForTarget(),UiFont(FontStyle.Regular,10),brush,b,centre); break;
                    case Part.Size: g.DrawString(StyleTarget.WidthNames[item.Index],UiFont(FontStyle.Regular,11),brush,b,centre); break;
                    case Part.Width: LineSample(g,b,ink,new[]{1.5f,2.5f,4,6}[item.Index]*s,DashStyle.Solid,s); break;
                    case Part.Bold: g.DrawString("B",UiFont(FontStyle.Bold,14),brush,b,centre); break;
                    case Part.Italic: g.DrawString("I",UiFont(FontStyle.Italic,14),brush,b,centre); break;
                    case Part.TextColor:
                        g.DrawString("A",UiFont(FontStyle.Regular,13),brush,b,centre);
                        using(var color=new SolidBrush(target.Texts[0].TextColorOverride ?? target.Basis)) g.FillRectangle(color,cx-6*s,b.Bottom-5*s,12*s,3*s);
                        break;
                    case Part.Stroke:
                    case Part.Fill:
                        bool fill=item.Part==Part.Fill;
                        var shape=(fill ? target.FillShapes : target.Shapes).FirstOrDefault(); if(shape==null) break;
                        var colorValue=fill ? shape.FillColor : shape.StrokeVisible ? shape.OverrideColor ?? target.Basis : (Color?)null;
                        var box=new RectangleF(b.Left+5*s,cy-6*s,12*s,12*s);
                        if(colorValue.HasValue) Swatch(g,RectangleF.Inflate(box,3*s,3*s),colorValue.Value,s);
                        else NoneSwatch(g,RectangleF.Inflate(box,3*s,3*s),s);
                        g.DrawLines(pen,new[]{new PointF(b.Right-9*s,cy-2*s),new PointF(b.Right-6*s,cy+1*s),new PointF(b.Right-3*s,cy-2*s)});
                        break;
                    case Part.Dash:
                        LineSample(g,b,ink,1.5f*s,target.Shapes[0].LineType,s); break;
                    case Part.Edges: ToolGlyph.Draw(g,target.LineEdges ? (target.Round==true ? 3 : 0) : 7,Centered(b,16*s,16*s),ink,1.3f*s); break;
                    case Part.Layer:
                        g.DrawRectangle(pen,cx-7*s,cy-5*s,10*s,7*s); g.DrawRectangle(pen,cx-3*s,cy-1*s,10*s,7*s); break;
                }
            }
        }
        private string CaptionForTarget() => StyleBarState.CaptionFor(State.Target,(State.Target as PenTarget)?.Owner.DrawMode ?? -1,State.Typing);
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_filtering) { Application.RemoveMessageFilter(this); _filtering = false; }
                Flyout.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
