using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace hopperdraw
{
    /// <summary>The v1 envelope is legacy-only; leaf records share the native shape reader.</summary>
    internal sealed class LegacyPayload
    {
        internal Color Color { get; private set; }
        internal float Width { get; private set; }
        internal IReadOnlyList<DrawShape> Shapes { get; private set; }

        internal static LegacyPayload Read(GH_IReader payload)
        {
            if (payload == null) throw new FormatException("Missing HopperDraw annotation payload.");
            int version = -1;
            if (!payload.TryGetInt32("FormatVersion", ref version) || version != 1)
                throw new FormatException("Unsupported HopperDraw format " + version + ".");
            int color = Color.Black.ToArgb(), order = 1;
            double width = 8;
            bool visible = true;
            if (payload.ItemExists("Color") && !payload.TryGetInt32("Color", ref color) ||
                payload.ItemExists("Thickness") && !payload.TryGetDouble("Thickness", ref width) ||
                payload.ItemExists("DrawOrder") && !payload.TryGetInt32("DrawOrder", ref order) ||
                payload.ItemExists("Visible") && !payload.TryGetBoolean("Visible", ref visible) ||
                !StyleValidation.ValidWidth(width) || order < 0 || order > 1)
                throw new FormatException("Invalid legacy component style.");

            // V1 groups were pure containers, with no inherited style. Flatten depth-first,
            // retaining their leaf paint order; native GH group membership is planned below.
            var records = new List<GH_IReader>();
            var ids = new HashSet<Guid>();
            int total = 0;
            Flatten(payload, "Shapes", records, ids, 0, ref total);
            var normalized = new GH_LooseChunk("LegacyLeaves");
            var list = normalized.CreateChunk("Shapes");
            list.SetInt32("Count", records.Count);
            for (int i = 0; i < records.Count; i++)
                ShapeSerializer.CopyChunk(records[i], list.CreateChunk("Shape", i));
            var shapes = ShapeSerializer.ReadShapeList(normalized, "Shapes", out var diagnostics);
            if (diagnostics.Count != 0 || shapes.Any(s => s is OpaqueShape || s.LoadDiagnostics.Count != 0))
                throw new FormatException("Unreadable legacy shape or style. " + string.Join(" ", diagnostics));
            return new LegacyPayload { Color = Color.FromArgb(color), Width = (float)width, Shapes = shapes };
        }

        private static void Flatten(GH_IReader parent, string name, List<GH_IReader> leaves,
            HashSet<Guid> ids, int depth, ref int total)
        {
            var list = parent.FindChunk(name);
            int count = -1;
            if (depth > ShapeSerializer.MaxDepth || list == null || !list.TryGetInt32("Count", ref count) ||
                count < 0 || count > ShapeSerializer.MaxShapes - total ||
                ((GH_Chunk)list).Chunks.Count(c => string.Equals(c.Name, "Shape", StringComparison.OrdinalIgnoreCase)) != count)
                throw new FormatException("Invalid legacy shape list or count/depth budget exceeded.");
            total += count;
            for (int i = 0; i < count; i++)
            {
                var record = list.FindChunk("Shape", i);
                int kind = -1;
                Guid id = Guid.Empty;
                if (record == null || !record.TryGetInt32("Kind", ref kind) || kind < 0 || kind > 5 ||
                    !record.TryGetGuid("Id", ref id) || id == Guid.Empty || !ids.Add(id))
                    throw new FormatException("Invalid legacy shape kind or identity.");
                if (kind == 4) Flatten(record, "Children", leaves, ids, depth + 1, ref total);
                else leaves.Add(record);
            }
        }
    }

    /// <summary>Planning is independent of GH_Document (and can run without Rhino).</summary>
    internal sealed class LegacyImportPlan
    {
        internal IReadOnlyList<NativeShapeObject> Objects { get; }
        internal IReadOnlyList<GH_Group> Groups { get; }
        internal Guid LegacyId { get; }

        internal LegacyImportPlan(LegacyPayload payload, Guid legacyId, IEnumerable<GH_Group> groups)
        {
            LegacyId = legacyId;
            // Conversion is data-only: GH can lay out the objects when it next displays them.
            Objects = payload.Shapes.Select(s => new NativeShapeObject(ShapeSnapshot.Clone(s), payload.Color, payload.Width, deferLayout: true)).ToArray();
            Groups = groups.Where(g => g.ObjectIDs.Contains(legacyId)).ToArray();
        }

        internal void ApplyGroups()
        {
            foreach (var group in Groups)
            {
                foreach (var annotation in Objects) group.AddObject(annotation.InstanceGuid);
                group.RemoveObject(LegacyId);
                group.ExpireCaches();
            }
        }

        internal void Apply(GH_Document document, LegacyHopperDrawComponent legacy)
        {
            // Keep the shim (and its original archive) until every native object was added.
            // Roll back new objects and membership if any mutation fails.
            try
            {
                foreach (var annotation in Objects)
                    if (!document.AddObject(annotation, false)) throw new InvalidOperationException("Could not add annotation.");
                ApplyGroups();
                if (!document.RemoveObject(legacy, false)) throw new InvalidOperationException("Could not remove legacy component.");
                document.IsModified = true;
            }
            catch
            {
                foreach (var group in Groups)
                {
                    foreach (var annotation in Objects) group.RemoveObject(annotation.InstanceGuid);
                    group.AddObject(LegacyId);
                    group.ExpireCaches();
                }
                foreach (var annotation in Objects)
                    if (document.Objects.Contains(annotation)) document.RemoveObject(annotation, false);
                throw;
            }
        }
    }
}
