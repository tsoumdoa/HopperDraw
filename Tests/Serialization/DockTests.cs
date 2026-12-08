using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using hopperdraw;

internal static class DockTests
{
    internal static void Run()
    {
        Program.Test("dock: DPI, narrow canvases and fixed tools row across geometry/text/style-only states", () =>
        {
            foreach (int dpi in new[] {96,144,192,240})
            foreach (int width in new[] {1200,420,240})
            using(var host=new Control { Size=new Size(width,800) })
            using(var bar=new StyleBar())
            {
                typeof(Control).GetField("deviceDpi",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar,dpi);
                var layout=new DockLayout(host.Size,dpi/96f);
                Program.Check(layout.Style.Left>=0 && layout.Style.Right<=width && layout.Tools.Bottom<=800,"dock outside canvas");
                Program.Check(layout.Style.Bottom==layout.Tools.Top && layout.Style.Width==layout.Tools.Width,"rows disconnected");
                Program.Check(layout.Style.Width==Math.Min(width,(int)(388*dpi/96f)),"fixed width lost");
                bar.Attach(host); var handle=bar.Handle;
                typeof(Control).GetField("deviceDpi",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(bar,dpi);
                foreach (bool tools in new[]{false,true})
                foreach(DrawShape shape in new DrawShape[]{new FrameShape(),new LineShape(),new TextShape()})
                {
                    var target=new SelectionTarget(new[]{new NativeShapeObject(shape,Color.Black,8)},new CurrentStyle(null));
                    bar.Present(new StyleBarState{Target=target,ToolsOpen=tools,Caption=StyleBarState.CaptionFor(target,-1)});
                    Program.Check(bar.Visible && bar.Bounds==new DockLayout(host.Size,bar.S).Style,"style state moved dock: " + dpi + " / " + width + " / " + bar.Bounds + " expected " + layout.Style + " visible " + bar.Visible);
                    Program.Check(bar.Items.All(i=>i.Bounds.Left>=0 && i.Bounds.Right<=bar.Width+.01 && i.Bounds.Bottom<=bar.Height),"clipped control");
                    if(shape is LineShape) Program.Check(!bar.Items.Single(i=>i.Part==StyleBar.Part.Fill).Enabled,"open shape fill enabled");
                    for(int i=0;i<8;i++) Program.Check(DockLayout.ToolCell(i,8,layout.Tools.Width,dpi/96f).Right<=layout.Tools.Width+.01,"tool clipped");
                }
            }
        });
        Program.Test("dock: text chips map preset plus multiplier and preserve formatting",()=>
        {
            var text=new TextShape{Bold=true,Italic=true};
            var obj=new NativeShapeObject(text,Color.Black,8); var current=new CurrentStyle(null);
            var target=new SelectionTarget(new[]{obj},current);
            using(var host=new Control{Size=new Size(800,600)}) using(var bar=new StyleBar())
            {
                bar.Attach(host); bar.Source=()=>new StyleBarState{Target=target}; bar.Sync();
                for(int i=0;i<4;i++)
                {
                    bar.Activate(bar.Items.Single(c=>c.Part==StyleBar.Part.Size && c.Index==i));
                    var actual=(TextShape)obj.Shape;
                    Program.Check(TextLayoutService.Em(actual)==StyleTarget.TextSizes[i] && actual.Bold && actual.Italic,"wrong text chip mapping");
                    Program.Check(TextLayoutService.Em(current.TextSample())==StyleTarget.TextSizes[i],"size not remembered");
                    Program.Check(bar.Items.Count(c=>c.Part==StyleBar.Part.Size && bar.Checked(c))==1,"wrong text chip check");
                }
                target.Size(1.25); bar.Sync();
                Program.Check(!bar.Items.Any(c=>c.Part==StyleBar.Part.Size && bar.Checked(c)),"intermediate size checked");
                Program.Check(StyleBarState.CaptionFor(target,-1)=="Text","text caption");
            }
        });
        Program.Test("dock: current style remains shown in Select and captions describe target",()=>
        {
            using(var canvas=new Grasshopper.GUI.Canvas.GH_Canvas{Size=new Size(800,600)})
            {
                var controller=CanvasAnnotationController.Attach(canvas,()=>true);
                try
                {
                    var session=controller.Session;
                    session.Activation.Route(Keys.D,true,1,500,session.SetTool);
                    session.Activation.Route(Keys.D,true,2,500,session.SetTool);
                    session.SetTool(-1); controller.SyncBar();
                    Program.Check(controller.Bar.State.Caption=="Next shape" && controller.Bar.Visible,"Select hid current style");
                    session.SetTool(0);controller.SyncBar();Program.Check(controller.Bar.State.Caption=="Next line","line caption");
                    session.SetTool(5);controller.SyncBar();Program.Check(controller.Bar.State.Caption=="Next text","next text caption");
                    var target=new SelectionTarget(new[]{new NativeShapeObject(new FrameShape(),Color.Black,8),new NativeShapeObject(new LineShape(),Color.Black,8)},session.CurrentStyle);
                    Program.Check(StyleBarState.CaptionFor(target,-1)=="2 shapes","mixed caption");
                }
                finally {controller.Dispose();}
            }
        });
    }
}
