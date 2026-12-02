using System.Collections.Generic;
using System.Linq;

namespace hopperdraw
{
    /// <summary>A document-order snapshot; computing it never mutates annotations or GH state.</summary>
    internal sealed class AnnotationStatistics
    {
        internal int Count { get; private set; }
        internal IReadOnlyList<string> Shapes { get; private set; }
        internal IReadOnlyList<string> Text { get; private set; }
        internal IReadOnlyList<string> Layers { get; private set; }

        internal bool SameOutputs(AnnotationStatistics other) => other != null &&
            Count == other.Count && Shapes.SequenceEqual(other.Shapes) &&
            Text.SequenceEqual(other.Text) && Layers.SequenceEqual(other.Layers);

        internal static AnnotationStatistics Compute(IEnumerable<NativeShapeObject> annotations)
        {
            var names = new[] { "Rectangle", "Ellipse", "Line", "Polyline", "Curve", "Text", "Unreadable" };
            var counts = new int[names.Length];
            var text = new List<string>();
            int count = 0, onTop = 0, behind = 0;
            foreach (var annotation in annotations)
            {
                count++;
                int kind;
                if (annotation.IsOpaque) kind = 6;
                else
                {
                    // Pen/freehand and clicked curves share CurveShape, including on disk.
                    switch (annotation.Shape)
                    {
                        case FrameShape _: kind = 0; break;
                        case EllipseShape _: kind = 1; break;
                        case LineShape _: kind = 2; break;
                        case PolylineShape _: kind = 3; break;
                        case CurveShape _: kind = 4; break;
                        case TextShape value: kind = 5; text.Add(value.Text); break;
                        default: kind = 6; break;
                    }
                    if (annotation.OnTop) onTop++; else behind++;
                }
                counts[kind]++;
            }
            return new AnnotationStatistics
            {
                Count = count,
                Shapes = names.Select((name, i) => counts[i] == 0 ? null : name + ": " + counts[i]).Where(s => s != null).ToArray(),
                Text = text.ToArray(),
                // Opaque payloads have no trustworthy layer. Count only readable annotations.
                Layers = new[] { "Behind wires: " + behind, "On top: " + onTop }
            };
        }
    }
}
