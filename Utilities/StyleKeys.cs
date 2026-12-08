using System;
using System.Windows.Forms;

namespace hopperdraw
{
    internal enum StyleKeyRow { Number, Bold, Italic, Smaller, Larger }

    // One style shortcut. Fill: Shift was held, which addresses the fill instead of the stroke or the text.
    internal struct StyleKey
    {
        internal StyleKeyRow Row;
        internal int Index;
        internal bool Fill;
        internal StyleKey(StyleKeyRow row, int index = 0, bool fill = false) { Row = row; Index = index; Fill = fill; }
    }

    // Canvas: number colors, Shift for fill. While typing: Ctrl+number and formatting chords.
    internal static class StyleKeys
    {
        internal const int Colors = 9;

        internal static bool Match(Keys data, bool typing, out StyleKey key)
        {
            key = default(StyleKey);
            Keys code = data & Keys.KeyCode, mods = data & Keys.Modifiers;
            // Exactly Ctrl while typing, nothing on the canvas. AltGr arrives as Ctrl+Alt and types characters
            // on many layouts, so it is never a shortcut.
            if ((mods & ~Keys.Shift) != (typing ? Keys.Control : Keys.None)) return false;
            bool shift = (mods & Keys.Shift) != 0;
            if (code >= Keys.D0 && code <= Keys.D0 + Colors) { key = new StyleKey(StyleKeyRow.Number, code - Keys.D0, shift); return true; }
            if (typing)
            {
                switch (code)
                {
                    case Keys.B: if (shift) return false; key = new StyleKey(StyleKeyRow.Bold); return true;
                    case Keys.I: if (shift) return false; key = new StyleKey(StyleKeyRow.Italic); return true;
                    // With or without Shift: the keys are "<" and ">" either way.
                    case Keys.Oemcomma: key = new StyleKey(StyleKeyRow.Smaller); return true;
                    case Keys.OemPeriod: key = new StyleKey(StyleKeyRow.Larger); return true;
                    default: return false;
                }
            }
            return false;
        }
        internal static readonly string Digits = "1–" + Colors;
        // How a chord is written in tooltips: "3" on the canvas, "Ctrl+3" while typing; with Shift for the fill.
        internal static string Label(string key, bool typing, bool fill = false) => (typing ? "Ctrl+" : "") + (fill ? "Shift+" : "") + key;
    }
}
