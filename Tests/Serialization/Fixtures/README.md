These small GH_Archive XML fixtures contain the original format-1 `HopperDraw`
payload and GH's standard component/parameter metadata. `generate.ps1` compiles
the actual `ShapeSerializer.cs` and `DrawShapeGroup.cs` from commit `744baf6` in a
temporary project outside the repository. Only the serializer's class name is
changed to avoid a collision with production format 2. The current hidden shim
provides GH base metadata, the seven original parameter types and persistent
data; the old serializer writes every shape chunk. No production v2 writer is
used to generate shape records.

Run `pwsh -NoProfile -File Tests/Serialization/Fixtures/generate.ps1` from a
checkout with that commit available. Instance GUIDs in GH metadata change when
regenerated; leaf GUIDs and source-wire GUID are fixed. `SourceShapes()` in
`LegacyImportTests.cs` defines the deterministic geometry/styles used by the old
writer and by fingerprint assertions against the production reader.

- `v1-all-shapes.xml`: line, frame, closed polyline, closed curve, open sampled
  freehand, multiline Unicode text; every v1 style field, mixed color overrides,
  nondefault base color/width, DrawOrder=Above and Visible=false. Includes all
  seven parameters with nondefault persistent values and an input source GUID.
- `v1-nested-groups.xml`: the same leaves nested in two v1 pure containers.
- `v1-malformed.xml`: missing frame X coordinates; additive envelope/nested data.
- `unsupported-version.xml`: format 77 with additive envelope/nested data.
- `missing-payload.xml`: GH component metadata without a HopperDraw chunk.

Tests exercise the production shim, shared shape reader and import/group plan.
Document mutation and idle lifecycle require Rhino; headless skips are explicit.
