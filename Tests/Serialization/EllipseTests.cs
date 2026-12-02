using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using GH_IO.Serialization;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Undo.Actions;
using hopperdraw;
using Rhino.Geometry;
using Point = System.Drawing.Point;

internal static class EllipseTests
{
    private static Point3d P(double x,double y) => new Point3d(x,y,0);
    private static EllipseShape Ellipse() => new EllipseShape(P(20,20),P(220,120));
    internal static void Run()
    {
        Program.Test("Ellipse strip/menu order, eighth lock cell and shared cursor glyph work through production controls",()=>
        {
            using (var canvas=new GH_Canvas { Size=new Size(900,500) })
            {
                var controller=CanvasAnnotationController.Attach(canvas); var session=controller.Session;
                var strip=canvas.Controls.OfType<AnnotationToolStrip>().Single(); strip.Sync();
                Program.Check(strip.Width==(int)Math.Ceiling(280*strip.S),"strip did not grow to eight cells");
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                void Click(int index)
                {
                    var e=new MouseEventArgs(MouseButtons.Left,1,(int)((20+index*34)*strip.S),(int)(20*strip.S),0);
                    typeof(AnnotationToolStrip).GetMethod("OnMouseDown",flags).Invoke(strip,new object[]{e});
                    typeof(AnnotationToolStrip).GetMethod("OnMouseUp",flags).Invoke(strip,new object[]{e});
                }
                Click(2); Program.Check(session.DrawMode==6,"third strip cell did not select ellipse");
                Click(6); Program.Check(session.DrawMode==5,"text cell was mistaken for lock");
                Click(7); Program.Check(session.Locked && session.DrawMode==5,"eighth cell did not lock");
                using (var menu=new ContextMenuStrip())
                {
                    AnnotationMenuBuilder.Drawing(menu.Items,session);
                    var tools=((ToolStripMenuItem)menu.Items[0]).DropDownItems.OfType<ToolStripMenuItem>().ToArray();
                    Program.Check(tools[0].Name=="Rectangle" && tools[1].Name=="Ellipse" && tools[1].ShortcutKeyDisplayString=="O","menu order/shortcut wrong");
                    tools[1].PerformClick(); Program.Check(session.DrawMode==6,"menu ellipse did not activate");
                }
                using (var bitmap=new Bitmap(strip.Width,strip.Height)) strip.DrawToBitmap(bitmap,new Rectangle(Point.Empty,strip.Size));
                int cursors=DrawingCursorCache.LiveHandles;
                using (var cache=new DrawingCursorCache()) Program.Check(cache.Get(6,96).Handle!=IntPtr.Zero,"ellipse cursor badge failed");
                Program.Check(DrawingCursorCache.LiveHandles==cursors,"ellipse cursor leaked");
                controller.Dispose();
            }
        });

        Program.Test("Ellipse draft shares rectangle drag/click behavior; Shift circles preview and completion in every quadrant",()=>
        {
            foreach (int x in new[]{-100,100})
            foreach (int y in new[]{-40,40})
            foreach (bool shift in new[]{false,true})
            {
                var draft=new AnnotationDraft();
                Program.Check(draft.Down(6,P(0,0),Point.Empty,1,false,1)==null,"press completed a shape");
                var preview=draft.Preview(6,P(x,y),shift) as EllipseShape;
                var shape=draft.Up(6,P(x,y),new Point(x,y),shift,new Size(6,6)) as EllipseShape;
                Program.Check(shape!=null && preview!=null && !draft.Active,"ellipse drag failed");
                Program.Check(shape.TopLeft==preview.TopLeft && shape.BottomRight==preview.BottomRight,"preview/release differ");
                Program.Check(shape.LayoutBounds.Width==100 && shape.LayoutBounds.Height==(shift ? 100 : 40),"Shift did not make a circle");
            }
            foreach (int mode in new[]{2,6})
            {
                var draft=new AnnotationDraft(); draft.Down(mode,P(0,0),Point.Empty,1,false,1);
                Program.Check(draft.Up(mode,P(1,1),new Point(1,1),false,new Size(6,6))==null && draft.Provisional,"jittered click did not remain provisional");
                var shape=draft.Down(mode,P(100,40),new Point(100,40),1,true,1);
                Program.Check(shape!=null && !draft.Active && shape.LayoutBounds.Size==new SizeF(100,100),"second Shift click did not finish a square/circle");
                draft.Down(mode,P(0,0),Point.Empty,1,false,1); draft.Cancel();
                Program.Check(draft.Preview(mode,P(50,50),false)==null,"cancel retained preview");
            }
            var enter=new AnnotationDraft(); enter.Down(6,P(0,0),Point.Empty,1,false,1);
            Program.Check(enter.Finish(6,false)==null,"single point finished an ellipse");
        });

        Program.Test("Ellipse corner edits stay axis-aligned, hold the opposite corner and Shift preserves aspect",()=>
        {
            var before=Ellipse(); var original=Program.Fingerprint(before);
            for (int handle=0;handle<4;handle++)
            {
                var opposite=before.GetPoints()[(handle+2)%4];
                var moved=(EllipseShape)AnnotationInteraction.Edit(before,handle,P(-70,180),false);
                Program.Check(moved.GetPoints().Contains(opposite) && moved.GetPoints().Contains(new PointF(-70,180)),"resize lost fixed/dragged corner");
                var constrained=AnnotationInteraction.Edit(before,handle,P(-70,180),true);
                Program.Check(Math.Abs(constrained.LayoutBounds.Width/constrained.LayoutBounds.Height-2)<.0001,"Shift resize lost aspect ratio");
            }
            Program.Check(Program.Fingerprint(before)==original,"edit mutated original");
            var precise=new EllipseShape(P(20.123456789,20.987654321),P(220.123456789,120.987654321));
            var edited=(EllipseShape)AnnotationInteraction.Edit(precise,0,P(0,0),false);
            Program.Check(edited.BottomRight==precise.BottomRight,"opposite corner lost double precision");
            var native=new NativeShapeObject(before,Color.Black,8); native.Attributes.Selected=true;
            var attrs=(NativeShapeAttributes)native.Attributes;
            for (int i=0;i<4;i++) Program.Check(attrs.HandleAt(before.GetPoints()[i])==-1 && NativeShapeAttributes.FindHandle(native.Shape,before.GetPoints()[i],1)==i,"corner handle absent");
        });

        Program.Test("Ellipse native picking, window/crossing selection and stroke bounds use the curved boundary",()=>
        {
            var ellipse=Ellipse(); ellipse.FillColor=Color.LightBlue; ellipse.ThicknessMultiplier=1.5f;
            var native=new NativeShapeObject(ellipse,Color.Black,8); var attrs=(NativeShapeAttributes)native.Attributes;
            foreach (bool onTop in new[]{false,true})
            {
                native.OnTop=onTop;
                Program.Check(attrs.IsPickRegion(new PointF(120,70))==onTop,"interior layer pick differs from rectangle");
                Program.Check(attrs.IsPickRegion(new PointF(120,20)),"ellipse outline not picked");
                Program.Check(!attrs.IsPickRegion(new PointF(20,20)),"bounding-box corner mistaken for ellipse outline");
                Program.Check(attrs.IsPickRegion(new RectangleF(110,60,20,20),GH_PickBox.Crossing)==onTop,"interior crossing layer gate failed");
                Program.Check(!attrs.IsPickRegion(new RectangleF(14,14,12,12),GH_PickBox.Crossing),"crossing picked empty box corner");
                Program.Check(attrs.IsPickRegion(new RectangleF(10,10,220,120),GH_PickBox.Window),"window missed ellipse and stroke");
                Program.Check(!attrs.IsPickRegion(new RectangleF(20,20,200,100),GH_PickBox.Window),"window ignored stroke width");
                Program.Check(attrs.Bounds==new RectangleF(14,14,212,112),"ellipse bounds omit stroke");
            }
            // Prime the shared geometry cache, then mutate the model in place.
            Program.Check(AnnotationGeometry.Hit(ellipse,new PointF(120,20),0,8),"outline cache not primed");
            ellipse.Move(300,0);
            Program.Check(!AnnotationGeometry.Hit(ellipse,new PointF(120,20),0,8) && AnnotationGeometry.Hit(ellipse,new PointF(420,20),0,8),"move left stale cached geometry");
            ellipse.MovePoint(2,P(720,220));
            Program.Check(AnnotationGeometry.Hit(ellipse,new PointF(520,20),0,8),"resize left stale cached geometry");
        });

        Program.Test("Ellipse render supports fill, hatch, stroke styles and revision clouds on its curved path",()=>
        {
            var ellipse=Ellipse(); ellipse.FillColor=Color.LightBlue; ellipse.OverrideColor=Color.DarkBlue;
            ellipse.ThicknessMultiplier=1.5f; ellipse.LineType=DashStyle.Dash;
            using (var bitmap=new Bitmap(260,160))
            using (var g=Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White); ShapeRenderer.Render(g,ellipse,Color.Black,8);
                Program.Check(bitmap.GetPixel(120,70).ToArgb()==Color.LightBlue.ToArgb(),"solid ellipse fill absent");
                Program.Check(bitmap.GetPixel(20,20).ToArgb()==Color.White.ToArgb(),"fill painted bounding box corner");
                Program.Check(Enumerable.Range(20,30).Any(x=>bitmap.GetPixel(x,70).ToArgb()==Color.DarkBlue.ToArgb()),"styled stroke absent");
                ellipse.StrokeVisible=false; ellipse.Hatch=HatchPattern.Grid; ellipse.HatchBackground=Color.LightYellow;
                g.Clear(Color.White); ShapeRenderer.Render(g,ellipse,Color.Black,8);
                Program.Check(Enumerable.Range(80,80).SelectMany(x=>Enumerable.Range(50,40).Select(y=>bitmap.GetPixel(x,y).ToArgb())).Distinct().Count()>1,"hatch did not render");
                Program.Check(bitmap.GetPixel(20,20).ToArgb()==Color.White.ToArgb(),"hatch escaped ellipse boundary");
            }
            Program.Check(ellipse.SupportsFill && ellipse.SupportsCloud,"closed ellipse capabilities absent");
            using (var plain=AnnotationGeometry.Boundary(ellipse,false))
            {
                ellipse.CloudSize=20;
                using (var cloud=AnnotationGeometry.Boundary(ellipse))
                {
                    Program.Check(cloud.PointCount>plain.PointCount && (cloud.PathTypes.Last()&128)!=0,"cloud did not decorate/close ellipse");
                    Program.Check(cloud.GetBounds().Width>plain.GetBounds().Width && cloud.IsVisible(120,70),"cloud is inward or loses interior");
                }
            }
            // Zero-width/height ellipses behave as line-like outlines and never have fill.
            foreach (var degenerate in new[]{new EllipseShape(P(20,20),P(20,120)),new EllipseShape(P(20,20),P(220,20))})
            {
                degenerate.FillColor=Color.Red; degenerate.CloudSize=20;
                using (var path=AnnotationGeometry.Boundary(degenerate)) Program.Check(path.PointCount>0 && !degenerate.VisibleFill,"degenerate ellipse throws or has fill");
            }
        });

