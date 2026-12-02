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
            new DrawingTool("Rectangle",2,"Drag to draw · Shift squares · Esc cancels",'R'),
            new DrawingTool("Ellipse",6,"Drag to draw · Shift makes a circle · Esc cancels",'O'),
            new DrawingTool("Line",0,"Drag a segment or click vertices · Enter finishes · Shift snaps",'L'),
            new DrawingTool("Curve",3,"Click vertices · Enter or double-click finishes · Esc cancels",'C'),
            new DrawingTool("Pen",4,"Drag to draw · Release finishes · Esc cancels",'P'),
            new DrawingTool("Text",5,"Click or drag a text box · Ctrl+Enter commits · Esc cancels",'T') };
        internal static int Maximum => All.Max(t=>t.Index);
        internal static DrawingTool Get(int index) => All.FirstOrDefault(t=>t.Index==index) ?? All[0];
        internal static bool Valid(int mode) => mode == -1 || All.Any(t=>t.Index==mode);
    }
}
