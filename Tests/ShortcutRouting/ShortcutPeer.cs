using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The part of HopperGroup's and HopperFormat's canvas hook that HopperDraw can affect.
// Message names and numbers are written out again on purpose: released peers have them
// compiled in, so a change on HopperDraw's side has to fail here.
internal sealed class ShortcutPeer : NativeWindow, IDisposable
{
    internal const int KeyDown = 0x100, KeyUp = 0x101, SystemKeyDown = 0x104, SystemKeyUp = 0x105, ClaimedKeyDown = 0x10100;
    internal static readonly int DrawingActive = RegisterWindowMessage("Hopper.Grasshopper.CanvasShortcut.DrawingActive.v1");
    internal static readonly int KeyObserved = RegisterWindowMessage("Hopper.Grasshopper.CanvasShortcut.KeyObserved.v1");
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private readonly Control _canvas;
    private readonly Keys _key;
    internal readonly bool AsksDrawing;
    internal bool Armed;            // the first tap of FF/GG; no timeout, so a stale tap always shows
    internal bool Pending;          // GG waiting for a destination click
    internal int Runs;

    // asksDrawing: Group 0.2.17 and later. Without: Group up to 0.2.16 and Format up to 0.1.5.
    internal ShortcutPeer(Control canvas, Keys key, bool asksDrawing)
    {
        _canvas = canvas; _key = key; AsksDrawing = asksDrawing;
        canvas.PreviewKeyDown += Preview;
        canvas.HandleCreated += Created; canvas.HandleDestroyed += Destroyed;
        if (canvas.IsHandleCreated) AssignHandle(canvas.Handle);
    }
    public void Dispose()
    {
        _canvas.PreviewKeyDown -= Preview;
        _canvas.HandleCreated -= Created; _canvas.HandleDestroyed -= Destroyed;
        if (Handle != IntPtr.Zero) ReleaseHandle();
    }
    internal static bool Drawing(Control canvas) => SendMessage(canvas.Handle, DrawingActive, IntPtr.Zero, IntPtr.Zero) == new IntPtr(1);

    private void Created(object sender, EventArgs e) => AssignHandle(_canvas.Handle);
    private void Destroyed(object sender, EventArgs e) { Armed = false; ReleaseHandle(); }
    private void Preview(object sender, PreviewKeyDownEventArgs e) =>
        SendMessage(Handle, KeyObserved, new IntPtr((int)e.KeyCode), new IntPtr(e.Modifiers == Keys.None ? KeyDown : SystemKeyDown));

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x8) Armed = false; // WM_KILLFOCUS
        if (message.Msg == KeyObserved)
        {
            int kind = message.LParam.ToInt32();
            if (kind == ClaimedKeyDown && AsksDrawing) Pending = false; // Group before 0.2.17 only drops the tap
            if ((Keys)message.WParam.ToInt32() != _key || kind != KeyDown && kind != KeyUp) Armed = false;
        }
        else if (message.Msg == KeyDown || message.Msg == KeyUp || message.Msg == SystemKeyDown || message.Msg == SystemKeyUp)
        {
            SendMessage(Handle, KeyObserved, message.WParam, new IntPtr(message.Msg));
            if (message.Msg == KeyDown && (Keys)message.WParam.ToInt32() == _key && _canvas.Focused
                && Control.ModifierKeys == Keys.None && !(AsksDrawing && Drawing(_canvas)))
            {
                bool repeat = (message.LParam.ToInt64() & (1L << 30)) != 0;
                if (!repeat && Armed) { Armed = false; Runs++; }
                else if (!repeat) Armed = true;
                message.Result = IntPtr.Zero;
                return;
            }
        }
        base.WndProc(ref message);
    }
}
