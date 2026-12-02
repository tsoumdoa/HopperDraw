using System;
using GH_IO.Serialization;
namespace hopperdraw
{
    internal static class ShapeSnapshot
    {
        internal static DrawShape Clone(DrawShape shape)
        {
            DrawShape result = shape is OpaqueShape opaque ? new OpaqueShape(opaque.Payload, opaque.Diagnostic) : shape.Clone();
            result.Extensions = shape.Extensions == null ? null : ShapeSerializer.Capture(shape.Extensions);
            result.LoadDiagnostics.Clear(); result.LoadDiagnostics.AddRange(shape.LoadDiagnostics);
            result.Id = shape.Id; result.PersistentId = shape.PersistentId; shape.CopyStyleTo(result);
            return result;
        }
        internal static string Fingerprint(DrawShape shape)
        {
            var chunk = new GH_LooseChunk("Shape"); ShapeSerializer.WriteShape(chunk, shape); return chunk.Serialize_Xml();
        }
        internal static bool Same(DrawShape a, DrawShape b) => Fingerprint(a) == Fingerprint(b);
    }
}
