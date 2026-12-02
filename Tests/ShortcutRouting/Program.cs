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

    // Keep real GH input/preprocessing; painting needs the native Rhino runtime.
    private sealed class DrawingCanvas : Grasshopper.GUI.Canvas.GH_Canvas
    {
        protected override void OnPaint(PaintEventArgs e) { }
        internal void BeginFileDrag() => OnDragEnter(new DragEventArgs(new DataObject(),0,0,0,DragDropEffects.Copy,DragDropEffects.None));
        internal void EndFileDrag() => OnDragLeave(EventArgs.Empty);
    }
    private static Control _routingCanvas;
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
                if ((_routingCanvas ?? canvas).Focused && e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z)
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
                    Run("production controller gate owns hooks, DD, rapid Escape, style keys and focus", () =>
                    {
                        using (var drawing = new DrawingCanvas { Size = new Size(200,150) })
                        {
                            bool enabled = false;
                            form.Controls.Add(drawing); drawing.BringToFront();
                            _routingCanvas = drawing;
                            drawing.KeyPress += (s, args) => _characters++;
                            var controller = CanvasAnnotationController.Attach(drawing, () => enabled);
                            var session = controller.Session;
                            try
                            {
                                drawing.Focus(); Check(drawing.Focused, "GH canvas cannot focus");
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0, "gate-off hook/filter installed");
                                foreach (var key in new[]{Keys.R,Keys.O,Keys.L,Keys.C,Keys.P,Keys.T,Keys.V,Keys.D,Keys.D}) Tap(drawing,key);
                                Check(!session.Activation.Open && _forwarded==9,"ungated letters or D intercepted");
                                enabled=true; controller.RefreshGate();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==1,"gate-on hook/filter missing or duplicated");
                                controller.RefreshGate(); Check(CanvasDrawingShortcut.RegistrationCount(drawing)==1,"refresh duplicated registration");
                                _forwarded=_characters=0;
                                Tap(drawing,Keys.R); Check(_forwarded==1 && !session.HasTool,"closed strip intercepted tool letter");
                                _forwarded=_characters=0;
                                Down(drawing,Keys.D); Down(drawing,Keys.D,true); Up(drawing,Keys.D); Application.DoEvents();
                                Check(!session.Activation.Open && _forwarded==0,"bare/held D leaked or opened strip");
                                Tap(drawing,Keys.D); Check(session.Activation.Open && session.DrawMode==2,"DD did not start Rectangle");
                                Down(drawing,Keys.R); Down(drawing,Keys.R,true); Up(drawing,Keys.R); Application.DoEvents();
                                Check(session.Locked && _forwarded==0 && _characters==0,"tool repeat/leak");
                                Tap(drawing,Keys.R); Check(!session.Locked,"fresh press did not unlock");
                                foreach(var key in new[]{Keys.O,Keys.L,Keys.C,Keys.P,Keys.T,Keys.V}) Tap(drawing,key);
                                Check(session.DrawMode==-1,"tools did not route");
                                Tap(drawing,Keys.Escape); Check(!session.Activation.Open,"Escape in Select did not close strip");
                                Tap(drawing,Keys.D); Tap(drawing,Keys.D); Check(session.DrawMode==5,"DD forgot last tool");
                                // Two fresh HWND presses with no delay must leave Text then close the strip.
                                // Queue the Rhino delivery of this same press before HWND dispatch.
                                typeof(CanvasAnnotationController).GetMethod("RhinoEscape",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                                    .Invoke(controller,new object[]{null,EventArgs.Empty});
                                HostKey(drawing,Keys.Escape); HostKey(drawing,Keys.Escape,up:true); Application.DoEvents();
                                Check(session.DrawMode==-1 && session.Activation.Open,"first Escape did not select");
                                HostKey(drawing,Keys.Escape); HostKey(drawing,Keys.Escape,up:true);
                                Check(!session.Activation.Open,"rapid second Escape was swallowed");
                                Tap(drawing,Keys.D); Tap(drawing,Keys.D);
                                Tap(drawing,Keys.D1); Check(session.TextPen.TextColorOverride.HasValue,"production style key did not run");
                                drawing.BeginFileDrag(); _forwarded=0;
                                Tap(drawing,Keys.C); Tap(drawing,Keys.D); Tap(drawing,Keys.D);
                                Check(session.DrawMode==5 && _forwarded==3,"file drag keys intercepted"); drawing.EndFileDrag();
                                text.Focus(); Tap(text,Keys.O); Check(session.DrawMode==5,"text focus changed tool"); drawing.Focus();
                                // Missed notification: key must reach GH while the hook remains attached
                                // until the deferred refresh, even on the direct HWND path.
                                enabled=false; _forwarded=0;
                                HostKey(drawing,Keys.D);
                                Check(_forwarded==1 && CanvasDrawingShortcut.RegistrationCount(drawing)==1,"stale gate swallowed key or detached within WndProc");
                                HostKey(drawing,Keys.D,up:true); Application.DoEvents();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0 && !session.Activation.Open,"gate-off hook/filter or strip retained");
                                _forwarded=0; Tap(drawing,Keys.R); Tap(drawing,Keys.D);
                                Check(_forwarded==2,"disabled gate intercepted letters/D");
                            }
                            finally
                            {
                                controller.Dispose();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0,"dispose retained hook/filter");
                                _routingCanvas=null; form.Controls.Remove(drawing); canvas.Focus();
                            }
                        }
                    });
                    using (var a = CanvasDrawingShortcut.Register(canvas))
                    using (var b = CanvasDrawingShortcut.Register(canvas))
                    {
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
