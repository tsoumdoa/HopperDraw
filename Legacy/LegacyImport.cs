using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Undo;
using Grasshopper.Kernel.Undo.Actions;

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
        internal HopperDrawComponent Enabler { get; }
        private IEnumerable<IGH_DocumentObject> AddedObjects => Objects.Cast<IGH_DocumentObject>().Concat(
            Enabler == null ? Array.Empty<IGH_DocumentObject>() : new IGH_DocumentObject[] { Enabler });

        internal LegacyImportPlan(LegacyPayload payload, Guid legacyId, IEnumerable<GH_Group> groups,
            bool hasEnabler = false, PointF pivot = default)
        {
            LegacyId = legacyId;
            if (!hasEnabler)
            {
                Enabler = new HopperDrawComponent(); Enabler.SuppressAutomaticEntry();
                Enabler.CreateAttributes(); Enabler.Attributes.Pivot = pivot;
            }
            // Successful conversion retains known leaf styles, but drops unknown envelope,
            // list and ChildrenExtensions fields; failed imports preserve the whole archive.
            Objects = payload.Shapes.Select(s =>
            {
                var annotation = new NativeShapeObject(ShapeSnapshot.Clone(s), payload.Color, payload.Width);
                var shape = ShapeSnapshot.Clone(annotation.Shape);
                shape.PersistentId = annotation.InstanceGuid;
                annotation.ReplaceShape(shape, false);
                return annotation;
            }).ToArray();
            Groups = groups.Where(g => g.ObjectIDs.Contains(legacyId)).ToArray();
        }

        internal void ApplyGroups()
        {
            foreach (var group in Groups)
            {
                foreach (var annotation in AddedObjects) group.AddObject(annotation.InstanceGuid);
                group.RemoveObject(LegacyId);
                group.ExpireCaches();
            }
        }

        internal void Apply(GH_Document document, LegacyHopperDrawComponent legacy)
        {
            var record = new GH_UndoRecord("HopperDraw: Convert legacy annotations");
            record.AddAction(new GH_RemoveObjectAction(legacy));
            foreach (var annotation in AddedObjects) record.AddAction(new GH_AddObjectAction(annotation));
            foreach (var group in Groups) record.AddAction(new GH_GenericObjectAction(group));
            // Keep the shim (and its original archive) until every native object was added.
            // Roll back new objects and membership if any mutation fails. The undo record is pushed last,
            // after every step that can throw (including ModifiedChanged handlers), so a rollback never
            // leaves a record pointing at objects that are no longer there.
            int legacyIndex = document.Objects.IndexOf(legacy);
            try
            {
                foreach (var annotation in AddedObjects)
                    if (!document.AddObject(annotation, false)) throw new InvalidOperationException("Could not add annotation.");
                ApplyGroups();
                if (!document.RemoveObject(legacy, false)) throw new InvalidOperationException("Could not remove legacy component.");
                document.IsModified = true;
            }
            catch
            {
                if (!document.Objects.Contains(legacy))
                {
                    // Restore the original draw order.
                    if (legacyIndex >= 0 && legacyIndex <= document.ObjectCount) document.AddObject(legacy, false, legacyIndex);
                    else document.AddObject(legacy, false);
                }
                foreach (var group in Groups)
                {
                    foreach (var annotation in AddedObjects) group.RemoveObject(annotation.InstanceGuid);
                    group.AddObject(LegacyId);
                    group.ExpireCaches();
                }
                foreach (var annotation in AddedObjects)
                    if (document.Objects.Contains(annotation)) document.RemoveObject(annotation, false);
                throw;
            }
            LegacyConversionHistory.Record(document, LegacyId, document.UndoUtil.RecordEvent(record));
        }
    }

    // GH reconstructs fresh objects for undo/redo. Identify the pending conversion by
    // document-object GUID so a restored/pasted shim waits for its existing redo record.
    // This guard is only undo history, never saved: reopening an undone conversion can
    // safely import again because undo removed all its native annotations first.
    internal static class LegacyConversionHistory
    {
        private static readonly ConditionalWeakTable<GH_Document, Dictionary<Guid, Guid>> Records =
            new ConditionalWeakTable<GH_Document, Dictionary<Guid, Guid>>();

        internal static void Record(GH_Document document, Guid legacyId, Guid recordId) =>
            Records.GetOrCreateValue(document)[legacyId] = recordId;

        internal static bool HasPendingRedo(GH_Document document, Guid legacyId) =>
            Records.TryGetValue(document, out var records) && records.TryGetValue(legacyId, out var recordId) &&
            document.UndoServer.RedoGuids.Contains(recordId);
    }
}
