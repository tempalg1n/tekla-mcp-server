# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.10.0] - 2026-12-30

Feature and reliability release combining the `v0.9.2` fixes
([#58](https://github.com/tempalg1n/tekla-mcp-server/issues/58),
[#59](https://github.com/tempalg1n/tekla-mcp-server/issues/59),
[#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54),
[#56](https://github.com/tempalg1n/tekla-mcp-server/issues/56),
[#47](https://github.com/tempalg1n/tekla-mcp-server/issues/47),
[#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §11,
[#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §2/§3) with the end-to-end 3D and GA
drawing upgrades from [#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60), first-class
bolts & welds ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §2,
[#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §5), IFC4 export & wireframe export
([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §3/§6), compact tool-description
mode ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §5), reinforcement / КЖ
([#51](https://github.com/tempalg1n/tekla-mcp-server/issues/51)), GA view filter attributes
([#29](https://github.com/tempalg1n/tekla-mcp-server/issues/29)), component/reference/ID/base-point
tools ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §§1/3/4/8), multi-instance &
changed-channel reconnect ([#20](https://github.com/tempalg1n/tekla-mcp-server/issues/20),
[#53](https://github.com/tempalg1n/tekla-mcp-server/issues/53)), session/concurrency tracking
([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §4), Organizer read-only XML interop
([#24](https://github.com/tempalg1n/tekla-mcp-server/issues/24) Stage 1), IFC reference converter
([#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54)), and bundled field-proven Agent
Skills (`skills/`). **150 tools** in total (66 read-only, 84 writers, 59 for drawings).

### Added

- **First-class bolts and welds** ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60) B1,
  [#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §2,
  [#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §5):
  `tekla_list_fasteners` (scoped by `partGuids`/`useSelection`), `tekla_create_bolt_group` /
  `tekla_modify_bolt_group` (`BoltArray` with `bolt=false` holes-only, oversized/slotted holes,
  `rotateSlots`, and full `boltDistX`/`boltDistY` clear-before-add replacement), and
  `tekla_create_weld` / `tekla_modify_weld` (`shopWeld`, types/sizes/lengths/pitches, `aroundWeld`,
  `position`, `placement`, fresh read-back).
- **Reinforcement / КЖ** ([#51](https://github.com/tempalg1n/tekla-mcp-server/issues/51)):
  `tekla_list_rebars`, `tekla_rebar_schedule` (aggregated by grade, diameter, optional class/name),
  `tekla_create_rebar_group`, `tekla_create_rebar_mesh` (defaults empty `catalogName` to `"CUSTOM"`,
  computes `Length`/`Width` for `rectangular`, sets hooks & `OnPlaneOffsets`), and
  `tekla_modify_rebars`. `MapRebar` falls back to `LENGTH * NUMBER` when `LENGTH_TOTAL` is absent
  and `WEIGHT` when `WEIGHT_TOTAL` is unavailable.
- **GA view filter attributes (`.vi`, `.vi.filter`, `.vi.npfilter`)**
  ([#29](https://github.com/tempalg1n/tekla-mcp-server/issues/29)):
  `tekla_get_view_attributes` and `tekla_save_view_attributes` using byte-transparent CP1251 +
  embedded raw UTF-8 XML preservation, `TITLE_OBJECT_GROUP` rule codec (`Enabled == "1"`, nested-paren
  warning), and session-cache overwrite refusal suggesting a `_v2` name.
- **Components, reference models, IDs & base points**
  ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §§1/3/4/8,
  [#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54)):
  `object_group` (`AddInputObjects`) input kind in `tekla_create_component`,
  `tekla_get_component`, `tekla_modify_component`, `tekla_list_reference_models` (2021-safe
  reflection), `tekla_resolve_ids`, `tekla_list_base_points` (2021-safe `IsLocked` reflection),
  `ReferenceGeometryInfo.GeometryStatus`, base-point lookup in `TryFillFromIfcFile`, and
  `tekla_convert_reference_objects` (bulk IFC → native part converter with right-handed
  `rotationOffset` computation).
- **Multi-instance, readiness & concurrency tracking**
  ([#20](https://github.com/tempalg1n/tekla-mcp-server/issues/20),
  [#53](https://github.com/tempalg1n/tekla-mcp-server/issues/53),
  [#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §4):
  `RemotingChannelNames.TryFindSingleChangedModelChannel` + safe single-pipe recovery in
  `TeklaRemotingChannel.TryReconnect`; `tekla_list_instances` and `tekla_select_instance`
  (2021–2023 named pipes; honest refusal on 2024+ `Trimble.Remoting`); `apiConnected`,
  `modelReady`, `sessionLabel` (`TEKLA_MCP_SESSION_LABEL`), and `activeOperations` (excluding
  `tekla_get_connection_info` itself) in `tekla_get_connection_info`; `MCP_ORIGIN` session labels;
  and immediate busy rejection on overlapping writes in `ToolErrorFilter`.
- **Organizer read-only XML interop & wireframe export**
  ([#24](https://github.com/tempalg1n/tekla-mcp-server/issues/24) Stage 1,
  [#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §6):
  `tekla_read_organizer_template` (`.propertytemplate`), `tekla_read_organizer_category`
  (`.category`), `tekla_analyze_organizer_scope` (`source='model-api-via-template'` + `.db1`
  fingerprint), and `tekla_export_wireframe` (spatial-hash node merge to JSON under
  `FilePathPolicy`).
- **Plate corner chamfers & `phase`/numbering-series writes**
  ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60) A6, B1):
  `chamfers` (`"index:type:x[:y[:dz1[:dz2]]]; ..."`) on `tekla_create_plate`, plus optional `phase`,
  `partPrefix`, `partStartNumber`, `assemblyPrefix` and `assemblyStartNumber` on part create/modify
  tools with post-insert `SetPhase()` and `PartWriteCheck` verification.
- **Native spatial & phase filtering**
  ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60) A1):
  `bboxMin`/`bboxMax` (via native `GetObjectsByBoundingBox` inside `InGlobalWorkPlane`, drained
  eagerly) and `phase` on `tekla_find_objects`, `tekla_count_objects` and `tekla_find_connections`.
- **Project info, drawing point transform, table builder & view BOM**
  ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60) B2–B4):
  `tekla_get_project_info` (`Model.GetProjectInfo()` + optional project UDAs),
  `tekla_transform_drawing_points` (`model ↔ view ↔ sheet`), `tekla_create_drawing_table` (grid
  lines + fixed anchored cell texts, up to 500 objects), and `tekla_get_drawing_view_bom`
  (view-local parts, weights, phase, deduplicated bolts & welds).
- **Drawing text placing/anchor, mark content, `markName` & font audit/override**
  ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60) A2–A5, B5):
  `placing='fixed'|'free'`, 9-point `anchor`, `alignment` and font overrides on
  `tekla_create_drawing_text`; multiline `\n` → `NewLineElement`, font preservation, inline
  `{{symbol:file@index}}` tokens and structured `contentElements` on marks; `markName` direct rename
  for `SectionMark`/`DetailMark`; `MarkAttributes(relatedModelObject, file)` fallback for GA mark
  `attributeFile` loads; and `fontName`/`fontHeight`/`fontBold`/`fontItalic` audit fields + batch
  overrides on `Text`, `Mark`, `LevelMark`, `DimensionSetBase`, `SectionMarkBase`, `DetailMark`
  and `Grid`.
- **IFC4 export** ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §3):
  `tekla_export_ifc` under `FilePathPolicy` (`.ifc`/`.ifczip`, `all`/`selection`/`guids`, Tekla
  2022+ via reflection with clean refusal on 2021; returns `fileSizeBytes`, `sha256`,
  `modelHasUnsavedChanges`).
- **Compact description mode** ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §5):
  `TEKLA_MCP_COMPACT=1` trims tool descriptions to one line and strips schema parameter descriptions;
  `tekla_describe_tool(name)` returns full documentation on demand (`serverCompact` in
  `tekla_get_connection_info`).
- **Agent Skills & GitHub hygiene:** bundled field-proven `skills/tekla-large-models/SKILL.md`
  (`skills/README.md`) in every Windows `net48` release zip; updated `AGENTS.md`, `CONTRIBUTING.md`
  and PR template with git branch/worktree hygiene and AI-agent workflow rules.
- **Included `v0.9.2` additions:** drawing-level UDAs ([#59](https://github.com/tempalg1n/tekla-mcp-server/issues/59)),
  `tekla_capture_view` `activate=true` & `ids`/`externalGuids`
  ([#47](https://github.com/tempalg1n/tekla-mcp-server/issues/47)), `.db1` fingerprint
  ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §11), numbering-audit export
  fields & `ReferenceModel` pre-filter ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §2/§3),
  and position overrides on `tekla_create_column`/`tekla_create_plate`
  ([#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54) item 3).

### Fixed

- Strict drawing/model selector validation and `tekla_find_drawing_issues` coverage fields
  ([#58](https://github.com/tempalg1n/tekla-mcp-server/issues/58)).
- Checked `SetCurrentTransformationPlane()` and `Model.CommitChanges()` returns via
  `ModelWriteGuard` ([#58](https://github.com/tempalg1n/tekla-mcp-server/issues/58)).
- `InGlobalWorkPlane` consistency across `SelectObjects`, `DeleteObjects`, `ModifyParts` preview
  and connection tools ([#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54) item 5).
- `ReadSelectedDrawingObjects` `AutoFetch = false` fallback and `SafeMoveNext` connection-error
  propagation ([#56](https://github.com/tempalg1n/tekla-mcp-server/issues/56)).
- Raised `DrawingObjectBatchLimit` from `200` to `500` to match `DrawingTableBuilder.MaxObjects`.
- `RebarMesh` validation runs before `progress.BeginWrite()`, avoiding false `unknown` outcomes on
  missing client-side fields.

### Rejected or API-blocked

- **`tekla_copy_objects` ([#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48) §1):**
  live test on Tekla 2026 (`playground.db1`) showed `Operation.CopyObject` on parts alone silently
  duplicates attached bolts and welds (`+13` objects), explicit fastener copies double them (`2×`),
  and deleting them leaves orphan `ControlPoint` objects. Recorded in `docs/tekla-api-notes.md`.
- **Model-view dimension text color ([#50](https://github.com/tempalg1n/tekla-mcp-server/issues/50)):**
  no public `Model.UI.View` property in Open API.
- **Drawing `Add Part Marks` ([#56](https://github.com/tempalg1n/tekla-mcp-server/issues/56)):**
  no public Drawing API method (macro-only); `LeaderLinePlacing` fallback and PDF checks are
  shipped.
- **Copy drawing views between drawings ([#57](https://github.com/tempalg1n/tekla-mcp-server/issues/57)):**
  no public Open API (`LinkedDrawingId` is an internal struct).
- **Drawing revision table create/modify ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §6):**
  `DrawingInternal.RevisionMark` is an internal placeholder; `DisplayRevisionDialog` is modal UI.

### Verified

- **Unit tests:** `729/729` passed (`TeklaMcp.Tests`, `net8.0`, Release).
- **MCP smoke (`TeklaMcp.Smoke`):** all 4 launches passed — `150` unique annotated tools, read-only
  mode `66`, `drawings` toolset `68` (`59` drawings + `9` core), compact mode `14026/57258`
  description chars + `tekla_describe_tool`.
- **Compile matrix:** `TeklaMcp.sln` built cleanly with **0 warnings, 0 errors** across all 6 Tekla
  versions (`2021.0.0`, `2022.0.10715`, `2023.0.1`, `2024.0.4`, `2025.0.0`, `2026.0.3`), bundling
  `skills/tekla-large-models/SKILL.md` in `net48` output.
- **Live Tekla 2026 (`playground.db1`):**
  - Wave 1: compact mode (`serverCompact=true`, `0` param descriptions, `tekla_describe_tool`),
    `tekla_get_project_info`, beam/plate creation with `phase`, numbering series & corner chamfers,
    `tekla_modify_part` read-back (`verification.status=verified`) and `SetPhase(99)` missing-phase
    error, `bboxMin`/`bboxMax` + `phase` queries, standard + slotted holes-only bolts,
    `ModifyBoltGroup` `boltDistX` replacement (`[100,100] → [350]`), shop/site welds + modify,
    `tekla_list_fasteners`, `tekla_export_ifc` (`10245` bytes, no double `.ifc`, SHA-256,
    `modelHasUnsavedChanges=true`), GA drawing `#58`/`#59` regressions, fixed anchored `Text`
    (`0.04 mm` left-edge accuracy, `GOST type A Tekla`), `tekla_create_drawing_table` (`16` objects),
    `tekla_transform_drawing_points` (`0 mm` round-trip error), `tekla_get_drawing_view_bom` (`2` parts,
    `372.051 kg`, `2` bolts, `2` welds, phases `10,20`), `Mark` newline/symbol/font + `standard` load +
    empty-content wipe guard on missing `attributeFile`, and direct `SectionMark` `markName` rename.
  - Wave 2: `tekla_get_connection_info` (`apiConnected=true`, `modelReady=true`,
    `sessionLabel=live2026`, `activeOperations=[]`), `tekla_list_instances` (`count=2`,
    `switchingSupported=false`), `tekla_select_instance` (honest 2021–2023 refusal),
    `tekla_list_base_points`, `tekla_list_reference_models`, `tekla_resolve_ids` (`1/2`),
    `tekla_create_rebar_group` (`16` bars, `18592.9 mm`, `11.472 kg`), `tekla_create_rebar_mesh`
    (`8/8`, `CUSTOM`, `2750 mm`, `3.002 kg`), `tekla_list_rebars`, `tekla_rebar_schedule` (`17` bars,
    `21.343 m`, `14.474 kg`), `tekla_modify_rebars`, `tekla_export_wireframe` (`2` nodes, `2` members,
    `744` bytes), `tekla_get_component` (missing GUID), `tekla_create_component` `object_group`
    preview, `tekla_convert_reference_objects` preview, Organizer template (`15` cols) / category
    (`58` categories) / scope analysis (`2` matched, `.db1` fingerprint), and view attributes
    `.vi`/`.vi.filter`/`.vi.npfilter` save/read/load on GA view + session-cache overwrite refusal
    suggesting `_v2`.
  - Baseline restored: `24` objects, `0` drawings, `1:Phase 1`, zero leftover temp files.

### Known limitations

- `tekla_export_ifc` requires Tekla Structures 2022 or newer (returns a clean refusal on 2021).
- `tekla_select_instance` supports Tekla 2021–2023 (IPC named pipes) only; Tekla 2024+ returns an
  honest refusal because of `Trimble.Remoting`.
- `tekla_capture_view` new parameters (`activate=true`, `ids`, `externalGuids`) need an interactive
  desktop session (shell runs see `MainWindowHandle=0`).
- No live runs on Tekla 2021–2025 for `v0.10.0` (only Tekla 2026 was requested/tested).

## [0.9.1] - 2026-12-07

Patch release addressing the Tekla 2026 field reports
([#44](https://github.com/tempalg1n/tekla-mcp-server/issues/44)–[#46](https://github.com/tempalg1n/tekla-mcp-server/issues/46),
[#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49)) and minor ergonomics from
[#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25). No new tools added (120 in total,
50 read-only, 54 for drawings).

### Added

- **System and custom details in `tekla_create_component` (`kind='detail'`)** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F9).
  Routes single-part details such as Base plate (`1004`) to `Tekla.Structures.Model.Detail`
  (`SetPrimaryObject` + `SetReferencePoint`) with inputs `[object, point]` and child read-back.
  Failed `kind='system'` inserts now point to `tekla_create_connection` (system connections) and
  `kind='detail'` (system details).
- **3-point on-arc mode for `tekla_create_drawing_arc` (`pointsMode='through'`)** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F13).
  Computes the circumcenter of three points lying on an arc (`start; mid; end`) and passes
  equidistant `(start, end, center)` to `Tekla.Structures.Drawing.Arc`. On Tekla 2026, adapts
  endpoint order and `IsLargeArc` so the editor renders the requested minor/major sweep rather than
  the complementary segment. The default `pointsMode='start_end_center'` now validates equidistance
  in preview and points callers to `pointsMode='through'` when distances disagree.
- **Optional `columnName` / `beamName` on `tekla_generate_frame`** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49))
  and **`includeReferences` on `tekla_check_csharp`** ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25),
  defaults to `false` on successful checks to save context; always included on compile failure).

### Fixed

- **Reference-model placement honors `ReferenceModel.Rotation3D` and Tekla `BOUNDING_BOX_*`**
  ([#44](https://github.com/tempalg1n/tekla-mcp-server/issues/44)).
  Tekla 2026 UI rotations live in `ReferenceModel.Rotation3D` while scalar `Rotation` remains `0`.
  IFC placements now transform through `Rotation3D` (falling back to `Rotation` when `Rotation3D`
  is absent/identity), warn whenever the two disagree, expose `overlayTransform` /
  `overlayCoordSystem` in `tekla_get_reference_geometry` and `tekla_export_reference_objects_file`,
  and read `BOUNDING_BOX_*` report properties (`aabbSource='tekla-report-bbox'`) before falling
  back to the zero-thickness IFC estimate.
- **`maxSeconds` enforced per scanned object in file exports** ([#45](https://github.com/tempalg1n/tekla-mcp-server/issues/45)).
  `ExportRunner` / `ExportScanState` now check `maxSeconds` on every scanned object before
  filtering, so selective filters (`entityFilter` or part queries) can no longer overrun the budget.
  `tekla_export_reference_objects_file` also pre-filters by cheap `IFC*` report properties before
  running full custom-attribute and IFC-file mapping.
- **Script mutation classifier: `ReferenceModel.RefreshFile` detected; `List<T>.Insert` no longer flagged**
  ([#46](https://github.com/tempalg1n/tekla-mcp-server/issues/46)).
  Added `RefreshFile` to `ScriptPolicy.MutatingMembers`, added Roslyn `SemanticModel` refinement so
  safe BCL collection/string calls (`List<T>.Insert`, `string.Insert`, `StringBuilder.Insert`,
  `Array.Resize`/`CopyTo`) are not treated as model mutations while Tekla types, delegates,
  `ICloneable`, unresolved symbols and scripts with syntax errors stay fail-closed, and documented
  the 32,000-char script limit.
- **Pre-insert detail guard and orphan control-point reporting in `tekla_create_component`**
  ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F9).
  Rejects a catalog `DETAIL` requested with `kind='system'` before calling `Component.Insert()`.
  Other refused positional `Component.Insert()` calls now report `outcome='unknown'` because on
  Tekla 2026 SP5 a rejected insert can leave an orphan `ControlPoint` behind.
- **Connection read-back, deferred child reads and connection-error propagation**
  ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F6).
  Populates `childCount` and `childTypes` (leaving `childTypes=null` when children were not read
  instead of a misleading `[]`); `tekla_find_connections` filters and deduplicates components before
  reading children only for the returned page; `MapComponent` also maps `Detail` and `Seam`;
  remoting connection failures now propagate from numbering, lookup and child reads instead of
  degrading silently.
- **`tekla_find_modeling_issues` detects `(?)` un-numbered assembly marks** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F5).
- **`tekla_list_assemblies` populates `objectsWithWeight`** instead of leaving it `0` ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49)).
- **`tekla_discover_udas` samples round-robin across part types** so empty part-type buckets no
  longer waste most of the `sampleSize` budget or trigger false `truncated=true` ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49)).
- **`tekla_modify_part` / `tekla_modify_parts` previews show planned post-change values** rather
  than only the current values ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F3).
- **`tekla_get_object_by_guid` and `tekla_get_active_drawing` no longer return empty MCP replies**
  when nothing is found / no drawing is open ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F7, [#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25)).
- **`tekla_list_catalog kind=components` falls back to `UIName` when `ComponentItem.Name` is empty**
  so system components are readable without `details=true` ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F8);
  tool description notes not to run parallel `details=true` catalog scans ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25)).
- **Columns created by `tekla_create_column`, `tekla_create_column_grid` and `tekla_generate_frame`
  use `BeamTypeEnum.COLUMN` centred on their grid point** (`Plane=MIDDLE, Depth=MIDDLE` unless
  overridden) ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49)).
- **Drawing numbering warnings and update refusal on un-numbered models** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F1):
  `create_drawing`, `open_drawing`, `update_drawings` and `export_drawings_pdf` check
  `Operation.IsNumberingUpToDateAll()`; `update_drawings` refuses `apply=true` when numbering is out
  of date instead of reporting `committed` on an unopenable drawing.
- **Verified PDF output in `tekla_export_drawings_pdf`** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F10).
  `apply=true` no longer reports unwritten `outputFiles` on failure/partial runs, checks the target
  path for a fresh file carrying both `%PDF-` header and `%%EOF` marker after `PrintDrawing`
  accepts the job, and reports an unconfirmed print as `outcome='unknown'` with empty `outputFiles`.
- **Drawing read-backs and previews** ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49)):
  `tekla_create_drawing` and `tekla_modify_drawings` return the stored drawing state after
  `Modify()`; `tekla_get_drawing_model_objects` resolves model GUIDs from integer IDs;
  `tekla_create_drawing_objects` returns `outcome='not_written'` with `plannedCount=0` when no
  drawing is open in preview, preserves `coordinateSpace` on sheet previews, and resolves
  `modelGuid` on created marks; `tekla_modify_drawing_objects` re-queries modified objects freshly
  so updated mark content is returned immediately.
- **Documented `Face.OriginPartId` reliability caveat** in `tekla_get_part_solid` and
  `docs/tekla-api-notes.md` ([#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F4).

## [0.9.0] - 2026-10-19

Field fixes from Tekla 2021 audit and drawing sessions (monorail plans, truss nodes): numeric UDAs
that read as blank, edits that Tekla accepted but did not store, dimensions in the wrong units or on
the wrong arc, section views without their properties, drawing edits that were committed but never
saved, and a closed model that looked empty. Plus a read-only numbering status, curved Beams in the
curve tool, mark contents and custom marks, view labels, standalone callouts, view-coordinate
geometry of parts and bolts, approval of scripts by reference, and a picture of the open drawing so
agents can check their own drawing edits. Every tool now carries MCP annotations, and operators can
start the server read-only or with fewer toolsets. Four tools added (120 in total, 54 for drawings).

### Added

- **`tekla_capture_drawing` — a picture of the open drawing** ([#31](https://github.com/tempalg1n/tekla-mcp-server/issues/31)).
  The whole sheet, one view's frame (`viewId`/`viewId2`, plus `marginMm`) or a sheet region, as Tekla
  draws it in the drawing editor, returned as an image plus JSON: every view's frame and pixel box on
  the picture, `pixelToSheet` (picture pixel → sheet paper mm), `shownMin`/`shownMax`, `clipped`.
  Agents can now check their own dimensions, marks and labels instead of asking the user for a
  screenshot. Read-only: the pixels come from Tekla's own drawing window (`PrintWindow`, never a screen
  copy), and nothing is zoomed or selected. The Open API cannot read the drawing editor's zoom, so the
  sheet is located from its edges on the picture; zoomed in past them, the tool returns the whole
  window with `scope="visible"` and says so. A minimized or covered drawing window is refused. The
  mock returns a labelled stand-in of the sheet and view frames.
- **`tekla_get_numbering_status`** ([#23](https://github.com/tempalg1n/tekla-mcp-server/issues/23)).
  Read-only: `Operation.IsNumberingUpToDateAll()` for the model, plus `IsNumberingUpToDate` and the
  current `PART_POS`/`ASSEMBLY_POS` for up to 200 parts/assemblies by GUID, with the model identity.
  It never numbers or saves. In scripts, a direct call of `Operation.IsNumberingUpToDate`,
  `IsNumberingUpToDateAll` or `IsNumberingAllowed` no longer counts as a mutation; every other use
  of `Operation` (method groups, aliases, `using static` included) still does.
- **Curved Beams in `tekla_get_part_curve_geometry`** ([#30](https://github.com/tempalg1n/tekla-mcp-server/issues/30)).
  A Beam with a `RADIUS` came back as one straight chord. It is now one arc through its
  centerline — the vertices of `Part.GetCenterLine`, which lie on the arc (live Tekla 2021) — with
  the same merged arcs, inner/outer arcs and view block as a PolyBeam. `RADIUS` cross-checks the
  radius; a difference means the part is offset from its reference line.
- **Mark content in `tekla_list_drawing_objects`** ([#32](https://github.com/tempalg1n/tekla-mcp-server/issues/32)).
  Marks carry `markContent` (property name + current value, or fixed text), the whole text in
  `text`, `isEmptyMark` and the marked model object (`modelGuid`/`modelId`, `relatedObjectType`).
  `modelGuid` and `textContains` filter marks too; `emptyMarksOnly=true` finds the empty marks Tekla
  leaves on neighbour parts.
- **GA views placed by frame** ([#33](https://github.com/tempalg1n/tekla-mcp-server/issues/33)).
  `tekla_create_ga_drawing_view placeBy=frame_lower_left|frame_center` puts the view FRAME at
  `insertionPoint` instead of the model origin: the view is inserted, measured with its real frame
  (margins included) and moved. Views report `frameMin`/`frameMax`; a preview estimates them.
- **View attribute files on existing views** ([#28](https://github.com/tempalg1n/tekla-mcp-server/issues/28)).
  `tekla_modify_drawing_view attributeFile` loads a saved view attributes file (with its part and
  neighbour-part filters) and keeps the scale, restriction box and origin the file would overwrite
  (`keepScale`/`keepRestrictionBox`/`keepOrigin`, default true); the message gives the view's
  model-object count before and after. The description warns that Tekla caches view filters by
  file name within a session.
  The file also replaces the view label and name, so those are kept too (`keepLabel`/`keepName`), and
  the file name is used verbatim (`" Truss node"` loads only with its leading space).
- **Standalone detail and section marks** ([#36](https://github.com/tempalg1n/tekla-mcp-server/issues/36)) —
  `tekla_create_detail_mark` and `tekla_create_section_mark` insert a callout circle or cut symbols
  WITHOUT creating a view (to reference a node or section drawn on another sheet), with a name, an
  attribute file and view or model coordinates; also as kinds `detail_mark`/`section_mark` in
  `tekla_create_drawing_objects`.
- **View labels** ([#35](https://github.com/tempalg1n/tekla-mcp-server/issues/35)) —
  `tekla_modify_drawing_view labelText` (with font, height, position and `clearOtherTags`) sets the
  label of an existing view (API-created views often have an empty one; `tekla_list_drawing_views`
  now shows `labelText`), and `renameMark=true` renames the section/detail mark that has the view's
  old name.
- **Marks with a leader start and custom content** ([#37](https://github.com/tempalg1n/tekla-mcp-server/issues/37)) —
  `tekla_create_drawing_mark` takes `leaderStart`, `placing` (leader/base/along line, point),
  `contentText` and `copyContentFromMarkId`; `tekla_modify_drawing_objects` sets `insertionPoint`,
  `leaderStart` and `contentText` on existing marks.
- **Parts, bolts and dimensions in view coordinates** ([#38](https://github.com/tempalg1n/tekla-mcp-server/issues/38)) —
  `tekla_list_drawing_objects includeModelGeometry=true` adds, for parts, a box from the solid's own
  vertices with the z depth range, and for bolts their positions, in the view's display coordinates;
  `zRange` (bolts keep only positions inside it), `region`, `nameContains` and `profileContains`
  filter on it. Straight dimension sets now list their points, `upDirection`, placing and the
  distance in both view units and paper mm.
- **Mark offsets kept on rescale** ([#39](https://github.com/tempalg1n/tekla-mcp-server/issues/39)) —
  a new scale in `tekla_modify_drawing_view` moves leader-line marks so their paper distance to the
  leader start stays (`keepMarkOffsets`, default true).
- **Scripts approved by reference** ([#40](https://github.com/tempalg1n/tekla-mcp-server/issues/40)) —
  `tekla_check_csharp` returns a `checkId` that `tekla_run_csharp` runs instead of re-sent code
  (`expectedSha256` still binds a mutating run); `codeSha256` ignores line endings and trailing
  whitespace; `x.GetType().Name`/`.FullName` is allowed for labels.
- `placing=fixed|free` on `tekla_create_straight_dimension` ([#26](https://github.com/tempalg1n/tekla-mcp-server/issues/26)):
  free placing moved lines away from nearby marks.
- `connectionInfo.modelOpen` ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §8),
  `previewTotal`/`previewTruncated` on part write results, and `drawingSaved` on drawing write
  results ([#41](https://github.com/tempalg1n/tekla-mcp-server/issues/41)).
- **MCP tool annotations on every tool.** Each of the 120 tools now says whether it only reads
  (`readOnlyHint`, 50 tools), and the 70 others whether they can modify or delete what exists
  (`destructiveHint`) and whether a repeat changes anything more (`idempotentHint`); all are
  `openWorldHint=false`. Clients such as Claude Desktop and Codex use these to approve reads
  without asking and to ask before writes. The hints describe what a tool can do with
  `apply=true`, not its preview default; selection, `tekla_capture_view` and `tekla_open_drawing`
  count as (non-destructive) writers because they change the Tekla UI, and the file exports and
  `tekla_report_gap` because they write files. The MCP smoke now fails on a tool without hints.
- **Read-only mode: `TEKLA_MCP_READ_ONLY=1`.** The server then serves only the 50 read-only tools
  (no writes, no `tekla_run_csharp`, no selection or model-view capture, no file exports), says so in
  its instructions and in `tekla_get_connection_info` (`serverReadOnly`), and the write paths
  refuse at runtime as well — the write wrappers, the script tool and the tools that write outside
  the wrappers — so a tool annotated read-only by mistake still cannot write. Unset means off; any
  value other than `0`/`false`/`no`/`off` turns it on.
- **Toolsets: `TEKLA_MCP_TOOLSETS`** (`core`, `model`, `analytics`, `files`, `drawings`,
  `scripting`, `visual`; `core` is always served) narrows `tools/list` for clients that load every
  tool description into the context: the full list is about 195k characters, the 54 drawing
  tools alone about 82k. Not a safety feature. An unknown name stops the server with a message
  instead of hiding tools. `tekla_get_connection_info` reports the served set (`serverToolsets`).

### Fixed

- **Numeric UDAs read as blank** ([#21](https://github.com/tempalg1n/tekla-mcp-server/issues/21)).
  For a set UDA, Tekla 2021 answers true from every `GetUserProperty` overload, and only the one
  matching the stored type has the value (measured live on 300 beams): the string overload gives
  `""` for numbers. Trying string first therefore exported integers as blanks, and the same reader
  fed named reads, grouping, `udaEquals`/`udaIsEmpty` and the import's non-empty guard (an integer
  0 looked empty and could be overwritten). Reads now use the type the UDA catalog declares
  (`UserPropertyItem.Select`, cached per model) and learn the stored type once for undeclared
  names. Writes follow the declared type as well: a string UDA keeps `"123"` a string (it used to be
  stored as an integer), and a value that does not fit a declared number is refused before anything
  is written (`tekla_set_udas_from_file` counts it in `invalidValues`).
- **`tekla_modify_parts` reported edits Tekla did not store** ([#22](https://github.com/tempalg1n/tekla-mcp-server/issues/22)).
  A Class 14 → 50 edit returned `committed` with no errors while the part kept 14, and only 20 of
  200 parts were read back. Every written part is now re-selected and compared with the request
  (profile, material, class, name, end points); `verification` gives the status and each mismatching
  field (requested vs stored), and a mismatch makes the outcome `partial`. Position is not compared,
  because Tekla canonicalizes it on commit.
- **Straight dimensions sat on the parts** ([#26](https://github.com/tempalg1n/tekla-mcp-server/issues/26)).
  `distance` is paper mm, but `CreateDimensionSet` takes view units: at 1:50 the line landed 0.16 mm
  from the parts. It is multiplied by the view scale now. If you passed `paper mm × scale` as a
  workaround, pass paper mm again.
- **Radius dimensions drew the complementary arc** ([#27](https://github.com/tempalg1n/tekla-mcp-server/issues/27)).
  Tekla draws the arc clockwise from point 1 to point 3 whatever point 2; a counter-clockwise arc
  came out as a near-full circle. Points 1 and 3 are swapped for counter-clockwise input (a warning
  says so), and collinear points are refused.
- **A closed model looked empty** ([#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25) §8).
  With the model closed and Tekla running, connection info said `connected=true` and the summary
  counted zero objects. `modelOpen=false` now says so, and model scans, counts and the summary
  refuse instead of answering for an empty model.
- **Committed drawing edits were lost on reopen** ([#41](https://github.com/tempalg1n/tekla-mcp-server/issues/41)).
  A day of edits to an open drawing, each ending in `CommitChanges` and reported as committed, was
  lost when the multi-user model was reopened — the drawing was never saved. Writes to the open
  drawing now return `drawingSaved=false` with a warning to save, `tekla_get_active_drawing`'s
  status counts the MCP writes waiting for a save (`unsavedMcpWrites`), and the server instructions
  say to save after each milestone and to keep GUIDs rather than IDs across a reopen.
- **Section views ignored their attribute file** ([#34](https://github.com/tempalg1n/tekla-mcp-server/issues/34)).
  `CreateSectionView` does not apply the `ViewAttributes` it is given on Tekla 2021 (the section took
  the parent's filters and marks, or showed 0 bolts). The file is now loaded after creation (also for
  curved sections and detail views), keeping name, scale, label and restriction box. `depthUp`
  (behind the cut) and `depthDown` (toward the viewer) are described as measured and must both be
  > 0; the preview gives the look direction, and the created section/detail mark is returned.
- **Dimension distances read back in view units** ([#26](https://github.com/tempalg1n/tekla-mcp-server/issues/26),
  [#39](https://github.com/tempalg1n/tekla-mcp-server/issues/39)): `StraightDimensionSet.Distance`
  doubles after a 1:5 → 1:10 rescale although the line keeps its paper offset. Listings report
  `dimensionDistancePaperMm` next to it, and the tool descriptions say not to "correct" it.
- **View frames include hidden marks** ([#33](https://github.com/tempalg1n/tekla-mcp-server/issues/33)):
  placement by frame warns when a view has hidden marks, and frames stay stale within the call that
  loaded an attribute file (the result says to re-list).
- **Drawing objects listed without a model GUID** (found live while testing this release): drawing
  parts and marks carry only the model ID on Tekla 2021, so `modelGuid` came back empty and a
  `modelGuid` filter in `tekla_list_drawing_objects` never matched. Listed rows now get their GUID
  from the model, and the filter matches by the resolved model ID.
- **One detail mark emptied the whole drawing listing** (found in the live write test, Tekla 2021;
  present since v0.7.0). With drawing AutoFetch on, `View.GetObjects()` itself throws the
  `SerializationException` of a `DetailMark`, and the listing swallowed it: after a standalone
  callout (or in any view with a detail view's mark), `tekla_list_drawing_objects` answered `[]` for
  every query, and modify, delete, `keepMarkOffsets` and `renameMark` found nothing. Such a view is
  now read again without AutoFetch, the detail mark included, and a drawing that cannot be read is
  a tool error instead of an empty list.
- **`includeModelGeometry` filters ran after the limit** ([#38](https://github.com/tempalg1n/tekla-mcp-server/issues/38)):
  the first `limit` parts of a view were taken and then filtered, so `profileContains=I36M` found
  none of the 17 monorails in a view of 419 parts. `nameContains`, `profileContains`, `zRange` and
  `region` now run before the limit, and a part's solid is read only when its name and profile match.
- **`keepLabel` did not keep the label** ([#28](https://github.com/tempalg1n/tekla-mcp-server/issues/28),
  [#34](https://github.com/tempalg1n/tekla-mcp-server/issues/34)): `LoadAttributes` rewrites the label
  object it holds in place, so the label "kept" before the load was already the file's. The file is
  loaded into new view attributes now, and the label, scale and label position come from the view's.
- **View and mark edits answered with the state before the edit**: `tekla_modify_drawing_view`
  returned the old scale/label/name and `tekla_modify_drawing_objects` the old mark text. Both read
  the edited objects back after the commit now.
- **Radius-dimension previews** ([#27](https://github.com/tempalg1n/tekla-mcp-server/issues/27)) say
  that points 1 and 3 will be swapped and refuse collinear points (view/sheet coordinates), as apply does.
- **`guidIn` scanned the whole model**: `tekla_delete_objects` with one GUID took ~60 s on a
  443k-object model — past the MCP client's timeout, so the delete happened and its answer was lost.
  Objects named by `guidIn` are selected directly now (0.1 s); this also speeds up
  `tekla_select_objects`, `tekla_swap_handles` and the other tools that take `guidIn`.
- **A write by filter with no filter at all is refused** (`tekla_delete_objects`,
  `tekla_set_udas_by_filter`, `tekla_swap_handles`). MCP clients drop arguments a tool does not
  declare, so a misspelled filter left an empty query, and the write would have gone to the first
  `limit` objects of the whole model (a `tekla_set_udas_by_filter` preview with an undeclared
  `guidIn` listed 200 objects, control points included). Pass a filter or `useSelection=true`.
- The net48 server build compiles without warnings again (CS8602 in `DrawingToolHelpers`).

### Known limitations

- Run live on Tekla 2021 only (a test copy of model 3155, 2026-10-19): a new GA drawing, a plan placed
  by frame, a section with an attribute file and depths, straight (paper mm, fixed) and radius
  (swapped points) dimensions, custom and copied marks, standalone detail and section marks, mark
  edits, attribute files on views (label kept, filters applied, a file name with a leading space),
  labels, rescale with mark offsets, save; `tekla_modify_parts` verification, typed UDA writes and
  the file import, deletes by GUID. Not run live: any of it on 2022–2026, detail views, angle and
  curved dimensions (distances passed unchanged; documented as paper mm), and `tekla_modify_parts`
  against a part where `Modify()` succeeds but a field does not change (an unknown profile was
  refused by `Modify()` and reported as `not_written`).
- `renameMark` finds the section/detail mark by the view's old name: a section created through the
  API gets a mark named by Tekla (`"1"`), which is not found (a warning says so); detail marks may
  also not be readable on some versions.
- `unsavedMcpWrites` counts the writes of the running server process; a restarted server starts at 0.
- Option-list UDAs are returned as their raw stored numbers, not their displayed labels.
- `tekla_capture_drawing` is live-verified on Tekla 2021 only (one A2 GA sheet: as opened, zoomed out,
  zoomed in). The drawing window's title and the drawn sheet edge on 2022–2026 are untested.
- With a drawing open, `tekla_capture_view` without `viewName` captures the drawing window as if it
  were the active model view.
- Tool annotations and read-only mode are checked by the MCP smoke only: no client's approval UX
  (Claude Desktop, Codex) and no live Tekla run has been checked against them yet.

## [0.8.1] - 2026-10-01

A hotfix for the first Tekla 2026 field report — v0.8.0 could not connect to Tekla 2026 at all —
plus the Codex plugin card requested by the same reporter. No tools were added or changed (116).

### Added

- **A "Tekla MCP" plugin card for Codex** ([#18](https://github.com/tempalg1n/tekla-mcp-server/issues/18)).
  Codex lists directly registered MCP servers, but only plugins get a card in its Plugins
  directory. Every Windows zip now has a `codex` folder: `Install-CodexPlugin.ps1` finds the
  installed Teklas and the unpacked server builds, writes a local Codex marketplace with one server
  `tekla<year>` per Tekla version (this computer's paths, each Tekla's `TEKLA_BIN_DIR`, an explicit
  `TEKLA_MCP_USE_MOCK`) and installs it with the Codex CLI. It also lists MCP servers with the same
  names defined elsewhere, which Codex starts instead of the card's (a direct `[mcp_servers.*]`
  entry wins even when disabled), and removes them with `-RemoveConflicts`. Checked with the Codex
  CLI 0.153.4 in an isolated `CODEX_HOME` and against a live Tekla 2021; how the switches look in
  the Codex app is not verified by the maintainers.

### Fixed

- **Tekla 2026 could not connect at all** ([#17](https://github.com/tempalg1n/tekla-mcp-server/issues/17)).
  The 2026 install keeps `Tekla.Structures.dll` only in `bin\Net48Runtime`, next to its
  dependencies `Trimble.Remoting` and `DotNetKit` in `bin`. The server looked for Tekla assemblies
  in `bin` only, and only for `Tekla*` names, so the first call failed with `FileNotFoundException:
  Tekla.Structures`, and once that was worked around, the connection failed on `Trimble.Remoting`.
  The resolver now also searches `Net48Runtime` and supplies any assembly the Open API needs from
  the Tekla install, outside the `Tekla*` names only when the file is exactly what was asked for
  (same name and signer, at least the requested version). Reproduced and verified with real Tekla
  2023 files laid out like 2026; still to be confirmed on a real 2026 install. Users who added
  `codeBase` entries to `TeklaMcp.Server.exe.config` as a workaround can remove them.
- **A missing Tekla assembly read as "Is Tekla running with a model open?"** The Open API hides
  such a failure behind "not connected". `tekla_get_connection_info` now lists the assemblies
  that could not be loaded and where they were looked for (`assemblyLoadProblems`,
  `teklaAssemblyFolders`), connection errors lead with them, and a bare `FileNotFoundException` no
  longer escapes `tekla_get_connection_info`.
- **On Tekla 2026 the offline API reference was generated without `Tekla.Structures`** (no
  `Point`, `Vector`, `Identifier`) while its status said "ready". The generator now finds it in
  `Net48Runtime`, the status warns when the Geometry3d pages are missing, and the cache format is
  bumped (r3), so incomplete references are regenerated once on first use. Script references
  also include `Net48Runtime`, and local builds against a 2026 install (`-p:TeklaBinDir`) find
  `Tekla.Structures.dll` there.

### Known limitations

- **The Tekla 2026 fix is not yet confirmed on a real 2026 install.** It was reproduced and verified
  with real Tekla 2023 files laid out like 2026 and checked live on Tekla 2021; the issue #17
  reporter is asked to confirm. The Tekla 2024 and 2025 layouts are still unknown — reports welcome.
- How the Codex app displays the card's switches has not been verified by the maintainers.
- Everything listed under 0.8.0's known limitations still applies.

## [0.8.0] - 2026-09-30

A field-report release: every group below answers a problem observed on a live model
(Tekla 2021, 2023 and 2025).

- **Whole-model analytics** (approval-status report): weight per UDA group on a 471k-object
  model needed ~20 MCP calls and manual scripting.
- **File exchange** (KMD reconciliation report, T_004_KMD_STATUS, model 3155): the geometric part
  of the job is cheap — `GetSolid()` + AABB is ~1.5 ms per part, ~90 s for the whole model — but
  there was no channel wide enough to carry ~65 700 parts with geometry out, or tens of thousands
  of GUID→UDA pairs back in. Everything had to pass through the tool response, i.e. through an
  LLM context.
- **Issue #15** (Tekla 2025): exact drawing dimensions for a curved `PolyBeam` were impossible —
  no tool exposed its arcs, a drawing `Part` carries no geometry, and the script escape hatch
  could not compile anything on Tekla 2025.
- **Pictures for agents**: they found objects by indirect signs and never saw the model they were
  changing, and the DEV-005 report showed one resorting to its own screen automation.
- **Connections and orientation** (axis А/Д fachwerk session): mass edits needed 66 single-object
  calls, connection `UpVector` writes silently did nothing, and `Position` round-trips appeared
  to lose data. All three causes were reproduced on live Tekla 2023 and are now handled by the
  tools and documented under "Known model-layer quirks" in
  [docs/tekla-api-notes.md](docs/tekla-api-notes.md).
- **Connection lifecycle and component development** (DEV-005): a Tekla restart meant an MCP
  server restart, orphaned servers piled up, writes did not say whether or where they landed, and
  component work had to script saving/opening models, catalogs, solids and plugin insertion.

### Added

- **`tekla_capture_view` — a screenshot of the live Tekla view, returned as an image the agent
  sees**, plus JSON (view, camera, legend). Default: the active view as it is, no side effects.
  With `guids`/`useSelection` it zooms to the targets, colours them red and ghosts the rest
  (`labels=true` also numbers them); `direction` rotates a 3D view; `restore=true` (default) puts
  camera and colours back after the capture. Pixels come only from Tekla's own view window via
  `PrintWindow(PW_RENDERFULLCONTENT)` (verified live on Tekla 2023: ~25 ms, overlapping windows
  excluded) — never from a screen copy, which in a probe captured another application's window.
  Only a view visible on screen can be captured; covered views are refused with the list of open
  views. The mock returns a schematic stand-in labelled as such (`source="mock-schematic"`).
- **`tekla_render_schematic` (beta) — a numbered schematic drawn by the server**: plan,
  elevations or iso of focus objects (GUIDs, selection or the usual filters) in colour, context
  in grey, grid axes with their real labels, levels, mm coordinate ticks and a scale bar; the JSON
  legend maps each number to a GUID and each pixel to model millimetres. No Tekla UI involved and
  identical on the mock: backends only deliver raw geometry, `TeklaMcp.Core.Rendering` draws it
  with a dependency-free rasterizer, 8×8 bitmap font (with Cyrillic capitals for grid labels) and
  PNG encoder. Marked **beta**: the picture is simplified and can look cluttered on dense models.
- `tekla_list_grids` also returns levels (`axis: "Z"`), the grid id and the end points of each line.
- **File exchange — three tools that move bulk data through a file instead of the response.**
  - `tekla_export_parts_file`: streams matching objects to jsonl/csv. Fields are opt-in —
    identity and bill-of-materials by default, plus `solidAabb` (world AABB of
    `Part.GetSolid()`), `startPoint`/`endPoint`, `contourPoints`, `coordSystem`, `cog`, `finish`
    and any `uda:NAME`. Nothing expensive is read unless it was asked for.
  - `tekla_set_udas_from_file`: applies UDA values to many objects from a GUID-keyed jsonl/csv
    file. `apply=false` by default, and `overwriteNonEmpty=false` by default so a value a human
    already set is left alone (reported as `skippedNonEmpty`, distinct from `unchanged`).
  - `tekla_export_reference_objects_file`: the same for reference-model (IFC) objects — external
    GUID, entity, names, world AABB and placement — with `entityFilter` to keep bolts and welds
    out, and per-row `aabbSource`/`placementSource` so an exact box is never confused with an
    estimate. Works on any reference model the existing geometry resolution handles, not just
    the IFC exporter you happen to have. **`includeFaceAabb` is OFF by default** — see the
    warning below.
  - `maxSeconds` on both exports: a wall-clock budget that stops the scan between objects and
    returns a cursor, for pages whose per-object cost was guessed wrong. It bounds many slow
    objects, NOT one Open API call that never returns — the Open API has no cancellation.
  - Data never enters the tool response: results carry counters, a path and a field list.

  > ⚠️ **Field report, 2026-08-13 (Tekla 2021, model 3155).** The parts export passed live
  > acceptance — 45 082 parts with `solidAabb` exported in 3 cursor pages, 216 s, 13.9 MB; the UDA
  > import has so far run in preview only. The reference export did not: with `includeFaceAabb` on, `GetReferenceModelObjectFaces` across the IFC
  > overlay left **Tekla itself** unresponsive with a core pegged, and killing the MCP client did
  > not release it. `includeFaceAabb` therefore ships OFF, the tool description tells agents to
  > probe with `maxObjects=5` first, and `maxSeconds` is documented as bounding slow scans rather
  > than hangs. Details in `docs/tekla-api-notes.md`.
- **Path allow-list for the exchange tools** (`TEKLA_MCP_FILE_ROOT`, `;`-separated; default
  `%LOCALAPPDATA%\TeklaMcp\exchange` plus the open model's folder). Absolute paths only, data-file
  extensions only, no UNC/device paths, no wildcards, no reserved DOS device names, and
  canonicalization before the root check. Setting the variable replaces the defaults so the
  allow-list can be narrowed. The script escape hatch still has no file access at all.
- **`<path>.status.json` sidecar** written on every export call. MCP clients abort at ~60 s and the
  reply is lost even when the server finished the work; the sidecar is how a completed export can
  still be told apart from a half-written one.
- **`udaIsEmpty` filter** on `tekla_find_objects`, `tekla_count_objects` and
  `tekla_export_parts_file`: match objects whose UDA is unset or blank. `udaEquals` ignores a blank
  expected value, so "parts whose USER_FIELD_1 is still empty" — the natural work queue for a
  review workflow — was previously impossible to express.
- **Grouping by UDA / arbitrary attribute**: `tekla_group_weight_by` and
  `tekla_list_distinct_values` accept `groupBy: 'uda:USER_FIELD_1'` / `'attr:NAME'` on top of
  the built-in fields. Empty/missing values form a first-class `(none)` group; groups beyond
  `limit` roll into `(other)` so totals stay consistent.
- **`tekla_discover_udas`**: sample-based inventory of the UDA fields that actually exist —
  fill counts, distinct values, top values — spreading the sample across part types. Replaces
  guessing candidate names as the first step on an unfamiliar model.
- **Cursor paging for heavy scans**: `tekla_group_weight_by` / `tekla_list_distinct_values` /
  `tekla_sum_weight` take `maxObjects` + `cursor` and return `truncated` + `nextCursor`, so
  400k+-object models can be aggregated in pages that fit inside the MCP client's ~60 s
  request timeout instead of losing the reply mid-scan.
- Scripts may use fully-qualified `System.Diagnostics.Stopwatch` for timing; the rest of
  `System.Diagnostics` (and the bare `using`) stays banned.
- **`tekla_get_part_curve_geometry`** (issue #15): exact centerline geometry of one part for
  dimensioning curved members. A PolyBeam's own `GetCenterLinePolycurve()` lines and arcs — not
  the segmented polyline of `GetCenterLine` — with center, start/mid/end, normal, radius, sweep,
  arc length, chord and sagitta; `arcs` merges the pieces of one physical bend (Tekla returns an
  `ARC_POINT` bend as two arcs); round sections (`PROFILE_TYPE` RO/RU) get `inner`/`outer` arcs
  at radius ∓ D/2 from `PROFILE.DIAMETER`; `contour` lists the modelled points with their
  chamfers. `viewId`/`viewId2`/`viewIndex` of the active drawing add the same geometry in view
  coordinates through the transform `coordinateSpace=model` already uses, so the points feed
  `tekla_create_radius_dimension` / `tekla_create_curved_dimension` directly. A part `LENGTH`
  that differs from the centerline (cuts, fittings, boolean parts) is flagged in `warnings`.
  Beam: one straight line; ContourPlate: contour only. The derivations live in
  `TeklaMcp.Core.Geometry.CurveMath`, shared by both backends and unit-tested against arcs read
  from a live Tekla 2023 model.
- **`tekla_modify_parts`** — batch form of `tekla_modify_part` (up to 200 parts per call).
  Re-orienting a whole axis was 66 separate MCP round-trips; the backend was already
  batch-capable, only the tool was single-object.
- **`tekla_modify_connections`** — change `UpVector`, auto-direction and/or attributes file on
  existing connections without deleting them, for one GUID or a whole list. Handles the
  auto-direction quirk below, so a mass re-orientation is one call.
- **`tekla_find_connections`** — find connections across many parts at once (part filters,
  UI selection, or a bounding box), filter by component name/number, and get a `byName` count
  breakdown: the "what is attached along this axis besides the usual node?" query that
  previously required enumerating every beam by hand.
- **`replaceExisting` on `tekla_create_connection` / `tekla_copy_connection`** — deletes the
  components occupying the target primary/secondary pair (and commits) before inserting, which
  is the only way to swap a node type.
- **`ObjectUdaResult.NotFound`** — `tekla_get_properties` now reports which requested names
  resolved to nothing, instead of silently dropping them, with guidance when none matched.
- **Restarting Tekla no longer means restarting the MCP server** (Tekla 2021–2023, DEV-005 — the
  most frequent complaint: every tool failed with `RemotingException` until the client was
  restarted). Every tool call now starts with one real `GetInfo()`; a dead connection is
  replaced in-process — the Model, base, Drawing and Catalog clients get fresh remoting objects on
  the same channels — before the tool reads or writes anything, so nothing is ever retried and a
  write is never repeated. `tekla_get_connection_info` reports `lastReconnect`. A Tekla that
  comes back under another session or instance name is NOT adopted silently (it may be a
  different Tekla — instance selection is still to come), and Tekla 2024+ still needs a server
  restart. Accepted on Tekla 2023 with three real close/reopen cycles (2021 pending). The call
  that reconnects while Tekla is still opening the model waits for it (up to ~70 s measured), so
  a client may time out on that one call — the next one works.
- **The server exits with its MCP client** (DEV-005: dozens of orphaned servers per machine,
  each still holding a Tekla connection). Closing stdin already stopped it (verified, 0.2 s), so
  the orphans never saw EOF or hung in shutdown. The server now also ends when the process that
  launched it exits, and cuts any shutdown that hangs for 10 s — a Tekla call cannot be
  cancelled. Windows only; `TEKLA_MCP_EXIT_WITH_PARENT=0` turns the parent watch off for
  launchers that exit while keeping the server's stdio open.
- **Every write result says what happened and where** (DEV-005). `outcome`: `planned`
  (preview), `not_written`, `committed`, `partial` (committed; some items refused, see errors)
  or `unknown`; `target`: model name and path, and the Tekla PID and start time when the
  instance can be told apart (the only running Tekla of this version, or the PID in a second
  instance's channel name). On model, UDA, bulk-UDA and drawing writes; `tekla_run_csharp`
  reports the target. The Open API has no transactions, so a failure after writing began —
  a lost connection, a failed commit — is `unknown`: a tool error that carries the full result
  (GUIDs, counters) and says to read back before retrying. Previously the same situation read
  either as success (`createdCount=3` next to a failed commit) or as "no objects were written"
  (connection lost mid-insert, which may well have reached Tekla).
- **`expectedModelPath` on every write tool and on `tekla_run_csharp`**: the model folder (or its
  `.db1`) the write is meant for. If the connected Tekla has another model open, the call is
  refused before anything is written or compiled — with two Tekla instances open the server had
  written into the user's working model instead of the test model.
- **`tekla_get_advanced_options`**: advanced options (`XS_MACRO_DIRECTORY`, `XS_FIRM`, …) as the
  running Tekla resolves them for the open model, optionally split into paths by Tekla's own
  rules. Requested through `tekla_report_gap` during component development (DEV-005), which had
  to script it.
- **The offline API reference builds itself.** `tekla_search_api` / `tekla_get_api_doc` /
  `tekla_get_api_reference_status` used to need a manually generated folder, which release
  installs never had. The server now generates it on first use from the installed Tekla's Open
  API assemblies and the XML docs Tekla ships next to them — metadata-only, in the background
  (~7 s for 1 740 types on Tekla 2021, verified), cached per Tekla build under
  `%LOCALAPPDATA%\TeklaMcp\api-reference`, published atomically. A repository copy is served
  meanwhile; the status reports `origin` and `generating`. Nothing from Trimble is bundled. The
  generator moved from `tools/TeklaApiDoc` into `TeklaMcp.Scripting` (the CLI stays, as a thin
  wrapper); on Tekla 2021 it also resolves dependencies from `nt\bin`, next to `nt\bin\plugins`.
- **`tekla_create_component`** — the write primitive component development was missing next to
  `tekla_create_connection`: a plugin, custom or system component with an ORDERED input list
  (objects, single points, point pairs, polygons — the order the component expects), a saved
  attributes file and typed attribute overrides. A malformed spec is refused with every problem
  listed before Tekla is touched. After apply each component is re-selected and its children
  counted: a plugin whose Run created nothing (`childCount=0`) is reported as an error — the Open
  API does not expose why.
- **`tekla_save_model` / `tekla_open_model`**: save the open model, or switch Tekla to another
  model folder, without the UI dialogs (DEV-005: a component developer reopens the test model
  after every plugin rebuild). `ModelHandler.Open` discards the current model's unsaved changes,
  so opening is refused while there are any unless `discardUnsavedChanges=true`; the check runs
  right before the call. The outcome comes from the model Tekla reports afterwards, not from
  `Open()`'s bool — a model other than the requested or the previous one is `unknown`.
  Preview-by-default, `expectedModelPath` names the model being saved or closed.
- **`tekla_get_part_solid`**: the boundary representation of up to 20 part solids — faces
  (outward normal, originating part: a cut face names the cutting part), loops with the outer
  one picked geometrically (Tekla does not document its loop order) and vertices, in GLOBAL mm,
  for any `SolidCreationType` (NORMAL default, RAW = uncut sweep). `maxFaces`/`maxPoints` cap
  the answer; a capped solid says `truncated` with the counts, faces are left out whole and are
  still counted, and the AABB is labelled a box, never the shape. Vertices are read lazily, so
  a cap also stops the remoting reads (DEV-005: component checks needed cut geometry).
- **`tekla_list_catalog`**: the environment catalogs — library and parametric profiles,
  materials, components (with their numbers, matched on the UI name too) and UDA definitions
  (optionally per object type). Paged by catalog offset with `scanned` coverage; `details=true`
  adds dimensions, densities, UDA labels and object types at one remoting call per item. The
  authoritative list of what exists, next to the sample-based `tekla_discover_udas`.

### Changed

- **Analytics no longer materialize objects.** The weighted analytics tools stream via the new
  `ITeklaModelService.AggregateBy` — one group key + `WEIGHT` read per object, no `GetSolid()`
  (the old `FindObjects`-based path paid a solid read per object to sum one double).
- **Analytics/attribute scans default to physical parts** (`partsOnly=true`): the Tekla
  backend enumerates the part types directly (~10× faster than `GetAllObjects` on large
  models); pass `partsOnly=false` to include bolts/welds/assemblies.
- `tekla_find_attributes_by_value` now returns scan coverage (`scannedObjects`,
  `candidatesTried`, `truncated`, `message`) instead of a bare list, adds `USER_FIELD_1..4` /
  `COMMENT` to the default candidates, and reports scan failures in `message` instead of
  swallowing them — an empty result is no longer ambiguous between "absent" and "did not
  look far enough".
- `tekla_get_model_summary` reports `totalWeightKg: null` (not `0`) when weights are skipped.
- `tekla_run_csharp` documents the client-side request-timeout reality and points big scans
  to chunking / the paged analytics tools; server instructions now cover the analytics
  escalation path and `tekla_get_api_reference_status`.
- `tekla_run_csharp` now also warns that `GetAllObjects()` costs ~50 s on a 400k-object model
  (blowing the client timeout on its own), that `GetAllObjectsWithType` has no multi-type
  overload — the eight physical part types must be chained — and that bulk data belongs in the
  file-exchange tools rather than a script.
- `tekla_list_drawing_objects` now says that model-linked drawing objects (`Part`, `Bolt`, …)
  have no geometry of their own in the Drawing API and points to
  `tekla_get_part_curve_geometry`; the server instructions tell agents to take arc points from
  it instead of estimating them.
- The mock model gains a curved member — a `PD168.3*6` arch `PolyBeam` (27 parts, 43 objects) —
  and its sample drawing views now carry view/display coordinate systems.
- **Server instructions spell out the approved-script contract**: check with `tekla_check_csharp`,
  get the user's go-ahead, then run with `allowMutations=true` and `expectedSha256` = the checked
  `codeSha256`. The requirement existed, but connecting agents only met it as a refusal.
- **Server instructions now list the known model-layer quirks** (up-vector auto-direction,
  Position canonicalization, one connection per pair, UI-vs-API component names, prefer batch
  tools). The drawing layer was already flagged experimental; the model layer had no equivalent
  "here is what will surprise you" list, which the field report specifically asked for.
- **Script policy explains how to replace banned reflection.** The `dynamic`/`GetType` violation
  message now says to cast to the concrete Tekla type rather than only "rename it", and the
  `tekla_run_csharp` description documents that `Connection.GetSecondaryObjects()` returns an
  `ArrayList` (use `foreach`) while `Part.GetComponents()` is an enumerator (use `MoveNext`).
- **`tekla_run_csharp` return values expand 6 nesting levels (was 4) and mark the cap
  explicitly.** A container past the cap used to be rendered with `ToString()`, so per-segment
  coordinate lists came back as the strings ``System.Collections.Generic.List`1[System.Double]``
  / `System.Double[]` — indistinguishable from real values. It is now an explicit marker such
  as `"[depth limit reached: List<Double> with 3 items]"`; numbers, strings, enums and GUIDs at
  the cap are still serialized normally.
- **`tekla_run_csharp` reports every serializer cap out of band: `returnValueTruncated` +
  `returnValueTruncation`.** From the KXMp scaffolding field report (MCP-SCF-001, Tekla 2023):
  a script counted 141 parts, the 100-item cap returned the first 100 rows, and the agent
  accepted them as the full audit — the JSON stayed valid, so nothing in it said it was cut.
  Cut strings (with the longest original length), capped lists (with their real size when it is
  a cheap `Count`), depth markers, the per-object property cap and the 64k size envelope now all
  set the flag, plus a warning telling the agent not to report the value as complete. The flag,
  not the JSON's shape, decides: a script that returns `new { truncated = true }` is complete.
- **`tekla_run_csharp` return values include public fields, so tuples and Tekla points come
  back as data.** Only public properties were read, with `ToString()` as the fallback: a
  `ValueTuple` (its items are fields) came back as
  ``"(B1, System.Collections.Generic.List`1[System.Double])"``, a Tekla `Point`/`Vector` (X/Y/Z
  are fields) as a rounded current-culture string such as `"(1000,000, 2000,500, 0,000)"`, and a
  `ContourPoint` as `{"Chamfer":{…}}` with its coordinates dropped (all seen on a live Tekla
  2023). Public instance fields now follow the properties within the same 25-member cap, which
  still sets `returnValueTruncated`: `{"X":1000,"Y":2000.5,"Z":0}`,
  `{"Item1":"B1","Item2":[1,2]}`. Tuple element names are compile-time only, so tuples always
  use `Item1..ItemN` (the 8th element onwards continues as `Item8`, … instead of a nested
  `Rest`); return an anonymous object for named keys. `ToString()` remains only for objects
  without public members. Anything that parsed the old point strings must read `X`/`Y`/`Z`
  instead.
- **Catalog imports and model switching count as mutations in the script policy.**
  `CatalogHandler.Import*Items` (bolts, custom components, drawings, library/parametric profiles,
  materials, meshes, rebars, shapes) and `SaveProfileDatabase` overwrite environment catalogs;
  a field report ran `ImportCustomComponentItems` through `tekla_check_csharp` with an empty
  `detectedMutatingMembers`. `ModelHandler.Open/Close/CreateNew*UserModel` are gated too.
- **`tekla_get_connection_info` explains a lost connection instead of echoing the raw IPC error.**
  After a Tekla restart the Open API proxy still reports connected (`GetConnectionStatus()` is a
  local null check) and the first real call fails with a `RemotingException`; a proxy whose first
  touch happened before Tekla was up fails with a cached `TypeInitializationException`. Both are
  now classified by exception type (the .NET messages are localized), with the action — restart
  the MCP server, restarting Tekla again does not help — plus the running Tekla PIDs/start times
  and the channel diagnostics (MCP-SCF-011).
- **Mutating scripts are bound to the approved source: `tekla_run_csharp` takes
  `expectedSha256`.** It is required with `allowMutations=true` and must equal the `codeSha256`
  that `tekla_check_csharp` returned for the script the user approved; a missing or stale hash
  is rejected before anything compiles or runs. Previously nothing stopped an agent from editing
  an approved mutation script and running the edited version. Read-only runs may pass it too.
  **Breaking** for clients that ran mutating scripts without the check step.
- **`tekla_get_connection_info` says which server answered**: server version, runtime, PID and
  start time, the Tekla version the build targets, where the Tekla assemblies load from and how
  that folder was found, and the running TeklaStructures processes (PID + start time). A server
  started before the Tekla it should talk to, or built for another Tekla year, is visible at a
  glance — field reports could not tell a stale `tekla_2021` process from a fresh `tekla_2023`.
- **`tekla_export_drawings_pdf` warns that its `outputFile` is not restricted.** Unlike the
  file-exchange tools it can write to any folder the user's account can reach, and
  `overwrite=true` replaces any existing file there. This stays by design — the output location is
  the user's decision — but the tool description now tells agents to show the resolved
  `outputFiles` and set `overwrite=true` only with explicit consent, and both READMEs warn users.

### Fixed

- **`tekla_get_advanced_options` called an unknown option "found".** Tekla answers `true` with an
  empty value for an option it does not know (verified live, 2023); an empty value is now
  `found=false` with a message saying the API cannot tell "unset" from "unknown".
- **Refused edits and deletes counted as done.** `ModifyParts` ignored `Modify()` returning false
  and counted the part as modified; `DeleteObjects` skipped a `Delete()` that returned false
  without a word. Both are now errors on that item (`partial` / `not_written`).
- **`tekla_set_udas_from_file` counted the object that broke a run as updated** — `updated` was
  bumped before the write. It now counts objects Tekla accepted, and an object that accepted
  none of its values shows up as `refused` in the sample.
- **A tool call while Tekla was not running broke the server until it was restarted** (Tekla
  2021–2023). The first Open API client of the process dialed a pipe that did not exist; on
  Tekla 2021 the Open API then prints "Connection failed" and keeps a null connection for good,
  so every later call said "Not connected" even with the model open (verified on a 2021 build).
  The server now checks that Tekla publishes the channel before creating any Model or Drawing
  client — including a script's own `new Model()` — and otherwise answers "Tekla Structures
  2021 is not reachable … nothing was sent to Tekla … call again once the model is open": start
  the MCP client first, open Tekla later, no restart. If the Tekla seen at startup is gone but
  the same version runs under another session or instance name, the server aligns to it before
  the first connection. It only refuses on evidence; Tekla 2024+ (no named pipes) is not guarded
  yet.
- **A lost Tekla connection reached agents as a bare remoting error in every tool except
  `tekla_get_connection_info`.** Any tool failing with a `RemotingException` or a failed Tekla
  type initializer now carries the same cause + action + channel state (the Tekla process behind
  the connection is gone → restart the MCP server). "Not connected" also says when Tekla DOES
  publish the channel — a dead client, only a restart helps — instead of asking whether Tekla
  is running.
- **The drawing list tools answered `[]` when there was no connection**, which reads as "there
  are no drawings": `tekla_list_drawings`, `tekla_get_selected_drawings`,
  `tekla_list_drawing_views`, `tekla_list_drawing_objects`, `tekla_get_selected_drawing_objects`
  and the summary/issue tools built on them. They now fail with the connection error; reading past
  the connection stays best-effort as before. The same for `tekla_list_grids` (and
  `tekla_resolve_point` / the grid-based generators built on it), found during the reconnect
  acceptance: without Tekla it answered `[]`, i.e. "this model has no grids".
- **Grids on the live backend were partly invented.** Labels were generated by convention
  (1, 2, 3 / А, Б, В) instead of read from `Grid.LabelX/LabelY`, every grid was placed at the global
  origin, and plain X/Y values were read as absolute positions although Tekla stores spacings.
  Model 3219 has a second grid at (−4950, −7250, −260) whose axes `tekla_resolve_point` would have
  put metres off. Grids now use the real labels, each grid's own coordinate system, Tekla's
  semantics (X/Y spacings, Z absolute levels) and, for repeated labels, a pair from the same grid —
  shared by both backends in `TeklaMcp.Core.Geometry.GridMath`.
- **Script escape hatch dead on Tekla 2025 (issue #15).** `tekla_check_csharp` /
  `tekla_run_csharp` failed EVERY script with `CS0009` because the reference set is globbed from
  `Tekla.Structures*.dll` and Tekla 2025 ships a native `Tekla.Structures.Native.DbvDatabase.dll`
  there. `MetadataReference.CreateFromFile` accepts such a file without complaint — the error
  only surfaces at compile time, so the existing `try/catch` never fired. References are now
  admitted only when the PE image carries managed metadata and an assembly manifest (checked
  with `PEReader`, the assembly is never loaded); on a Tekla 2023 bin that check agrees with
  `AssemblyName.GetAssemblyName` for all 374 DLLs (95 native).
- **`string.Split(...)` no longer trips the script mutation policy.** `Split` was in the
  mutating-member list for `Operation.Split`, which the `Operation` token already catches, so
  the only thing the bare name ever did was reject ordinary string parsing with
  «Script uses mutating members (Split)» and force scripts to hand-roll a tokenizer.
  `SplitSlab` stays listed.
- **Banned identifiers used as your own declarations now say so.** A local function or variable
  named `Process` is still rejected — the check is syntax-only and cannot tell it apart from
  `System.Diagnostics.Process` once the name is in scope — but the message now says "reserved
  capability name … rename it" instead of accusing the script of reaching for process access.
- **Write results echoed the in-memory object instead of the committed model.** `ModifyParts`
  and `CreateConnections` mapped the object they had just written, so the tool answered with
  values the model did not agree with — a `tekla_modify_part` preview showed
  `rotation=TOP, rotationOffset=180` where the database held `BELOW/0`. Both now re-select every
  committed object by GUID after `CommitChanges()` and map that. (The underlying behavior is
  Tekla canonicalizing `Position` on commit — the orientation was always correct, but the
  mismatch made agents retry writes that had in fact succeeded.)
- **Connection `UpVector` writes were silently discarded.** Verified live: with
  `AUTODIR_BASIC`, `Modify()` returns true and Tekla recomputes the vector from the members;
  the identical write under `AUTODIR_NA` persists. `ModifyConnections` switches to `AUTODIR_NA`
  whenever an explicit vector is supplied without a caller-named mode, and the connection tools
  warn when a caller pins a non-NA mode *and* passes a vector.
- **`tekla_run_csharp` could return invalid JSON when a returned value failed half-way.** A
  member whose lazy value (LINQ over model objects, a Tekla enumerator) threw after its first
  items kept the written fragment in front of the error marker — `{"Items":[1"<threw: …>"}`.
  The member is now replaced as a whole by `"<threw: …>"`.
- **Script escape hatch dead on Tekla 2021 with `TEKLA_BIN_DIR` at `nt\bin` (DEV-005 field
  report).** Connecting and reading worked, but `tekla_check_csharp` could not resolve
  `Tekla.Structures.Model`, `Geometry3d`, `Filtering` or `TeklaStructuresInfo`: script references
  were taken ONLY from the resolver's folder whenever it held any `Tekla.Structures*.dll`, and
  2021's `nt\bin` holds seven unrelated ones (the API is in `nt\bin\plugins`; the connection bound
  the core API from the GAC). Script references now start from the Tekla assemblies the server has
  actually loaded, the folder only adds what is missing, and duplicates and other Tekla years are
  rejected. `tekla_check_csharp` returns `referenceSummary` plus every reference with version,
  path and the reason it was used or left out; a compile without the core API says it is an
  installation problem, not a script error. Reproduced and verified on a Tekla 2021 install.
- **Open API folder detection.** `TEKLA_BIN_DIR` may point at the API folder, its parent or the
  install root, and a value without `Tekla.Structures.Model.dll` is ignored with a warning
  instead of being trusted. The process probe understands 2021's `nt\bin\plugins` and prefers
  the Tekla whose version matches the build (a 2021 build next to a running 2023 used to report
  "wrong build"). The registry fallback now reads the key current installs actually write,
  `SOFTWARE\Trimble\Tekla Structures\<version>\setup` — the legacy key it probed does not exist
  there.
- **Tool errors carry their cause.** The MCP SDK sends only "An error occurred invoking '…'." for
  every exception except `McpException`, so e.g. the lost-connection diagnostics built by the
  backend never reached the agent (DEV-005: `tekla_get_model_summary` "general tool error" after
  a Tekla restart). A call-tool filter now returns the flattened exception text.
- **Tekla 2024+ builds broke their own connection when an older Tekla ran alongside.** The
  channel fix-up aligned to the pipes of ANY Tekla version and wrote 2021–2023-style names
  (`{Assembly}-{session}:{version}`) into the 2024+ Remoters. Those use Trimble.Remoting and name
  their channels `{Assembly}-{Product}-{SESSIONNAME|Console}:{FileVersion}`, so the proxies were
  poisoned on first use. 2024+ builds are now never aligned — they name their channels
  themselves — and `TEKLA_MCP_CHANNEL` on 2024+ patches exact names without touching
  `SESSIONNAME`. From decompiled 2024–2026 assemblies; no 2024+ install was available to run it
  live.
- **2021–2023 builds no longer align to another Tekla version's session.** With only a different
  Tekla running, the server used to adopt that Tekla's session suffix and stop aligning for the
  rest of the process. It now waits for its own version's pipes.
- **"Wrong build" stuck for the process lifetime.** The resolver kept a mismatched Open API folder
  and re-probed only while none was set. It now re-probes on a mismatch. It also no longer throws
  from `AssemblyResolve`: the CLR caches such an exception for the AppDomain and never asks again
  (verified on .NET Framework 4.8), so one bind during a mismatch used to break Tekla until a
  restart. The backend is constructed only after the version check passes
  (`TeklaBackendFactory`), because a failed static initializer is cached the same way; every tool
  call then reports the plain "wrong build" message instead of a type-load error.
- **`tekla_run_csharp` description: `GetAllObjectsWithType(System.Type[])` exists** (2021
  included). The description used to say there is no multi-type overload; the per-type chain stays
  the recommended, measured path.

### Known limitations

- **Tekla 2024, 2025 and 2026 are built but untested — testers and issue reports wanted.** The
  maintainers have no 2024+ install. Those versions use Trimble.Remoting instead of named pipes,
  so the connection guard and the reconnect after a Tekla restart are not active there (a lost
  connection still needs a server restart), and the channel handling is based on decompiled
  assemblies only. If you run 2024+, please [open an issue](https://github.com/tempalg1n/tekla-mcp-server/issues)
  with the `tekla_get_connection_info` output and the server's stderr — `tekla_report_gap`
  drafts one.
- Verified on live Tekla only where the entries above say so. Still to be run live with this
  release: the reconnect on Tekla 2021, the `unknown` write outcome, `tekla_set_udas_from_file`
  with `apply=true`, `tekla_get_part_solid`, `tekla_save_model` / `tekla_open_model`,
  `tekla_create_component` with a real plugin, UDA definitions with `details=true`, and the
  drawing-view coordinates of `tekla_get_part_curve_geometry` (see [docs/backlog.md](docs/backlog.md)).
  The Tekla 2025 script fix (issue #15) awaits the reporter's confirmation.
- UDA writes report their outcome more coarsely than part and connection writes: a `Modify()`
  after `SetUserProperty` is not checked, and the single/by-filter UDA tools do not commit
  (backlog §4).
- Choosing between several running Tekla instances of one version is not implemented yet: the
  server binds to one and never switches to another by itself.

## [0.7.0] - 2026-07-23

First-class tools for the three biggest gaps observed in a real end-to-end modeling session:
IFC/reference geometry, beam Position, and custom Connections. The same release adds batched
beam creation, explicit native-geometry helpers, a broad first-class Drawing API surface, and
a hardened `tekla_run_csharp` workflow so routine modeling and drawing work no longer depends
on ad-hoc scripts.

The v0.7.0 tag also carried the fixes for this release's first two field reports —
`tekla_create_beam` failing on apply with a `Tekla.Structures.ModuleManager` type-initializer
exception, and `tekla_get_reference_geometry` unable to deliver world geometry for IFC overlay
objects. They were listed as unreleased until 0.8.0 and are recorded here under **Fixed**
and at the end of **Added**.

### Added

- `tekla_get_reference_geometry` — selected or integer-ID-addressed
  `ReferenceModelObject` metadata and geometry: external/IFC GUID, entity/object type,
  `OverallWidth`/`OverallHeight`, reference model source, world AABB, capped face polygons and
  capped custom attributes. Reference objects no longer rely on their commonly empty Tekla GUID.
- First-class part Position (`Plane`, `Rotation`, `Depth` and all offsets) in
  `ModelObjectInfo`, `PartSpec` and `PartModification`.
  - `tekla_create_beam` and `tekla_modify_part` accept explicit Position fields.
  - `matchPositionGuid` copies the complete Position from an exemplar before explicit overrides.
- Real connection/component primitives:
  - `tekla_list_connections(partGuid)` reads exact Unicode name/number, primary/secondaries,
    `UpVector`, auto-direction and status.
  - `tekla_create_connection` creates system/custom connections with optional attributes file.
  - `tekla_copy_connection` copies identity/orientation from an existing connection.
  - Component writes commit pending geometry once before resolving GUIDs, avoiding the common
    freshly-created-part insertion race.
- `tekla_create_beams` — structured, capped batch creation (up to 200 beams per call).
- `tekla_get_solid_bbox` — explicit native-part solid bounding-box helper.
- `tekla_list_control_lines` — ControlLine start/end coordinates.
- `tekla_get_api_reference_status` — explicit offline-reference availability/setup diagnostics.
- `tekla_check_csharp` — policy-check and compile the exact escape-hatch source without live
  execution; returns a stable SHA-256 and detected mutating API members so scripted writes can
  be verified before user approval.
- Drawing-list discovery and QA:
  - `tekla_get_drawing_status`, `tekla_get_active_drawing`, `tekla_list_drawings`,
    `tekla_get_selected_drawings`, `tekla_get_drawing_summary`, and
    `tekla_find_drawing_issues`.
  - `tekla_get_drawing_model_objects` returns full model ID/ID2/GUID identifiers represented by
    one drawing.
- Drawing-editor discovery:
  - `tekla_get_drawing_sheet` returns active-sheet paper dimensions/origins and the configured
    layout size/mode so agents can place views and sheet annotations inside known bounds.
  - `tekla_list_drawing_views` returns paper frames, scale, restriction box, coordinate systems,
    and best-effort DrawingInternal ID/ID2 values.
  - `tekla_list_drawing_objects`, `tekla_get_selected_drawing_objects`, and
    `tekla_select_drawing_objects` cover type/view/model GUID/text filters, geometry, UDAs, and
    editor selection.
- Preview-by-default drawing lifecycle/output:
  - open/save/close and batch create/modify/delete;
  - assembly, single-part, cast-unit, and GA drawings plus saved AutoDrawing rules;
  - issue/unissue/update, automatic view placement, and PDF export.
- Preview-by-default active-drawing content editing:
  - front/top/back/bottom/3D, straight/curved section, and detail views;
  - GA model views from explicit global view/display coordinate systems and a restriction box;
  - text, line, rectangle, circle, arc, polyline, polygon, revision cloud, and symbol graphics;
  - straight/angle/radius/radial/orthogonal curved dimensions, object marks, and level marks;
  - batch object creation plus text/relative-move/visibility/attribute edits, deletion, and
    merge/split operations for compatible marks.
- Explicit drawing coordinate-space contract: view-local, global-model-to-view transformation,
  and sheet/paper millimetres.
- Mock coverage for drawing discovery, preview/apply state, Position merge/copy, reference
  geometry, connections, scripting hardening, and API-reference status (79 tests total).
- The v0.7 MCP surface contains 100 registered tools, 51 of them drawing-specific.
- **IFC placement fallback in `tekla_get_reference_geometry`.** When the Tekla API cannot
  deliver reference-object geometry (the reported case for IFC overlay windows), the server
  now parses the reference IFC file itself: resolves the `IFCLOCALPLACEMENT` chain by IFC
  GlobalId, applies the project length unit and the reference-model insertion
  (Position/Scale/Rotation), and returns world placement `placementOrigin` +
  `placementX/Y/ZAxis` (GLOBAL mm, `placementSource: "ifc-file"`), plus
  `OverallWidth`/`OverallHeight`, entity and name when Tekla did not provide them. If no
  exact face AABB is available, an estimated AABB is derived from placement + overall
  dimensions and labeled `aabbSource: "ifc-placement-estimate"` (exact face AABBs are
  labeled `"tekla-faces"`). Agents no longer need to parse IFC files manually.
- `tekla_get_reference_geometry` accepts `externalGuids` — address reference objects
  directly by IFC GlobalId (e.g. `0VZkpIecn7$9mG$7iL8u45`) via
  `ReferenceModel.GetReferenceModelObjectByExternalGuid` where the Tekla version provides
  it.

### Changed

- `TeklaMcp.Tekla` now references the version-matched `Tekla.Structures.Drawing` package/assembly
  for every per-Tekla build (2021 baseline through 2026).
- `ModelObjectInfo` now maps part Position, selected reference-object semantic summary, and
  ControlLine coordinates.
- Type-prefiltering now recognizes `ControlLine` and `ReferenceModelObject`.
- `WriteResult` can return created integer IDs and component previews.
- Mock part previews no longer consume IDs or expose fake committed GUIDs.
- Drawing model-object links are bounded and paginated; summaries report truncation. Drawing
  deletion refuses an empty scope, object/view IDs fail closed, and PDF/enum inputs are
  validated instead of silently selecting defaults.
- `tekla_run_csharp` now compiles against every installed managed `Tekla.Structures*.dll`
  (Drawing/Dialog included when present), while Drawing stays an explicit script alias to avoid
  `Part`/`View` ambiguity. Script results expose honest execution-attempt semantics and
  partial-mutation warnings; `Print` storage is private and total-size capped, return values are
  serialized inside the execution deadline, and truncated results remain valid JSON.

### Fixed

- **Drawing-object enumeration died on non-serializable objects (e.g. `DetailMark`).**
  After a detail view was created, every `tekla_select_drawing_objects` /
  `tekla_list_drawing_objects` call on that drawing failed with
  `SerializationException: DetailMarkSymbolAttributes … is not marked as serializable` —
  Tekla's remoting channel cannot materialize a `DetailMark`, and one faulting object killed
  the whole enumeration. Drawing-side enumerators now skip objects that fault during
  `MoveNext()` (bounded retries, so a stuck enumerator cannot spin forever). Found live on
  Tekla 2023 while smoke-testing the v0.7.0 drawing layer.
- **`tekla_get_reference_geometry`: duplicate-key crash reading IFC custom attributes.**
  Tekla's own `Operation.GetReferenceModelObjectCustomAttributes` builds a `Dictionary` from
  `"key;value"` remoting rows with `Dictionary.Add`, so an IFC object carrying the same
  attribute name twice (e.g. one property in several psets) threw «Элемент с тем же ключом
  уже был добавлен» and no custom attributes were returned. The backend now replays the same
  internal remoting sequence (confirmed by decompiling Tekla 2023) with duplicate-tolerant
  parsing, falling back to the public wrapper on Tekla versions where the internal surface
  differs. Verified live: 24 attributes (psets, Qto, window style) for the field-report
  window instead of the error.
- **`tekla_get_reference_geometry`: IFC fallback could not read Tekla's `.ifczip` cache.**
  The active revision copy of a reference model (`ReferenceModel.ActiveFilePath`) usually
  points into `DataStorage\ref\<hash>.ifczip` — a zip holding the `.ifc`. The parser read it
  as STEP text, found nothing and reported «Entity with GlobalId … not found». `.ifczip` /
  `.zip` archives (detected by content, not extension) are now unpacked transparently, every
  existing on-disk copy (cache first, then `Filename`, absolute or model-relative) is tried
  until the GlobalId resolves, and files held open by Tekla are shared correctly.
- **`tekla_get_reference_geometry`: placements scaled ×1000 for Renga IFC4 files.** The
  project length unit is the `LENGTHUNIT` referenced from `IFCUNITASSIGNMENT`, but the file
  may declare additional auxiliary length units (Renga: project `MILLI METRE` + bare `METRE`
  later); last-declaration-wins picked the wrong one and scaled every coordinate ×1000. The
  assignment-referenced unit now wins. Verified live against the field-report window
  `0VZkpIecn7$9mG$7iL8u45` in `3219-АР.ifc`: `placementSource: "ifc-file"` origin and the
  `ifc-placement-estimate` AABB match the exact `tekla-faces` AABB.
- **Writes failing with «Инициализатор типа "Tekla.Structures.ModuleManager" выдал
  исключение» while reads work.** Root cause (confirmed by decompiling the Tekla
  assemblies): every Open API channel name is `{Assembly}-{SESSIONNAME}:{version}`, and an
  MCP server launched by an MCP client usually has no `SESSIONNAME` environment variable —
  so the Model channel was aligned (issue #7 fix) but the BASE `Tekla.Structures` channel,
  which every `Insert`/`Modify` touches through `ModuleManager`, was not.
  `TeklaRemotingChannel.Align()` now derives the session suffix from the published pipes,
  sets `SESSIONNAME` for the server process and aligns all three channels (base, Model,
  Drawing). Write-path proxies are additionally warmed up right after the first successful
  connection, when the channels are known-good, instead of lazily inside the first write.
- **Opaque wrapper errors.** «Адресат вызова создал исключение» /
  «Инициализатор типа … выдал исключение» are never reported as-is anymore: every error
  surfaced by the Tekla backend goes through `ErrorText.Flatten`, which unwraps
  `TargetInvocationException` / `TypeInitializationException` / `AggregateException` chains
  and keeps the real cause (e.g. the failing remoting channel name) visible.
- **MCP protocol protection.** The Tekla Open API writes "Connection failed : …" to stdout
  when a remoting channel fails; `Console.Out` is now routed to stderr so a Tekla connection
  failure can no longer corrupt the MCP stdio framing.
- **Total apply-failures are now protocol errors (`isError=true`).** A write tool that was
  asked to commit (`apply=true`) but wrote nothing while reporting per-item errors now
  raises an MCP tool error with the flattened error list, instead of returning a
  normal-looking result with `createdCount: 0`. Previews and partial successes are
  unchanged. (The requested `tekla_create_beams_batch` already exists as
  `tekla_create_beams` — up to 200 beams in one commit.)

### Known limitations

- Reference faces use the version-common
  `ModelInternal.Operation.GetReferenceModelObjectFaces(Identifier)` API. Signatures compile
  across the supported matrix, but geometry/metadata still needs live validation on rotated,
  scaled and base-point IFCs and across exporters.
- Arbitrary custom-connection attributes cannot be enumerated reliably by the Tekla API;
  `tekla_copy_connection` copies identity/orientation and accepts an `attributesFile` for the
  parameter set.
- `tekla_replicate_detail` is intentionally deferred until the new Position/Connection
  primitives have been validated on live models.
- Generated Tekla API documentation is still not redistributed (Trimble content);
  `tekla_get_api_reference_status` now makes missing setup explicit.
- The v0.7 drawing implementation is signature-checked against the common 2021 API surface but
  has not yet been validated against a live Windows drawing editor. DrawingInternal
  drawing/view/object IDs are best-effort; keys fall back to public drawing properties, and
  enumeration indices must be re-read after structural edits.
- Drawing creation/update/printing and view/object edits inherit Tekla editor preconditions.
  AutoDrawing rules, saved attribute files, printers/PDF paths, drawing UDAs, and exact
  coordinate behavior remain environment-dependent until live validation.
- Complex drawing-object geometry is best-effort: straight/radius/curved dimension sets,
  level marks, symbols and model-linked parts may expose only identity and bounding boxes.

## [0.6.0] - 2026-07-08

Two big ones: releases are now **per-Tekla-version builds** (download the zip matching your Tekla — no more GAC lottery), and agents get a **policy-checked C# scripting escape hatch** for Open API capabilities that have no dedicated tool yet.

### Changed

- **Per-Tekla-version release builds replace the universal build** ([#11](https://github.com/tempalg1n/tekla-mcp-server/issues/11)). Releases now ship one zip per supported Tekla version — `TeklaMcp.Server-vX.Y.Z-tekla2021.zip` … `-tekla2026.zip` (plus the unchanged net8.0 mock zip); download the one matching your Tekla. The universal single-exe scheme proved unreliable: redirect-based GAC avoidance is incompatible with every load API usable from `AssemblyResolve`, and without redirects a stale GAC copy at the compile baseline silently hijacked the bind ([#7](https://github.com/tempalg1n/tekla-mcp-server/issues/7)). `TeklaAssemblyResolver` is now policy-free: it locates the installed Tekla's `bin`, verifies the DLL major version matches the version the build was compiled for, and `Assembly.LoadFrom`s the DLLs — on a mismatch every Tekla operation fails fast with a "wrong build for this Tekla version" message naming the right zip. A stale different-version GAC copy can no longer hijack a bind (strong-named binds need the exact version), and `Assembly.Location` is real again. Building from source now takes `-p:TeklaVersion=<NuGet version>` matching your Tekla; CI compiles the whole version matrix.

### Added

- **C# scripting escape hatch** — agents can now cover Tekla Open API capabilities that have no dedicated tool yet:
  - `tekla_run_csharp` — run a short C# script against the live model (Roslyn scripting; Tekla namespaces pre-imported; `Print(...)` for output; the script's last expression is returned as JSON). Pipeline: syntax-level safety policy → compile → execute, with every failure reported back so the agent can self-correct.
  - `tekla_search_api` / `tekla_get_api_doc` — offline keyword search and full type pages over the locally generated Tekla Open API reference (`tools/TeklaApiDoc` output; `TEKLA_MCP_API_REF_DIR` to relocate), so agents verify signatures instead of guessing them.
  - Safety: scripts are **read-only by default** — mutating members are rejected unless the call passes `allowMutations=true`, which the agent is instructed to set only after showing the user the script and getting their explicit go-ahead (changes tagged with the `MCP_ORIGIN` UDA where practical; Tekla Ctrl+Z undoes them). No file/network/process/reflection/thread/`Console` access, no `#r`/`#load`, hard timeout (60 s default), capped output.
  - The mock backend validates + compiles scripts (point `TEKLA_MCP_SCRIPT_REF_DIR` at extracted Tekla DLLs) but never executes them; execution happens only on the real net48 backend.
  - New `src/TeklaMcp.Scripting/` project (netstandard2.0, Tekla-free) and a `tests/TeklaMcp.Tests` xUnit suite (policy, JSON rendering, reference search, mock pipeline).
- Server instructions now describe the escalation ladder: dedicated tools → script escape hatch (with signature verification) → `tekla_report_gap` for anything recurring.

### Fixed

- **Live Tekla startup crash (StackOverflow) on assembly resolve**: `TeklaAssemblyResolver` now byte-loads the Tekla assemblies into the default context (with a cache and re-entrancy guard) instead of `LoadFile`, the broken 2999.9.9.9 binding redirects are gone from `App.config`, and Tekla-touching initialization moved out of the type initializer into lazy `EnsureTeklaReady()`. Verified against live Tekla 2023.
- Follow-up hardening of that fix: the resolver cache is thread-safe (script execution binds on its own thread); remoting-channel alignment retries until Tekla publishes its pipes and the resolver re-probes for the Tekla bin on demand, so "start server first, open Tekla later" connects without a restart; a stale-GAC bind logs a loud stderr warning; and `tekla_run_csharp` compiles against the DLL files in the resolver's bin directory — byte-loaded assemblies have an empty `Assembly.Location`, which would have silently dropped the Tekla references from script compilation.
- Anti-GAC binding redirects were briefly restored and then **removed for good**: on .NET Framework `Assembly.Load(byte[])` applies binding policy, so the `2999.9.9.9` redirect makes the resolver's own loads circular (FileNotFound/StackOverflow — verified live). That failure mode is closed for good by the per-Tekla-version builds above ([#11](https://github.com/tempalg1n/tekla-mcp-server/issues/11)).

## [0.5.0] - 2026-07-07

Reliability and scale: the live server now connects to Tekla setups that publish a non-default Open API channel (and ignores stale GAC assemblies), and whole-model tools are fast enough for 400k+-object models. Plus a formal gap-reporting affordance for agents.

### Added

- MCP **server instructions** that tell connecting agents to do the work with the provided tools and to report missing functionality instead of scripting around it or fabricating data.
- New tool `tekla_report_gap` — lets an agent formally report a missing capability / insufficient data; returns a ready-to-file GitHub issue draft (title + body), logs the request locally, and points to the issues URL (configurable via `TEKLA_MCP_ISSUES_URL`). The server never files issues itself.
- `tekla_get_model_summary` options for huge models: `includeWeights=false` skips the per-part weight lookup; `maxObjects` caps the scan (the result is then marked `truncated`) ([#5](https://github.com/tempalg1n/tekla-mcp-server/issues/5)).

### Changed

- **Large-model traversal is dramatically faster** ([#5](https://github.com/tempalg1n/tekla-mcp-server/issues/5); ~420k-object models previously took ~10 min to count and dropped the MCP connection on summary):
  - `AutoFetch` is enabled on every Tekla object enumeration — object data is fetched in batches instead of one remoting round-trip per property read.
  - Scans filter on cheap direct properties first (`MapBasic`) and read report properties / solids (`Enrich`) only for objects actually returned; `GetSolid()` — the most expensive call — is no longer executed for every object in the model.
  - New `ITeklaModelService.CountObjects`: `tekla_count_objects` no longer materializes DTOs; a completely unfiltered count uses the enumerator size and returns instantly.
  - `tekla_get_model_summary` streams cheap reads (type, class, profile, material + optional `WEIGHT`) instead of fully mapping every object.
  - Queries filtering on a known type (`Beam`, `PolyBeam`, `ContourPlate`, `Grid`) pre-filter at the Tekla API level via `GetAllObjectsWithType`.

### Fixed

- **Live connection to Tekla whose Open API channel is published under a non-default name** (e.g. `Tekla.Structures.Model-Console:2023.0.0.0`, seen with Tekla 2023 SP7 — [#7](https://github.com/tempalg1n/tekla-mcp-server/issues/7)). Before the first `Model()` the server now probes the machine's named pipes and aligns the client channel with the one Tekla actually publishes (`TeklaRemotingChannel`); override with the `TEKLA_MCP_CHANNEL` env var.
- **Stale Tekla assemblies in the GAC no longer break the universal build** ([#7](https://github.com/tempalg1n/tekla-mcp-server/issues/7)). If the compile-baseline Tekla version (2021) was installed in the GAC, .NET bound to it silently and the server spoke the wrong protocol to a newer running Tekla. `App.config` now redirects `Tekla.Structures`/`Tekla.Structures.Model` to an unreachable version so every bind goes through `TeklaAssemblyResolver`, which always supplies the running Tekla's DLLs.
- "Not connected" errors now include diagnostics: the client channel name, the loaded Tekla API version and its path, and the `Tekla.Structures.Model-*` pipes published on the machine.

## [0.4.0] - 2026-06-22

Multi-version support: one **universal** live build works with any installed Tekla (2021+), so users and contributors no longer pick a version at build time. Plus a cross-platform generator for an offline Tekla Open API reference.

### Added

- **Universal multi-version Tekla support.** One live build now works with any installed Tekla (2021+): it compiles against a baseline API and loads the Tekla DLLs from the running Tekla at runtime (`TeklaAssemblyResolver`), so no per-version artifact or download is needed. The server auto-detects the running Tekla (override with the `TEKLA_BIN_DIR` env var). Build overrides: `-p:TeklaVersion=` (compile baseline) and `-p:TeklaBinDir=` (local install).
- `tools/TeklaApiDoc` — cross-platform generator (metadata-only via `MetadataLoadContext`) that emits a grep-friendly Markdown reference of the Tekla Open API for offline signature verification. Output (`reference/`) is git-ignored. Developer/agent aid; no change to the server.

### Changed

- `docs/tekla-api-notes.md` now points to the local API reference and marks the write-path API calls as signature-verified (runtime behavior still to confirm on a live model)

## [0.3.0] - 2026-06-22

First release with **write** capability: agents can now create, edit and delete model objects — preview-by-default with `apply=true` to commit, and `MCP_ORIGIN` tagging for traceability. Adds geometry/grid resolution, parametric generators, and "find & fix" tools for columns.

### Added

- **Write operations (create / edit / delete), preview-by-default with `apply=true` to commit; created/modified objects tagged with the `MCP_ORIGIN` UDA:**
  - Geometry/grids: `tekla_list_grids`, `tekla_resolve_point` (translate axis labels like `1`/`Д` + elevation into coordinates)
  - Primitives: `tekla_create_beam`, `tekla_create_column`, `tekla_create_plate`, `tekla_modify_part`, `tekla_swap_handles`, `tekla_delete_objects`
  - Generators: `tekla_generate_frame`, `tekla_create_column_grid`, `tekla_create_beam_between_grids`
  - Fixers: `tekla_straighten_columns` (re-plumb crooked columns), `tekla_fix_column_handles` (re-orient flipped columns)
  - Core: `ITeklaModelService.GetGrids/ResolvePoint/CreateParts/ModifyParts/DeleteObjects` and new DTOs (`PartSpec`, `PartModification`, `WriteResult`, `Point3D`, `GridLineInfo`, `PointResult`)
- Grid coordinate parsing supports repeat syntax (e.g. `4*6000`) for more robust axis resolution

## [0.2.2] - 2026-06-22

Capability expansion: assembly analytics, a model-quality (QA) check battery, a generic property reader, table export, and a `useSelection` scope switch across the query/analytics tools.

### Added

- New tool `tekla_get_properties` — read any named properties (report properties, UDAs, or built-ins like `VOLUME`/`AREA`/`WEIGHT`) for an object by GUID, without a dedicated tool per field
- New tool `tekla_export_objects` — export filtered objects as a CSV or Markdown table (bill-of-materials handoff)
- New tool `tekla_list_assemblies` — assembly marks (`ASSEMBLY_POS`) with part count and total weight per mark
- New tool `tekla_count_assemblies` — count distinct assembly marks (unique assembly types)
- New tool `tekla_get_assembly_parts` — list all parts sharing a given assembly mark
- New tool `tekla_find_modeling_issues` — QA battery (missing material/profile/class, zero weight, not-numbered) grouped with sample GUIDs
- `useSelection` scope switch on query/analytics tools to operate on the current Tekla UI selection instead of the whole model
- `assembly` group key for `tekla_group_weight_by` and `tekla_list_distinct_values`
- Core: `ITeklaModelService.GetProperties`, `ObjectQuery.UseSelection`, and a new `QaReport` DTO

### Changed

- Tekla and Mock backends route filter-based scans (`FindObjects`, `SelectObjects`, `SetUdas`) through a shared source selector so every filter tool honors `useSelection`

## [0.2.1] - 2026-06-19

Patch release focused on improving `tekla_select_objects` usability for agent workflows.

### Added

- `tekla_select_objects` now accepts `guidIn` (comma/semicolon/newline separated list of GUIDs) for explicit object allow-list selection

### Changed

- `tekla_select_objects` description now explicitly documents UDA/attribute-capable filtering
- Object query pipeline in both Mock and Tekla backends now honors GUID allow-list filtering, enabling deterministic selection passes after discovery

## [0.2.0] - 2026-06-19

Major MCP capability expansion focused on attribute discoverability, spatial context, and profile connection analytics.

### Added

- New tool `tekla_find_attributes_by_value` to discover likely attribute names from a known value (for cases like `BK1`)
- New tool `tekla_analyze_profile_connections` to estimate unique connection/node types for a profile using beam-end proximity
- Generic attribute filters in query/workflow tools (`attributeName`, `attributeEquals`, `attributeContains`)
- Generic UDA + report property lookup support in `ITeklaModelService` backends
- New core DTOs for attribute match results and profile connection summaries

### Changed

- `ModelObjectInfo` now includes spatial data (`Center*`, `Start*`/`End*`, `Min*`/`Max*`) so agents can reason about coordinates
- `tekla_find_objects`, `tekla_count_objects`, `tekla_sum_weight`, `tekla_group_weight_by`, `tekla_list_distinct_values`, and `tekla_select_objects` now support UDA + generic attribute filtering
- Mock model now provides deterministic geometric coordinates and sample UDA values (including `RU_FN1_MRK=BK1` on columns)
- Tekla backend mapping now reads beam endpoints and solid bounding boxes (best effort, with graceful fallback)

## [0.1.1] - 2026-06-19

Recommended public release. Adds open-source documentation and project polish that were not included in v0.1.0.

### Added

- MIT [LICENSE](LICENSE)
- [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/releasing.md](docs/releasing.md)
- English [README.md](README.md) as the primary documentation
- Russian [README.ru.md](README.ru.md) as a secondary translation
- CI status badge in README

### Changed

- Rewrote project documentation for GitHub open-source audience
- [AGENTS.md](AGENTS.md), [docs/architecture.md](docs/architecture.md), and [docs/tekla-api-notes.md](docs/tekla-api-notes.md) cleaned up and aligned with public release
- Updated `.csproj` comments to remove internal dev-machine references

### Removed

- `TeklaMcp.Mac.slnf` (platform-specific solution filter no longer needed in public docs)

## [0.1.0] - 2026-06-19

Initial tagged release. Core MCP server and release automation.

### Added

**MCP tools (15):**

- `tekla_get_connection_info` — connection status and active backend
- `tekla_get_model_summary` — model-wide object count, weight, and breakdowns
- `tekla_list_objects` / `tekla_find_objects` — list and search with filters
- `tekla_get_object_by_guid` — single object lookup
- `tekla_get_selected_objects` — read current Tekla UI selection
- `tekla_analyze_by_material` — material breakdown (count + weight)
- `tekla_count_objects` / `tekla_sum_weight` — filtered count and weight sum
- `tekla_group_weight_by` / `tekla_list_distinct_values` — grouped analytics
- `tekla_select_objects` — programmatic UI selection by filter
- `tekla_get_object_udas` — read user-defined attributes
- `tekla_set_object_udas` / `tekla_set_udas_by_filter` — UDA writes with preview-by-default (`apply=false`)

**Architecture:**

- `ITeklaModelService` abstraction with Mock and Tekla backends
- Multi-target server: `net8.0` (mock, no Tekla) and `net48` (live Tekla on Windows)
- MCP stdio transport via the official C# SDK

**Release infrastructure:**

- GitHub Actions CI and automated release workflow
- Issue and pull request templates
- `CHANGELOG.md` and release notes template

### Notes

- Tekla NuGet packages pinned to `2023.0.0` for tested environments
- UDA write tools require explicit `apply=true` to modify the model
- Not affiliated with Trimble or Tekla Structures

[Unreleased]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.10.0...HEAD
[0.10.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.9.1...v0.10.0
[0.9.1]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.9.0...v0.9.1
[0.9.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.8.1...v0.9.0
[0.8.1]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.8.0...v0.8.1
[0.8.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.2.2...v0.3.0
[0.2.2]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.2.1...v0.2.2
[0.2.1]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/tempalg1n/tekla-mcp-server/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/tempalg1n/tekla-mcp-server/releases/tag/v0.1.0
