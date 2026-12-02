These small GH_Archive XML fixtures contain the original format-1 `HopperDraw`
payload and GH's standard component/parameter metadata. `generate.ps1` exports
the **complete** `744baf6` tree using `git archive` into a temporary folder outside
the repository. It compiles every old production C# file unchanged and instantiates
the real `HopperDraw` component to write the entire archive, including component
metadata, parameter values, the envelope and all shapes. No current production
model, shim or writer is compiled into the generator. Unsupported/malformed/missing
fixtures are damaged only after the old component has written a valid archive.

Run `pwsh -NoProfile -File Tests/Serialization/Fixtures/generate.ps1` from a
checkout with that commit available. Instance GUIDs in GH metadata change when
regenerated; leaf GUIDs and source-wire GUID are fixed. `SourceShapes()` in
`LegacyImportTests.cs` supplies only deterministic fixture inputs, compiled against
the old model in the generator and the current model in reader assertions.

Successful conversion drops unknown legacy envelope fields, list extensions and
`ChildrenExtensions`; unsuccessful imports preserve the original archive intact.

- `v1-all-shapes.xml`: line, frame, closed polyline, closed curve, open sampled
  freehand, multiline Unicode text plus text without a colour override; every v1 style field, mixed color overrides,
  nondefault base color/width, DrawOrder=Above and Visible=false. Includes all
  seven parameters with nondefault persistent values and an input source GUID.
- `v1-nested-groups.xml`: the same leaves nested in two v1 pure containers.
- `v1-malformed.xml`: missing frame X coordinates; additive envelope/nested data.
- `unsupported-version.xml`: format 77 with additive envelope/nested data.
- `missing-payload.xml`: GH component metadata without a HopperDraw chunk.

Tests exercise the production shim, shared shape reader and import/group plan.
Document mutation and idle lifecycle require Rhino; headless skips are explicit.
