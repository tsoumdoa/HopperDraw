using System.Linq;
namespace hopperdraw
{
    public enum HatchPattern { None = 0, Diagonal = 1, CrossHatch = 2, Concrete = 3, Earth = 4, Insulation = 5, Brick = 6, Grid = 7, Dots = 8, Horizontal = 9, Vertical = 10 }
    internal enum SmoothingLevel { Low, Medium, High }
    internal sealed class DrawingTool
    {
        internal readonly string Name, Hint; internal readonly int Index; internal readonly char Key;
        private DrawingTool(string name, int index, string hint, char key) { Name=name; Index=index; Hint=hint; Key=key; }
        internal static readonly DrawingTool[] All = {
            new DrawingTool("Rectangle",2,"Drag to draw · Shift squares · Esc steps back",'R'),
            new DrawingTool("Ellipse",6,"Drag to draw · Shift makes a circle · Esc steps back",'O'),
            new DrawingTool("Cloud",7,"Drag a cloud box · Shift squares · Esc steps back",'C'),
            new DrawingTool("Arrow",8,"Drag an arrow or click vertices · Shift snaps · Esc steps back",'A'),
            new DrawingTool("Line",0,"Drag a segment or click vertices · Shift snaps · Esc steps back",'L'),
            new DrawingTool("Pen",4,"Drag to draw · Release finishes · Esc steps back",'P'),
            new DrawingTool("Text",5,"Click or drag a text box · Esc returns to Select",'T') };
        internal static DrawingTool Get(int index) => All.FirstOrDefault(t=>t.Index==index) ?? All[0];
        // Arrow is Line with a head on it: the same gestures and edges, except that it never closes on its start.
        internal static bool LineLike(int mode) => mode == 0 || mode == 8;
        internal static bool Valid(int mode) => mode == -1 || All.Any(t=>t.Index==mode);
    }
}