        Program.Test("Ellipse format 2 preserves full styles and additive metadata; unknown/corrupt kinds remain opaque",()=>
        {
            var ellipse=new EllipseShape(P(20.123456789,20.987654321),P(220.123456789,120.987654321))
            {
                OverrideColor=Color.Purple,ThicknessMultiplier=2,LineType=DashStyle.DashDot,StrokeVisible=false,
                FillColor=Color.LightBlue,FillOpacity=.5,Hatch=HatchPattern.CrossHatch,HatchScale=2.5,
                HatchBackground=Color.LightYellow,CloudSize=15
            };
            ellipse.Extensions=new GH_LooseChunk("Extensions"); ellipse.Extensions.CreateChunk("Future").SetString("Note","ellipse metadata");
            var native=new NativeShapeObject(ellipse,Color.Black,8,true);
            foreach (bool binary in new[]{false,true})
            {
                var archive=new GH_Archive(); Program.Check(archive.AppendObject(native,"Native"),"write failed");
                var parsed=new GH_Archive(); Program.Check(binary ? parsed.Deserialize_Binary(archive.Serialize_Binary()) : parsed.Deserialize_Xml(archive.Serialize_Xml()),"parse failed");
                var copy=new NativeShapeObject(); Program.Check(parsed.ExtractObject(copy,"Native") && !copy.IsOpaque && copy.Shape is EllipseShape && copy.OnTop,"ellipse type/layer lost");
                Program.Check(Program.Fingerprint(copy.Shape)==Program.Fingerprint(native.Shape),"ellipse geometry/styles/metadata changed");
            }
            foreach (int kind in new[]{6,7,999})
            {
                var raw=new GH_LooseChunk("Root"); native.Write(raw);
                var shape=(GH_IWriter)raw.FindChunk("Annotation").FindChunk("Shape").FindChunk("Shape",0);
                shape.RemoveItem("Kind"); shape.SetInt32("Kind",kind);
                if (kind==6) { shape.RemoveItem("X"); shape.SetDoubleArray("X",new[]{1.0,2.0,3.0}); shape.RemoveItem("Y"); shape.SetDoubleArray("Y",new[]{1.0,2.0,3.0}); }
                var copy=new NativeShapeObject(); Program.Check(copy.Read(raw) && copy.IsOpaque,"corrupt ellipse/unknown kind not opaque");
                var saved=new GH_LooseChunk("Root"); copy.Write(saved);
                Program.Check(ShapeSerializer.Capture(raw.FindChunk("Annotation")).Serialize_Xml()==ShapeSerializer.Capture(saved.FindChunk("Annotation")).Serialize_Xml(),"opaque data changed");
            }
        });

        Program.Test("Ellipse native pivot undo/redo preserves double precision geometry",()=>
        {
            var native=new NativeShapeObject(new EllipseShape(P(20.123456789,20.987654321),P(220.123456789,120.987654321)),Color.Black,8);
            var before=Program.Fingerprint(native.Shape); var pivot=native.Attributes.Pivot; var action=new GH_PivotAction(native);
            var swap=typeof(GH_PivotAction).GetMethod("Object_Undo",BindingFlags.Instance|BindingFlags.NonPublic);
            native.Attributes.Pivot=new PointF(pivot.X+37.25f,pivot.Y-16.5f); native.Attributes.ExpireLayout(); native.Attributes.PerformLayout();
            var after=Program.Fingerprint(native.Shape); Program.Check(after!=before,"pivot did not translate ellipse");
            for (int i=0;i<20;i++)
            {
                swap.Invoke(action,new object[]{null,native}); Program.Check(Program.Fingerprint(native.Shape)==before,"undo drifted");
                swap.Invoke(action,new object[]{null,native}); Program.Check(Program.Fingerprint(native.Shape)==after,"redo drifted");
            }
        });
    }
}
