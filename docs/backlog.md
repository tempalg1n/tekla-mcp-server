# Backlog — discussed and deferred

Work that was analysed and consciously postponed, with enough of the findings to pick it up
later without redoing the investigation. Each entry says what is verified and what is not.

State as of **v0.8.0 (released 2026-09-30)**. Most of the DEV-005 items below shipped in v0.8.0;
their findings stay here because the open remainder builds on them.

| § | Item | State after v0.8.0 |
|---|---|---|
| 1 | Reconnect after a Tekla restart | Shipped for 2021–2023. Accepted on Tekla 2023; **Tekla 2021 acceptance open** |
| 2 | Explicit Tekla instance selection | **Open** (not started) |
| 3 | Tekla 2024+ transport | **Open** — needs testers with a 2024+ install |
| 4 | Write outcomes | Shipped. **Open:** live run of `unknown`, exact PID with several instances, finer drawing/script outcomes, the UDA paths that cannot report `unknown` |
| 5 | Read tools for component development | Shipped. **Open:** the live run of each tool (see §5) |
| 6 | Smaller follow-ups | Shipped. **Open:** why orphaned servers lived |
| 7 | Found after the first write-up | Fixes shipped. **Open:** AutoFetch snapshot cost, `GetAllObjectsWithType(Type[])` timing, partial version-mismatch recovery |
| 8 | `tekla_analyze_by_material` is an unpaged whole-model scan | **Open** (found in the v0.8.0 release review) |
| 9 | `tekla_export_drawings_pdf` writes outside the file allow-list | **By design** (user's responsibility, warned); opt-in restriction possible later |
| 10 | Read-only mode: what it leaves out, how far its guard reaches | Shipped (annotations, `TEKLA_MCP_READ_ONLY`, `TEKLA_MCP_TOOLSETS`). **Open:** read-only scripting, a read-only view capture, the guard at the backend boundary |

The per-API verification ledger and the full list of live runs still pending are in
[docs/tekla-api-notes.md](tekla-api-notes.md) ("Live validation still pending").

---

## DEV-005 field report (Tekla 2021/2023) — discussed 2026-09-29

An agent developing a dependent (plugin) component — the KXMp Handrails project — hit repeated
server problems over several weeks and wrote them up (26 cases; the report and its evidence stay
with that project, not in this repo). Component UI bugs, the project's own external
inspector/writer tools, Windows screen automation (capture, UI Automation, focus) and disk access
were classified as not server issues and are out of scope here.

Done in the same round, shipped in v0.8.0 (see CHANGELOG):

- Script references on Tekla 2021, Open API folder detection, tool error text reaching the
  agent.
- Connection-failure diagnostics, server identity in `tekla_get_connection_info`,
  `expectedSha256` for `tekla_run_csharp`, script return-value truncation flag, catalog
  `Import*` members in the script policy.

The rest is below, most valuable first.

### 1. Reconnect after a Tekla restart without restarting the MCP client

**Status: shipped in v0.8.0 for Tekla 2021–2023; accepted on 2023, 2021 acceptance open; 2024+
not covered (§3).**

**Symptom.** After Tekla is closed and reopened on the same model, every tool fails with
`RemotingException: Failed to connect to an IPC port: The system cannot find the file
specified` until the MCP server process is restarted (seen on 2021 and 2023, several times).

**Findings** (decompiled 2021–2026 NuGet assemblies; probed read-only on a live Tekla 2023):

- `Model.GetConnectionStatus()` only checks `DelegateProxy.Delegate != null` — no round trip,
  so it keeps answering `true` after Tekla restarts. `DrawingHandler.GetConnectionStatus()`
  does a real round trip.
- The Open API client state is process-static: one
  `GenericDelegateProxy<ICDelegate, CDelegate>` per assembly
  (`TeklaStructuresInternal` / `ModelInternal` / `DrawingInternal` `.DelegateProxy`), holding a
  client-activated object created from `"ipc://" + Remoter.ChannelName`.
  `TeklaRemotingChannel.Align()` also runs once per server process.
- **A stale proxy is recoverable in-process:** create a fresh object with the public
  `Tekla.Structures.Internal.RemotingProxyHelper.CreateInstance<T>("ipc://" + channel)`
  (`T` = that proxy's `CDelegate`) and assign it through the public setter
  `GenericDelegateProxy<I, T>.Delegate` (the shipped code sets the static
  `{Asm}Internal.DelegateProxy.Delegate` property by reflection). Verified on live 2023 against a
  SIMULATED stale object (repeated three times), then against real Tekla restarts (acceptance
  below).
- **A poisoned proxy is not recoverable in-process:** if the first touch happens while the
  channel is not published, the static constructor fails and the CLR caches the
  `TypeInitializationException` for the process lifetime. Prevent it instead: check that the
  channel exists before the first touch and fail with a plain "not published" message without
  touching Tekla types.
- The field error ("cannot find the file" = the dialed pipe does not exist) points at the
  channel NAME changing between Tekla generations (see §2), not only at a stale object (the
  simulation gives "Requested service not found"). Check live which one happens. Partly answered
  by the 2023 acceptance: with a single instance, the restarted Tekla published the SAME channel
  name every time (the same-name reconnect worked in all three cycles), so the field error fits a
  call made while Tekla was down or still starting. A name change with several instances is still
  possible (§2).
- `DelegateProxy.Initialize()` exists only in some builds (not for Model/Drawing in NuGet
  2021.0.0 / 2023.0.1) — do not rely on it for 2021–2023.
- Public reset hooks that avoid reading the private `proxy` field (decompilation, untested):
  2021–2023 `CDelegateSetter.SetInstanceForUnitTesting(ICDelegate)` sets
  `DelegateProxy.Delegate`; 2024+ `CDelegateSetter.ResetInstance()` calls
  `DelegateProxy.Initialize()` (Model, Drawing and base assemblies).

**Plan.**

1. ~~Poisoning guard~~ — shipped in v0.8.0 for 2021–2023 (`TeklaRemotingChannel.EnsurePublished`,
   see `docs/tekla-api-notes.md`). On 2021 a poisoned Model client is a NULL delegate, not an
   exception (verified) — so step 3's recreate could also revive it, which widens what "poisoned"
   can mean here. Open: the positive half (server started with Tekla closed, first call after the
   model opens connects without a restart) is not verified live on 2021 or 2023.
2.–4. ~~Detect, recreate, never retry a write~~ — shipped in v0.8.0 (`ConnectModel` +
   `TeklaRemotingChannel.TryReconnect`, see `docs/tekla-api-notes.md` "Two different dead
   connections"). Deviations from the plan: the channel suffix is NOT re-derived — a reconnect
   goes to the same channel names only, because another name may be another Tekla (that stays
   §2); the Catalogs client is recreated too; the swap goes through `DelegateProxy.Delegate`, not
   `CDelegateSetter.SetInstanceForUnitTesting` (breaks catalogs, verified). Reads are not retried
   either: the check runs at the start of each call, before anything is read or written.
   Verified live on Tekla 2023 WITHOUT a restart (the swap, three rounds), then with real restarts
   (acceptance below). 2024+: not reconnected.

**Acceptance** (from the report): three normal restarts each of Tekla 2021 and 2023 with the MCP
server alive; the same model is reachable again without restarting the client; no write is
repeated blindly.

- **Tekla 2023 — passed 2026-09-30** (model 3219, one net48 server kept alive by a watcher that
  called `tekla_get_connection_info` + a read every 3 s): three close/reopen cycles 11:49–11:56,
  each "not running … call again" while closed (the guard refused, nothing dialed), then
  "reconnected (Tekla was restarted)" the moment the channel reappeared and `connected=True` on
  the same model. Known behaviour: the call that reconnects while Tekla is still opening the
  model waits for it (22–70 s measured) — a real MCP client may time out on that one call; the
  next one works. (Documented for users in the v0.8.0 CHANGELOG entry and release notes.)
- **Tekla 2021 — still open** (a v0.8.0 known limitation). Same procedure; also log whether the
  first `CreateInstance` after a restart needs the second attempt. The `TryReconnect` code comment
  still names both versions as its acceptance TODO.

### 2. Explicit Tekla instance selection

**Status: open (not started). v0.8.0 known limitation: with several instances of one Tekla
version the server binds to one and never switches.** What v0.8.0 already does around it: before
the first connection the guard re-aligns to whichever instance of the build's version publishes;
once connected, the reconnect (§1) and the guard refuse to adopt a channel under another
session/instance name ("possibly a DIFFERENT Tekla — restart the server"); write results carry the
Tekla PID when it can be told apart (§4), and `expectedModelPath` refuses a write aimed at another
model.

- Channel names are `{Assembly}-{SESSIONNAME}:{AssemblyVersion}`. A second or later Tekla of the
  same version appends its PID: `…-Console-<PID>:…` — the base `Remoter` static constructor does
  it when the plain name is already taken. From code reading; not yet verified with two live
  instances.
- `TeklaRemotingChannel.DeriveSessionSuffix` always takes the first suffix (the current
  `SESSIONNAME`, else ordinal order). With two Tekla 2023 open the server bound to the user's
  working model instead of the test model, and after that Tekla closed it kept dialing the
  closed channel.

**Plan.** List the published channels, map each suffix to a PID (`Console-<PID>`; the plain one
by elimination) and to its model path, and show the list in the connection info. Select an
instance explicitly (tool parameter or a pinned target) — switching reuses the §1 recreate.
Report `ambiguous` / `unreachable` instead of guessing. Before any write, re-check model path,
PID and process start time.

### 3. Tekla 2024+ transport

**Status: open — waits for testers.** v0.8.0 builds and ships 2024/2025/2026 zips, but nothing
connection-related has run on them: no connection guard, no in-process reconnect (a lost connection
needs a server restart), channel names from decompiled assemblies only.

2024–2026 use Trimble.Remoting (memory-mapped files and named kernel objects), not named pipes.
The channel is `{Assembly}-{ProductName}-{SESSIONNAME|Console}:{FileVersion}` and exists when
`EventWaitHandle.TryOpenExisting(channel + "$S")` succeeds (the guard's `TODO(windows)` in
`TeklaRemotingChannel.CheckChannel`). `Describe()` lists `\\.\pipe\` and therefore sees nothing on
these versions; `Align()` no longer touches 2024+ builds at all (fix shipped in v0.8.0, see
CHANGELOG). `DelegateProxy.Initialize()` plus `RemotingProxyHelper.DisposeService()` look like the
recreate path; the behaviour of a stale proxy after a restart is unknown — test on a live 2024+
before claiming support.

**Needs testers.** The maintainers have no 2024+ install, so this waits for field reports: README,
the v0.8.0 known limitations and the server's own 2024+ connection messages ask users of those
versions for issues (`tekla_report_gap` drafts one). The one 2024+ field source so far is issue
#15 (Tekla 2025, script references and curve geometry); nothing from v0.8.0 is confirmed there yet. What to ask a reporter for: the
`tekla_get_connection_info` output with Tekla running and after a Tekla restart, the server's
stderr, and whether `EventWaitHandle.TryOpenExisting("<model channel>$S")` sees the channel.

**Issue #17 (Tekla 2026.0.57099.0, 2026-09-30) — the first 2024+ connection report.** v0.8.0 could
not load the Open API at all: the 2026 install splits it over `bin` and `bin\Net48Runtime`
(details under "Tekla 2026 split layout" in `docs/tekla-api-notes.md`). With a local `codeBase`
workaround the reporter got `connected=true` and read-only calls on a real model — the first live
evidence that the 2024+ transport works without any alignment. The resolver fix is verified with a
harness and on 2021, not on 2026 itself: ask the reporter to run the fixed `tekla2026` zip WITHOUT
the workaround, and to send `tekla_get_connection_info` (`teklaAssemblyFolders`,
`assemblyLoadProblems`) plus stderr. The reporter runs 2021 and 2026 side by side through Codex
desktop (issue #18).

### 4. Write outcomes

Shipped in v0.8.0 (see CHANGELOG and the write-result outcome/target rules in AGENTS.md).
Differences from the plan:
`rejected` is not an outcome — a mismatching `expectedModelPath` refuses the call as a tool error
before the backend runs; `failed_before_write` became `not_written` (it also covers "Tekla
refused every item"), and `partial` was added (committed, some items refused). Still open:

- Live verification of the `unknown` path (break the connection mid-batch on a scratch model) —
  a v0.8.0 known limitation — and of the `Modify()` return value in `ModifyParts`: a refused
  edit must return false, and a no-op `Modify()` of an unchanged part must still return true
  (the `TODO(windows)` there), otherwise an unchanged part would be reported as refused.
- The UDA write paths are coarser than the rest (from code reading, v0.8.0):
  `ApplyUdaUpdates` counts a field once `SetUserProperty` accepted it and ignores/swallows the
  following `Modify()` (its own `TODO(windows)`: is `Modify()` needed for every object type);
  `tekla_set_object_udas` / `tekla_set_udas_by_filter` never call `CommitChanges()`. Decide once
  `Modify()`'s role for UDAs is known live. (The bulk import used to swallow an exception from its
  final `CommitChanges()` and report `committed`; fixed before the v0.8.0 release — it is now
  `unknown`, like the other write paths.) Listed as a known limitation in the v0.8.0 CHANGELOG.
  **Plan** (live, on a scratch model): (1) `SetUserProperty` alone, no `Modify()`/commit — read the
  value back from a freshly started server: does it persist? (2) the same with `Modify()` per
  object type (`Beam`, `ContourPlate`, `PolyBeam`, `Assembly`, `BoltGroup`, weld) and its return
  value; (3) whether a missing `CommitChanges()` loses anything on save. Then treat a `false`
  from a required `Modify()` as a refusal (as `ModifyParts` does) and give
  `tekla_set_object_udas` / `tekla_set_udas_by_filter` one `CommitChanges()` whose throw is
  `unknown` — or document why neither is needed.
- The Tekla PID is exact only when the channel names it or one instance of the version runs;
  with several instances on a plain channel it stays null (§2 makes it exact).
- Drawing writes are tracked coarsely (connection loss / failed commit → unknown).
- `tekla_run_csharp` gets the target and `expectedModelPath`, but no outcome: a script's own
  writes are not observable (`executed`/`executionAttempted` stay the signal).

### 5. Read tools for component development

**Status: all shipped in v0.8.0; open: the live run of each tool (four of them are v0.8.0 known
limitations).**

The APIs exist in the Tekla 2021 assemblies (checked by metadata):

- ~~Advanced options~~ and ~~catalogs~~ — shipped in v0.8.0: `tekla_get_advanced_options`,
  `tekla_list_catalog` (profiles, parametric profiles, materials, components, UDA definitions).
  Compiled against all six NuGet versions. `tekla_get_advanced_options` has run live on Tekla 2023:
  an unknown option answers `true` with an empty value, so an empty value is now `found=false`
  (fixed before the release); `asPaths` has no live record. `tekla_list_catalog` has not run live
  as a tool — only `CatalogHandler.GetMaterialItems()` did, in the reconnect probes on 2023. Open
  (known limitation): UDA definitions with `details=true` — do the enumerated items need
  `UserPropertyItem.Select()` (TODO(windows) in `TeklaEnvironmentService.cs`).
- ~~Plugin components with input objects and ordered points~~ — shipped in v0.8.0:
  `tekla_create_component` / `CreateComponents`, read back with children. Open (known
  limitation): run a real plugin (does Run happen inside `Insert()` or at `CommitChanges()`;
  attribute types).
- ~~Save and open without the UI dialog~~ — shipped in v0.8.0: `tekla_save_model`,
  `tekla_open_model` (refuses on unsaved changes unless discarded explicitly). Open (known
  limitation): whether Tekla dialogs (locked model, upgrade) block `Open()`.
- ~~Part solids~~ — shipped in v0.8.0: `tekla_get_part_solid` (compiled 2021–2026). Open (known
  limitation): check loop winding and whether `OriginPartId` names cutting parts as documented.
- ~~API reference without manual generation~~ — shipped in v0.8.0: metadata-only generation from
  the installed Tekla, cached per build (verified in a net48 server against Tekla 2021: 1 740 types,
  ~7 s, dependencies resolved from `nt\bin` too). Not yet seen on 2024+ installs.

### 6. Smaller follow-ups

Shipped in v0.8.0 (see CHANGELOG): connection failures from any tool go through
`DiagnoseConnectionFailure`, the server instructions spell out `expectedSha256`, and
`ShutdownGuard` ends the server with its parent process (Windows only; verified with the parent
killed while the pipes stay open). Still open:

- **Why the orphans lived is unconfirmed.** Closing stdin stops the server (0.2 s, both TFMs,
  mock and live backend), so they either never got EOF or hung in shutdown; the parent watch and
  the 10 s stop deadline cover both. If orphans still appear, capture one's parent chain
  (`Get-CimInstance Win32_Process`, `ParentProcessId`) before killing it — a parent that is still
  alive means the client kept its pipes open, which no server-side guard can see.

### 7. Found after the first write-up (same day)

Two bugs and a doc error from this list were fixed the same day and shipped in v0.8.0 (channel
alignment of 2024+ builds, a mismatched Open API folder sticking for the process, the "no
multi-type overload" sentence) — see CHANGELOG. Still open:

- **Performance — the AutoFetch snapshot.** With `ModelObjectEnumerator.AutoFetch = true`,
  constructing an enumerator runs one `ExportGetSnapshotFromDatabase` over the whole source
  (decompilation). If that holds, `GetSize()` is not a cheap count and every cursor page pays the
  full snapshot again — the AGENTS.md scan rules assume otherwise. Measure live (count and
  page timings on a 400k-object model) before changing them. Calls over ~60 s are a second
  plausible cause of the "MCP lost access" reports. **First data point (2026-09-30, Tekla 2023,
  model 3219, net48 server over MCP):** an UNFILTERED `tekla_count_objects` — documented as
  "instant" (`GetSize()`) — took ~20 s, while connection info and `tekla_list_grids` answered in
  about a second. Supports the snapshot hypothesis; still needs a proper timing breakdown. The
  Open API's own XML doc for `AutoFetch` points the same way: objects are fetched when the
  enumerator is created rather than on `Current`, and the setting applies to every enumerator in
  the process. The v0.8.0 release notes list the ~20 s count as a known limitation.
- **Measure `GetAllObjectsWithType(System.Type[])`** against the per-type chain (~5 s on 470k
  objects) before recommending it.
- **Recovery from a version mismatch without any GAC copy is only partial.** When neither the
  GAC nor the located folder holds this build's Open API, every bind fails. The resolver no longer
  makes that permanent, and the backend is not constructed until the version matches. But any
  class whose static initializer ran during the mismatch stays broken until the server restarts
  (CLR behaviour, verified in isolation). The common case — the right Tekla installed, so its
  assemblies are in the GAC — never gets there.

---

## Found in the v0.8.0 release review (2026-09-30)

### 8. `tekla_analyze_by_material` is an unpaged whole-model scan

`ModelAnalysisTools.AnalyzeByMaterial` calls `GetModelSummary()` with its defaults: every object
through `GetAllObjects()` (~50 s on a 400k-object model, see the `tekla_run_csharp` notes), a
`WEIGHT` read per part, plus class/profile counts it throws away — with no `maxObjects`, no cursor
and no `partsOnly`. On a large model it can outlive the MCP client's ~60 s timeout, and the reply
is then lost. `tekla_group_weight_by` with `groupBy=material` gives the same breakdown streamed,
restricted to physical parts and paged; the README already points there.

**Plan.** Either re-implement the tool on `ITeklaModelService.AggregateBy` (key = material) with
the usual `partsOnly` / `maxObjects` / `cursor` / `truncated` + `nextCursor`, keeping its output
shape, or deprecate it in favour of `tekla_group_weight_by` (description first, removal in a
later minor with a CHANGELOG note — tool removals break clients that hard-code schemas). Both
backends already implement `AggregateBy`, so either option is tool-layer only.

### 9. `tekla_export_drawings_pdf` writes outside the file allow-list

The three file-exchange tools send every path through `FilePathPolicy` (allow-listed roots from
`TEKLA_MCP_FILE_ROOT`, data extensions only, no UNC/device paths). The PDF export does not:
`TeklaDrawingService` checks only that `outputFile` is absolute, that the resolved names are
unique, and that an existing file is kept unless `overwrite=true`; then `PrintDrawing` writes
there. So with `apply=true` + `overwrite=true` an agent can replace any file the user's account
can write — a `.docx` included — or write to a network share. `{mark}`/`{name}` are safe
(`SafeFileToken` replaces path separators).

**Decision (2026-09-30):** keep it unrestricted — where drawings are printed is the user's call.
Mitigated by preview-by-default, `overwrite=false` by default, a warning in the tool description
(show the resolved `outputFiles`, `overwrite=true` only with explicit consent) and in both READMEs.

**If it ever needs tightening:** an opt-in variable (e.g. `TEKLA_MCP_PDF_ROOT`) that routes the
resolved paths through `FilePathPolicy` with `.pdf` allowed, and/or refusing `overwrite=true` for
an existing file whose extension is not `.pdf`. Both are tool/backend-local; no interface change.

---

## Deferred in the v0.9.0 issue review (2026-10-16)

v0.9.0 took #21, #22, #23, #26, #27, #28, #30, #32, #33, #25 §8, from the second batch the same
day #34–#41, and #31 (merged into the release on 2026-10-19). Deferred, most valuable first:

- **#20 — reconnect when a Tekla 2021 restart changes the Model channel** (`Model-Console:` ↔
  `Model-:`). Same work as §2 (instance selection): a changed channel may be another Tekla, so the
  reconnect must map channels to PIDs/models before adopting one. Do both together, with the
  restart acceptance from §1 on Tekla 2021.
- **#31 follow-ups — `tekla_capture_drawing`** (shipped after the review, live-verified on Tekla
  2021 only). Check the drawing window's title and the drawn sheet edge on 2022–2026 and display
  scaling above 100 % (a sheet partly off screen is refused, verified on 2021). If the sheet edge is not
  drawn on some version, the issue's fallback remains: print the open drawing to a temporary PDF
  and rasterize it (PrintWindow itself works, so it is not needed on 2021).
- **#25 §2 — numbering-audit export** (native `PartNumber`/`AssemblyNumber` prefix/start number,
  `PART_POS`, owner/main/parent assembly identities, manifest with counts/hash) — extend
  `tekla_export_parts_file` fields; pairs with `tekla_get_numbering_status`.
- **#29 — writing `.vi`/`.vi.filter`/`.vi.npfilter` files.** cp1251 with raw UTF-8 islands, writes
  into the model's `attributes` folder (outside `FilePathPolicy`), and Tekla caches filters by name
  (see "View placement and view attribute files" in `docs/tekla-api-notes.md`).
- **#24 — Organizer.** Research first: read exported `.propertytemplate`/`.category` XML; no
  public API is confirmed.
- **#25 rest** — component inspection and grouped inputs (§1), reference-model inventory (§3), base
  points and ProjectInfo UDAs (§4), bolt/weld details (§5), drawing revisions (§6), operation
  receipts (§7), modelling requests (§9).
- **Option-list UDAs** (#21 follow-up): raw stored index vs displayed label via
  `UserPropertyItem.GetOptions`.
- **Drawing follow-ups from #33/#37/#38/#41:** a frame computed from visible content only (today a
  warning when hidden marks are in the view); a default `leaderStart` = the nearest point of the
  part inside the view's restriction box; a helper that keeps one visible mark per part position and
  hides the rest; an optional `save=true` on drawing write tools; a part's centre line in view
  coordinates.
- **#29 filter detail:** a ContourPlate's view-filter `PROFILE` is only the thickness (`PL6`), not
  `PL6*240` — a future `.vi.filter` writer should warn or offer "thickness + class".
- **Smaller requests from the same issues, not taken:** a radius dimension from centre + radius +
  angular range (#27; the tool description points to the curve tool's exact points instead);
  `WeldMark` content (#32); creating a GA view "like" an existing one by copying its
  `ViewAttributes` (#33); label elements such as `NAME`/`SCALE` instead of fixed text (#35, read
  side only today); mark `contentElements` with property names (#37, text or copied content today);
  leader start and placing type of marks in `tekla_list_drawing_objects` (#38).

### Found in the v0.9.0 live write test (Tekla 2021, 2026-10-19)

The release-blocking ones were fixed before the release (CHANGELOG `[0.9.0]` Fixed). Fixed in
`0.9.1`: `tekla_get_active_drawing` empty reply, `tekla_create_drawing` echoing the old name, and
empty `modelGuid` on created marks. Left:

- `tekla_list_drawing_objects` has no points for `RadiusDimension`, `DetailMark` and `SectionMark`.
- `renameMark` cannot find the mark of a section created through the API (Tekla names it `"1"`);
  `tekla_create_section_view` could name the mark like the view.
- `tekla_set_udas_by_filter` has no `guidIn`, `udaName` or `useSelection`, unlike `tekla_delete_objects`.
- `tekla_get_model_summary` took 85 s on the 443k-object model — past the client's ~60 s; it
  needs the cursor/`maxObjects` contract of the other scans.
- An outcome of `planned` for a preview whose only item is refused (radius preview with collinear
  points, a section with zero depths): `not_written` would say it better.

### Deferred from Tekla 2026 test report (#49, 2026-11-05)

Findings F1, F3–F10, F13 and the minor read-back/preview/column-centring items shipped in `v0.9.1`.
Left:

- **F2:** validate profile names against the catalog during `tekla_create_*` previews so obvious
  typos are caught before `apply=true`.
- **F11:** detect or warn when another top-level window covers part of a model viewport captured by
  `tekla_capture_view` (currently captured as solid black without a warning).
- **F12:** improve `SheetLocator` edge detection in `tekla_capture_drawing` on dark-background
  assembly drawings where the whole sheet is visible.

### Shipped in v0.10.0 (2026-12-30)

- **Includes all `v0.9.2` changes** (#58, #59, #54 items 3 & 5, #56 selection fallback &
  connection-error propagation, #47, #48 §11, #25 §2 export fields & §3 `ReferenceModel` pre-filter)
  plus:
  - **#60 Block 1:** native `GetObjectsByBoundingBox` + `phase` filtering (`tekla_find_objects`,
    `tekla_count_objects`, `tekla_find_connections`); multiline/symbol/font-preserving `SetMarkText`
    and `contentElements`; drawing `Text` `placing='fixed'`, `anchor` alignment and font overrides;
    `Mark` `attributeFile` via `MarkAttributes(related, file)`; direct `SectionMark`/`DetailMark`
    `markName` rename; `phase` and numbering series writes with read-back verification; drawing font
    audit/override; plate corner chamfers.
  - **#60 Block 2 & #48 §2/#25 §5:** `tekla_get_project_info`, `tekla_transform_drawing_points`,
    `tekla_create_drawing_table`, `tekla_get_drawing_view_bom`, `tekla_list_fasteners`,
    `tekla_create_bolt_group`, `tekla_modify_bolt_group` (full `dx`/`dy` replacement),
    `tekla_create_weld`, `tekla_modify_weld`.
  - **#48 §5 & §3 + `skills/`:** `TEKLA_MCP_COMPACT=1` + `tekla_describe_tool`, `tekla_export_ifc`
    (Tekla 2022+), and field-proven `skills/tekla-large-models`.
  - **Wave 2 (`v0.10.0` complete — 150 tools):**
    - **#51 (Rebar / КЖ):** `tekla_list_rebars`, `tekla_rebar_schedule`,
      `tekla_create_rebar_group`, `tekla_create_rebar_mesh`, `tekla_modify_rebars`.
    - **#29 (GA view filter attributes):** `tekla_get_view_attributes`,
      `tekla_save_view_attributes` (CP1251 + UTF-8 XML `.vi`, `.vi.filter`, `.vi.npfilter` with
      session-cache overwrite guard).
    - **#25 §§1/3/4/8 & #54:** `object_group` input kind on `tekla_create_component`,
      `tekla_get_component`, `tekla_modify_component`, `tekla_list_reference_models`,
      `tekla_resolve_ids`, `tekla_list_base_points`, `geometryStatus`, base-point lookup in
      `TryFillFromIfcFile`, and `tekla_convert_reference_objects`.
    - **#20 & #53:** single-pipe changed-channel reconnect, `tekla_list_instances`,
      `tekla_select_instance` (2021–2023 named pipes; honest refusal on 2024+).
    - **#48 §§4/6:** `apiConnected`/`modelReady`/`sessionLabel`/`activeOperations`,
      `TEKLA_MCP_SESSION_LABEL` in `MCP_ORIGIN`, busy write guard, and `tekla_export_wireframe`.
    - **#24 Stage 1:** `tekla_read_organizer_template`, `tekla_read_organizer_category`,
      `tekla_analyze_organizer_scope` (read-only XML interop).
- **Rejected or API-blocked (not hacked):** `tekla_copy_objects` (#48 §1 — `Operation.CopyObject`
  duplicates fasteners and leaks orphan `ControlPoint`s), #50 (model-view dimension text color),
  #56 `AddPartMarks` (macro-only), #57 (cross-drawing view copy), #25 §6 (revision table
  create/modify).
- **Still future:** #24 Stage 2 (Organizer write), #48 §7 numbering macro design, #48 §8–§10,
  `Trimble.Remoting` reconnect/instance switching on Tekla 2024+, and ContourPlate thickness-only
  filter warning detail (#29).

---

## Tool annotations and read-only mode (2026-10-16)

### 10. What read-only mode leaves out, and how far its guard reaches

Annotations, `TEKLA_MCP_READ_ONLY` and `TEKLA_MCP_TOOLSETS` shipped together (v0.9.0). Verified: the MCP smoke (default, read-only and `drawings` launches) and the unit
tests in `ToolExposureTests`; not run against live Tekla, and no MCP client's approval UX was
checked against the new hints.

Deliberately left out, each a candidate if operators ask:

- **Read-only scripting.** `tekla_run_csharp` is hidden in read-only mode and refuses every run,
  because `ScriptPolicy` decides "mutating" syntactically and is allowed false negatives. Offering
  scripts there needs a stronger guarantee first (e.g. a run-time proxy that rejects
  `Insert`/`Modify`/`Delete`/`CommitChanges`), not just `allowMutations=false`.
- **`tekla_capture_view` without targets** is a pure read, but the tool can zoom, rotate and
  highlight, so it is annotated as a writer and hidden. A separate read-only tool (no
  `guids`/`direction`/`useSelection`) could be served in read-only mode.
- **`tekla_report_gap`** appends to `%LOCALAPPDATA%\TeklaMcp\capability-requests.log` and is
  therefore hidden too; the instructions tell the agent to describe the gap to the user instead. A
  variant that returns the draft without logging would be read-only.
- **`Title` annotations** are not set; clients fall back to the tool name.

**How far the runtime guard reaches.** `ServerMode.ThrowIfReadOnly` sits in
`ToolHelpers.ResolveTarget` (every `Write(...)` wrapper), in `tekla_run_csharp` and in the six
tools that act outside the wrappers. It is not at the backend boundary: a future tool that calls a
mutating `ITeklaModelService` member directly, bypasses the wrapper (already a bug per AGENTS.md)
AND is annotated `ReadOnly = true` would still write. A decorator over `ITeklaModelService` that
refuses the mutating members in read-only mode would close that, at the price of forwarding the
whole interface. The guard is also not exercised end to end: in read-only mode no registered tool
reaches it, so it is covered by code review, not by the smoke.
