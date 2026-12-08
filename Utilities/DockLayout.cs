using System;
using System.Drawing;

namespace hopperdraw
{
    // Shared device-pixel layout. Reserve the tools slot even when only styles are visible.
    internal sealed class DockLayout
    {
        internal const float Width = 388, StyleHeight = 38, ToolsHeight = 42, Inset = 12;
        internal readonly Rectangle Style, Tools;
        internal DockLayout(Size canvas, float scale)
        {
            int width = Math.Min(canvas.Width, (int)Math.Ceiling(Width * scale));
            int x = Math.Max(0, (canvas.Width - width) / 2);
            int toolsHeight = (int)Math.Ceiling(ToolsHeight * scale), styleHeight = (int)Math.Ceiling(StyleHeight * scale);
            int top = Math.Max(0, canvas.Height - (int)(Inset * scale) - toolsHeight - styleHeight);
            Style = new Rectangle(x, top, width, Math.Min(styleHeight, Math.Max(0, canvas.Height - top)));
            Tools = new Rectangle(x, Style.Bottom, width, Math.Min(toolsHeight, Math.Max(0, canvas.Height - Style.Bottom)));
        }
        // Centre a fixed set of cells, with uniform compression on narrow canvases.
        internal static RectangleF ToolCell(int index, int count, float width, float scale)
        {
            float unit=Math.Min(scale,width/(count*38+24)),step=38*unit;
            float left=(width-(count*38+24)*unit)/2;
            int gaps=(index>0?1:0)+(index>3?1:0)+(index>5?1:0)+(index>6?1:0);
            return new RectangleF(left+index*step+gaps*6*unit+unit,4*scale,Math.Max(0,step-2*unit),34*scale);
        }
        internal static RectangleF LockDot(RectangleF cell, float scale)
        {
            float fit = Math.Min(1, cell.Width / (32 * scale));
            return new RectangleF(cell.Left + 2 * scale * fit, cell.Top + 2 * scale * fit, 4 * scale * fit, 4 * scale * fit);
        }
    }
}
