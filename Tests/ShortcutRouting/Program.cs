using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using hopperdraw;

// A real WinForms message loop deliberately emulates GH's form-level forwarding.
// PostMessage, not direct event callbacks, exercises preprocessing, TranslateMessage,
// NativeWindow dispatch, and KeyPreview in their production order. No Rhino needed.
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint key, uint mapType);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private sealed class Canvas : Control
    {
        internal Canvas()
        {
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick | ControlStyles.Selectable, true);
            TabStop = true;
        }
        protected override bool IsInputKey(Keys keyData) { return true; }
    }

    // GH_Canvas uses Control's default dialog-key classification (unlike Canvas above).
    private sealed class HostCanvas : Control
    {
        internal HostCanvas() { SetStyle(ControlStyles.Selectable, true); TabStop = true; }
    }

    private static void HostKey(Control canvas, Keys key, bool up = false, bool repeat = false)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16);
        if (repeat || up) flags |= 1L << 30;
        if (up) flags |= 1L << 31;
        var message = Message.Create(canvas.Handle, up ? 0x101 : 0x100, new IntPtr((int)key), new IntPtr(flags));
        // Rhino's native message pump can preprocess without Application's IMessageFilters.
        if (canvas.PreProcessControlMessage(ref message) != PreProcessControlState.MessageProcessed)
            SendMessage(message.HWnd, message.Msg, message.WParam, message.LParam);
    }

    private static int _failures;
    private static int _forwarded, _characters;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Down(Control canvas, Keys key, bool repeat = false)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16);
        if (repeat) flags |= 1L << 30;
        Check(PostMessage(canvas.Handle, 0x100, new IntPtr((int)key), new IntPtr(flags)), "PostMessage down failed");
    }

    private static void Up(Control canvas, Keys key)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16) | (3L << 30);
        Check(PostMessage(canvas.Handle, 0x101, new IntPtr((int)key), new IntPtr(flags)), "PostMessage up failed");
    }

    private static void Tap(Control canvas, Keys key) { Down(canvas, key); Up(canvas, key); Application.DoEvents(); }

    private static void Run(string name, Action action, CanvasDrawingShortcut.Registration registration = null)
    {
        _forwarded = _characters = 0;
        try { action(); Console.WriteLine("PASS: " + name); }
        catch (Exception error) { _failures++; Console.WriteLine("FAIL: " + name + ": " + error.Message); }
        Application.DoEvents();
    }

    [STAThread]
    private static int Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using (var form = new Form { KeyPreview = true, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) })
        using (var canvas = new Canvas { Size = new Size(200, 150) })
        using (var text = new TextBox { Location = new Point(0, 160) })
        {
            form.Controls.Add(canvas); form.Controls.Add(text);
            form.KeyDown += (sender, e) =>
            {
                if (canvas.Focused && e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z)
                {
                    _forwarded++;
                    e.Handled = true; // GH's editor forwards letters before the canvas sees them.
                }
            };
            canvas.KeyPress += (sender, e) => { _characters++; };
            form.Shown += (sender, e) => form.BeginInvoke(new Action(() =>
            {
                try
                {
                    canvas.Focus();
                    Check(canvas.Focused, "Canvas could not acquire keyboard focus");
                    Run("native host preprocessing lets Escape cancel then exit drawing", () =>
                    {
                        using (var host = new HostCanvas { Size = new Size(100, 100) })
                        using (var cancel = new Button { Text = "Cancel" })
                        {
                            form.Controls.Add(host); form.Controls.Add(cancel); form.CancelButton = cancel;
                            int native = 0, layers = 0;
                            cancel.Click += (s, args) => native++;
                            using (var registration = CanvasDrawingShortcut.Register(host))
                            {
                                registration.Command = key => { if (key != Keys.Escape || layers == 2) return false; layers++; return true; };
                                host.Focus(); Check(host.Focused, "Host canvas cannot focus");
                                using (var menu = new ContextMenuStrip())
                                {
                                    menu.Items.Add("Tool"); AnnotationMenuKeys.Configure(menu);
                                    menu.Show(host, new Point(10, 10)); Application.DoEvents();
                                    HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                    Check(layers == 0, "Menu Escape cancelled drawing");
                                    menu.Close();
                                }
                                host.Focus(); native = 0;
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, repeat: true); HostKey(host, Keys.Escape, up: true);
                                Check(layers == 1 && native == 0, "Escape never reached draft cancellation or consumed two layers");
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                Check(layers == 2 && native == 0, "Second Escape could not exit drawing");
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                Check(native == 1, "Idle Escape did not return to native dialog handling");
                            }
                            form.CancelButton = null;
                            form.Controls.Remove(host); form.Controls.Remove(cancel);
                        }
                        canvas.Focus();
                    });
                    using (var a = CanvasDrawingShortcut.Register(canvas))
                    using (var b = CanvasDrawingShortcut.Register(canvas))
                    {
                        Run("component gate and DD route fresh tools, Escape, text focus and file drag", () =>
                        {
                            using(var host=new Grasshopper.GUI.Canvas.GH_Canvas())
                            {
                                var controller=CanvasAnnotationController.Attach(host); var session=controller.Session;
                                int calls=0; bool dragging=false, enabled=false;
                                var enabler=new HopperDrawComponent();
                                bool Gate()=>enabled && DrawingGate.Enabled(new[]{enabler});
                                a.Command=key=>
                                {
                                    if (!ToolShortcut.Allowed(MouseButtons.None,canvas.Focused,false,false,dragging)) { session.Activation.ResetGesture(); return false; }
                                    if (key==Keys.Escape && session.DrawMode<0) return session.Activation.EscapeSelect();
                                    return session.Activation.Route(key,Gate(),Environment.TickCount,SystemInformation.DoubleClickTime,
                                        mode=> { calls++; session.ToolKey(mode); },mode=> { calls++; session.SetTool(mode); });
                                };
                                foreach(var key in new[]{Keys.R,Keys.O,Keys.L,Keys.C,Keys.P,Keys.T,Keys.V,Keys.D,Keys.D}) Tap(canvas,key);
                                Check(calls==0 && _forwarded==9,"ungated tool letters or D were intercepted");
                                enabled=true; _forwarded=0;
                                Tap(canvas,Keys.R); Check(calls==0 && _forwarded==1,"closed strip intercepted tool letters");
                                _forwarded=_characters=0;
                                Down(canvas,Keys.D); Down(canvas,Keys.D,true); Up(canvas,Keys.D); Application.DoEvents();
                                Check(!session.Activation.Open && calls==0,"held D opened strip");
                                Tap(canvas,Keys.D); Check(session.Activation.Open && session.DrawMode==2 && calls==1,"DD did not start Rectangle");
                                Down(canvas,Keys.R); Application.DoEvents();
                                SendMessage(canvas.Handle,0x215,IntPtr.Zero,IntPtr.Zero);
                                Down(canvas,Keys.R,true); Up(canvas,Keys.R); Application.DoEvents();
                                Check(session.DrawMode==2 && session.Locked && calls==2 && _forwarded==0 && _characters==0,"tool key repeated or leaked");
                                Tap(canvas,Keys.R); Check(!session.Locked && calls==3,"fresh second key did not unlock");
                                foreach(var key in new[]{Keys.O,Keys.L,Keys.C,Keys.P,Keys.T,Keys.V}) Tap(canvas,key);
                                Check(session.DrawMode==-1 && calls==9,"tools did not route");
                                Tap(canvas,Keys.Escape); Check(!session.Activation.Open,"Escape in Select did not close strip");
                                Tap(canvas,Keys.D); Tap(canvas,Keys.D); Check(session.DrawMode==5,"DD forgot last tool");
                                session.SetTool(-1); Tap(canvas,Keys.Escape); Check(!session.Activation.Open,"Select button then Escape did not close strip");
                                Tap(canvas,Keys.D); Tap(canvas,Keys.D);
                                int before=calls;
                                dragging=true; Tap(canvas,Keys.C); Tap(canvas,Keys.D); Tap(canvas,Keys.D);
                                Check(calls==before && _forwarded==3,"file drag keys were intercepted"); dragging=false;
                                text.Focus(); Tap(text,Keys.O); Check(calls==before,"text control stole a tool key"); canvas.Focus();
                                enabler.Locked=true; Tap(canvas,Keys.R); Tap(canvas,Keys.D); Tap(canvas,Keys.D);
                                Check(calls==before && !session.Activation.Open,"disabled enabler admitted drawing");
                                foreach(var allowed in new[]{
                                    ToolShortcut.Allowed(MouseButtons.Left,true,false,false,false),
                                    ToolShortcut.Allowed(MouseButtons.None,false,false,false,false),
                                    ToolShortcut.Allowed(MouseButtons.None,true,true,false,false),
                                    ToolShortcut.Allowed(MouseButtons.None,true,false,true,false)}) Check(!allowed,"guard admitted native input");
                                controller.Dispose(); a.Command=null;
                            }
                        }, a);
                        Run("inline editor bypasses hostile KeyPreview and menus while letters and editing stay native", () =>
                        {
                            int previews = 0, native = 0, commands = 0;
                            using (var editor = new TextEditorControl { Location = new Point(0, 40), Size = new Size(190, 80) })
                            using (var menu = new MenuStrip())
                            {
                                foreach (var shortcut in new[]{Keys.Delete,Keys.Control|Keys.A,Keys.Control|Keys.Z,
                                    Keys.Control|Keys.C,Keys.Control|Keys.V,Keys.Control|Keys.X,Keys.Control|Keys.T})
                                {
                                    var item = new ToolStripMenuItem("Native " + shortcut)
                                    {
                                        ShortcutKeys = shortcut
                                    };
                                    item.Click += (s, args) => native++;
                                    menu.Items.Add(item);
                                }
                                form.Controls.Add(menu); form.MainMenuStrip = menu; form.Controls.Add(editor); editor.BringToFront();
                                KeyEventHandler hostile = (s, args) => { if (editor.Focused) { previews++; args.Handled = true; } };
                                form.KeyDown += hostile;
                                a.Command = key => { commands++; return true; };
                                var state = new byte[256]; GetKeyboardState(state);
                                try
                                {
                                    editor.Focus(); Check(editor.Focused, "editor cannot focus");
                                    foreach (var key in new[] { Keys.T, Keys.D, Keys.D, Keys.L }) Tap(editor, key);
                                    Check(editor.Text == "tddl" && previews == 0 && native == 0 &&
                                         commands == 0, "editor letters reached parent/menu/commands: " + editor.Text);
                                    var modified = (byte[])state.Clone(); modified[(int)Keys.ControlKey] = 0x80; SetKeyboardState(modified);
                                    Tap(editor, Keys.A); Check(editor.SelectionLength == 4, "Ctrl+A not native");
                                    SetKeyboardState(state); Tap(editor, Keys.Delete); Check(editor.Text == "", "Delete not native");
                                    SetKeyboardState(modified); Tap(editor, Keys.Z); SetKeyboardState(state);
                                    Check(editor.Text == "tddl" && previews == 0 && native == 0, "local undo routed to parent");
                                    editor.SelectionStart = editor.TextLength;
                                    editor.SelectionLength = 0;
                                    Tap(editor, Keys.Back);
                                    Check(editor.Text == "tdd", "Backspace not native");
                                    Tap(editor, Keys.Enter); Tap(editor, Keys.T); Check(editor.Text.Replace("\r\n", "\n") == "tdd\nt", "Enter not newline");
                                }
                                finally
                                {
                                    SetKeyboardState(state);
                                    a.Command = null;
                                    form.KeyDown -= hostile;
                                    form.MainMenuStrip = null;
                                    form.Controls.Remove(menu);
                                    form.Controls.Remove(editor);
                                    canvas.Focus();
                                }
                            }
                        }, a);
                    }
                    Run("text Escape commits once after flyout dismissal and retains the buffer",()=>
                    {
                        using(var editor=new TextEditorControl { Text="Keep my edit",Size=new Size(200,80) })
                        {
                            int commits=0; bool flyout=true;
                            editor.Dismiss=()=> { bool wasOpen=flyout; flyout=false; return wasOpen; };
                            editor.EscapeCommit=()=> { commits++; Check(editor.Text=="Keep my edit","Escape changed buffer"); };
                            form.Controls.Add(editor); editor.Focus();
                            Tap(editor,Keys.Escape); Check(commits==0,"flyout dismissal committed text");
                            Down(editor,Keys.Escape); Down(editor,Keys.Escape,true); Up(editor,Keys.Escape); Application.DoEvents();
                            Check(commits==1,"Escape did not commit exactly once");
                            form.Controls.Remove(editor); canvas.Focus();
                        }
                    });
                    Run("last owner removal restores form preview", () =>
                    {
                        Tap(canvas, Keys.D); Check(_forwarded == 1, "Hook remained after removal");
                    });
                }
                catch (Exception error) { _failures++; Console.WriteLine("FAIL: harness: " + error); }
                finally { form.Close(); }
            }));
            Application.Run(form);
        }
        return Finish();
    }
    private static int Finish()
    {
        Console.WriteLine(_failures + " failure(s)");
        return _failures == 0 ? 0 : 1;
    }
}
