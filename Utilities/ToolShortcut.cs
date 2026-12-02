using System;
using System.Linq;
using System.Windows.Forms;
namespace hopperdraw
{
    internal static class ToolShortcut
    {
        internal static bool Allowed(MouseButtons buttons, bool focused, bool menu, bool interaction, bool externalDrag) =>
            buttons==MouseButtons.None && focused && !menu && !interaction && !externalDrag;

        internal static bool Route(Keys data, Action<int> change)
        {
            if((data & Keys.Modifiers)!=Keys.None) return false;
            if(data==Keys.V) { change(-1); return true; }
            var tool=DrawingTool.All.FirstOrDefault(t=>(Keys)t.Key==data);
            if(tool==null) return false;
            change(tool.Index); return true;
        }
    }
}
