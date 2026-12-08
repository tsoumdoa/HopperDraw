using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace hopperdraw
{
    internal sealed class PaletteEntry
    {
        internal readonly Color Ink, Tint;
        internal readonly string Name;
        internal readonly int? Key;
        internal string TintName => Name + " tint";

        internal PaletteEntry(string name, int ink, int tint, int? key = null)
        {
            Name = name; Ink = Color.FromArgb(unchecked((int)0xFF000000) | ink);
            Tint = Color.FromArgb(unchecked((int)0xFF000000) | tint); Key = key;
        }
    }

    // One ordered palette for the menus, flyouts and shortcuts. Stored/default colours are never rewritten.
    internal static class AnnotationPalette
    {
        internal static readonly IReadOnlyList<PaletteEntry> Entries = Array.AsReadOnly(new[]
        {
            new PaletteEntry("Black",   0x111111, 0xFFFFFF, 1),
            new PaletteEntry("Red",     0xE5171F, 0xFFC9C9, 2),
            new PaletteEntry("Magenta", 0xD800C0, 0xFFC4F4, 3),
            new PaletteEntry("Blue",    0x0B5FFF, 0xC4DAFF, 4),
            new PaletteEntry("Green",   0x00912E, 0xBDEFC8, 5),
            new PaletteEntry("Orange",  0xF26B00, 0xFFD9B0, 6),
            new PaletteEntry("Yellow",  0xFFD400, 0xFFF3A3, 7),
            new PaletteEntry("Cyan",    0x00A0C6, 0xB8ECF7, 8),
            new PaletteEntry("Purple",  0x7B3FF2, 0xDDD0FF, 9),
            new PaletteEntry("Grey",    0x6B7280, 0xE6E8EB),
            new PaletteEntry("White",   0xFFFFFF, 0xF5F5F5)
        });

        // 0 is the black alias for ink; Shift+0 is handled separately as no fill.
        internal static PaletteEntry ForKey(int key) => Entries.FirstOrDefault(e => e.Key == (key == 0 ? 1 : key));
        internal static bool Contains(Color color) => Entries.Any(e => e.Ink.ToArgb() == color.ToArgb() || e.Tint.ToArgb() == color.ToArgb());
    }
}
