using System;
using System.Drawing;
using System.Linq;
using GH_IO.Serialization;
using hopperdraw;
using Rhino.Geometry;
internal static class Program
{
    private static int _passed,_failed;
    internal static void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
    internal static void Test(string name,Action action) { try { action(); _passed++; Console.WriteLine("PASS: "+name); } catch(Exception ex) { _failed++; Console.WriteLine("FAIL: "+name+": "+ex); } }
    internal static string Fingerprint(DrawShape shape) => ShapeSnapshot.Fingerprint(shape);
    [STAThread] private static int Main(string[] args)
    {
        CurrentStyle.Shared = new CurrentStyle(null); // Never read or overwrite the user's GH settings in tests.
        if(args.FirstOrDefault()=="--bench") { Benchmark.Run(args.ElementAtOrDefault(1)); return 0; }
        Test("400 styled shapes round trip through XML/binary GH archives",()=>
        {
            var random=new Random(34645);
            for(int i=0;i<400;i++)
            {
                Point3d P() => new Point3d(random.NextDouble()*1000,random.NextDouble()*1000,0);
                DrawShape shape;
                switch(i%6) { case 0: shape=new LineShape(P(),P()); break; case 1: shape=new FrameShape(P(),P(),P(),P()); break;
                    case 2: shape=new PolylineShape(Enumerable.Range(0,5).Select(_=>P()).ToList(),i%2==0); break;
                    case 3: shape=new CurveShape(Enumerable.Range(0,5).Select(_=>P()).ToList(),i%2==0); break;
                    case 4: shape=new EllipseShape(P(),P()); break;
                    default: shape=new TextShape { Text="Archive "+i+"\nSecond line",Anchor=P(),Bold=i%2==0,BoxWidth=220 }; break; }
                shape.OverrideColor=Color.FromArgb(random.Next()); shape.ThicknessMultiplier=1.5f; shape.Hatch=(HatchPattern)(i%11); shape.FillColor=Color.AliceBlue;
                var obj=new NativeShapeObject(shape,Color.Black,8); var archive=new GH_Archive(); Check(archive.AppendObject(obj,"Object"),"append");
                foreach(bool binary in new[]{false,true}) { var copy=new GH_Archive(); Check(binary ? copy.Deserialize_Binary(archive.Serialize_Binary()) : copy.Deserialize_Xml(archive.Serialize_Xml()),"parse");
                    var loaded=new NativeShapeObject(); Check(copy.ExtractObject(loaded,"Object") && !loaded.IsOpaque && Fingerprint(obj.Shape)==Fingerprint(loaded.Shape),"shape data changed"); }
            }
        });
        Test("corrupt native geometry and additive metadata are retained",()=>
        {
            var obj=new NativeShapeObject(new LineShape(new Point3d(0,0,0),new Point3d(100,20,0)),Color.Black,8);
            var raw=new GH_LooseChunk("Root"); obj.Write(raw);
            var shape=(GH_IWriter)raw.FindChunk("Annotation").FindChunk("Shape").FindChunk("Shape",0);
            shape.CreateChunk("Future").SetString("Value","metadata");
            var readable=new NativeShapeObject(); Check(readable.Read(raw) && !readable.IsOpaque,"additive payload rejected");
            var edit=ShapeSnapshot.Clone(readable.Shape); edit.Move(20,30); readable.ReplaceShape(edit);
            var saved=new GH_LooseChunk("Root"); readable.Write(saved);
            Check(saved.FindChunk("Annotation").FindChunk("Shape").FindChunk("Shape",0).FindChunk("Future").GetString("Value")=="metadata","metadata lost by edit");
            shape.RemoveItem("X"); var opaque=new NativeShapeObject(); Check(opaque.Read(raw) && opaque.IsOpaque,"corrupt native lost");
            var again=new GH_LooseChunk("Root"); opaque.Write(again);
            Check(ShapeSerializer.Capture(raw.FindChunk("Annotation")).Serialize_Xml()==ShapeSerializer.Capture(again.FindChunk("Annotation")).Serialize_Xml(),"corrupt subtree changed");
        });
        CloudToolTests.Run(); DockTests.Run(); CurrentStyleTests.Run(); NativeShapeTests.Run(); LegacyImportTests.Run(); EllipseTests.Run(); GuardrailTests.Run(); ComponentGateTests.Run(); ComponentOutputTests.Run(); PaletteTests.Run(); TextHandleTests.Run(); EntryMenuTests.Run(); HatchRenderTests.Run(); AnnotationLayerTests.Run();
        Console.WriteLine($"Serialization/model: {_passed} passed, {_failed} failed."); return _failed==0 ? 0 : 1;
    }
}
