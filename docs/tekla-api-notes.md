# Tekla Open API notes

Technical reference for Tekla Open API usage in this project, and the ledger of which calls in
`src/TeklaMcp.Tekla/` have been verified on a live Tekla. Updated for **v0.9.1 (2026-12-07)**.

How to read a status: "verified live" always names the Tekla version (and usually the model and
date) it was seen on; "compiles 2021–2026" means signature-checked against all six NuGet builds and
nothing more; ⚠️ / `TODO(windows)` marks behavior nobody has watched on a live Tekla yet. The
consolidated to-do list is [Live validation still pending](#live-validation-still-pending)
at the end.

Official documentation: https://developer.tekla.com/doc/tekla-structures/2026/tekla-structures-64304

## Local API reference (preferred for verifying signatures)

A grep-friendly Markdown reference of the Tekla Open API — one `*.md` per type, full signatures +
XML-doc summaries — is produced by `ApiReferenceGenerator` (`src/TeklaMcp.Scripting`, metadata-only,
any OS). Two ways to get it:

- **The live server builds it by itself** on first use of `tekla_search_api` / `tekla_get_api_doc` /
  `tekla_get_api_reference_status`, from the installed Tekla's Open API folder, cached per Tekla
  build under `%LOCALAPPDATA%\TeklaMcp\api-reference` (verified in a net48 server against Tekla
  2021: 1 740 types in ~7 s; not yet seen on 2024+).
- **For a repository copy** (`reference/tekla-api/`, git-ignored — Trimble content, do not
  publish) run the CLI wrapper **`tools/TeklaApiDoc`** (see its [README](../tools/TeklaApiDoc/README.md)):

```bash
# one-time: fetch the Tekla DLLs (see tools/TeklaApiDoc/README.md), then:
dotnet run --project tools/TeklaApiDoc -c Release -- \
  --dll-dir /tmp/tekla.structures.model/lib/net40 \
  --dll-dir /tmp/tekla.structures.drawing/lib/net40 \
  --dll-dir /tmp/tekla.structures.catalogs/lib/net40 \
  --dll-dir /tmp/tekla.structures/lib/net40 --out reference/tekla-api
grep -rl "GetReportProperty" reference/tekla-api    # find declaring types
```

This verifies the API **surface** (signatures, overloads, enum values) offline — use it before
writing new Tekla calls. Runtime behavior (units, coordinate effects, grid string format) still
needs a live model.

## Tekla 2026 API facts

- API assemblies target **.NET Framework 4.8 / .NET Standard 2.0**.
- **x64 only** for extensions (new in Tekla 2026).
- **COM support removed** from Open API assemblies; assemblies are **no longer GAC-registered**.
- Gradual migration from .NET Framework to modern .NET started in 2024; this project
  currently targets **`net48`** for live Tekla integration.
- NuGet packages: `Tekla.Structures`, `Tekla.Structures.Model`,
  `Tekla.Structures.Drawing`, `Tekla.Structures.Plugins`, etc., versions `2021.0.0` ..
  `2026.0.x`. Each release build compiles against ONE version (`-p:TeklaVersion`) and only
  works with that Tekla — see "Tekla version compatibility".

## Connection model

The server is a **standalone process** that connects to an **already running** Tekla instance
with an open model. Connection is established via `new Tekla.Structures.Model.Model()` and
checked with `model.GetConnectionStatus()` — only a local null check, so since v0.8.0 every tool
call also makes one real `GetInfo()` first (see "Two different dead connections"). This is not an
in-process Tekla plugin (that would use `Tekla.Structures.Plugins`).

## Tekla version compatibility

The Open API DLLs talk to the running Tekla over a **version-locked protocol**, so the loaded
DLLs must match the running Tekla version. The live build solves this with **per-Tekla-version
builds** ([#11](https://github.com/tempalg1n/tekla-mcp-server/issues/11)) — one release zip per
supported version (2021–2026):

- `TeklaMcp.Tekla` compiles against the Tekla API selected by `-p:TeklaVersion` (a
  `Tekla.Structures[.Model]` NuGet package version, default `2021.0.0`; exact strings at
  https://api.nuget.org/v3-flatcontainer/tekla.structures.model/index.json). The release
  matrix in `.github/workflows/release.yml` builds every supported version.
- It does **not** ship the Tekla DLLs (`ExcludeAssets="runtime"` — Trimble's binaries are not
  redistributable). At runtime `TeklaAssemblyResolver` (registered in `Program.cs` for the
  net48 build) handles `AppDomain.AssemblyResolve` for the Open API and its dependencies,
  verifies the installed Tekla's **major version matches the compiled one**, and
  `Assembly.LoadFrom`s the DLLs from the installed Tekla's `bin` (plus `bin\Net48Runtime` on
  Tekla 2026 — see "Tekla 2026 split layout" below). On a mismatch every Tekla operation fails fast with a clear
  "wrong build for this Tekla version — download …-tekla&lt;year&gt;.zip" message
  (`TeklaAssemblyResolver.EnsureVersionMatch`, also called from `EnsureTeklaReady` so binds
  the resolver never saw — e.g. a same-version GAC copy — are covered too).

**Why per-version instead of one universal build.** The universal scheme (compile against the
2021 baseline, resolve the running Tekla's assemblies at runtime) was abandoned after the
failure matrix collected in PR #10 (2026-07-08, live Tekla 2023 with stale 2021 assemblies in
the GAC): redirect-based GAC avoidance is fundamentally incompatible with every load API usable
from `AssemblyResolve` (see "Assembly loading history" below), and without redirects the GAC
cannot be beaten — fusion consults it before the event is raised. With per-version builds the
GAC stops being a lottery: a strong-named bind needs the exact compiled version, so a stale
different-version copy never matches, and a same-version copy is protocol-compatible by
definition. The universal build also silently relied on undocumented binary compatibility
between the 2021 API surface and newer Tekla DLLs — Trimble's own model is per-version.

**Locating the Tekla `bin`** — really the Open API folder, the one holding
`Tekla.Structures.Model.dll`: `bin` on 2023+, **`nt\bin\plugins` on 2021** (its `nt\bin` holds
seven unrelated `Tekla.Structures.*.dll`). `TeklaBinLayout` (Core) resolves any given folder —
the API folder itself, its `plugins`/`bin` subfolder, or an install root — to that folder. Order:
the `TEKLA_BIN_DIR` env var (or its API subfolder; a value without the Model DLL is logged and
IGNORED — it used to be trusted blindly, which broke every script on 2021, see below) → the
running `TeklaStructures.exe` processes' folders → the Windows registry
(`SOFTWARE\Trimble\Tekla Structures\<version>\setup`: `MainDir` + `TSVersionDir`, verified on
2021 and 2023; the older `SOFTWARE\Tekla\Structures\<version>` is still probed). Among processes
and registry installs, an Open API whose major version matches this build wins: with 2021 and
2023 running side by side the first process found used to win, and a 2021 build without
`TEKLA_BIN_DIR` reported "wrong build". If nothing matches, another version is returned so
`EnsureVersionMatch` can say "wrong build" instead of "not found". If none is found at startup,
the resolver re-probes whenever a `Tekla.*` bind occurs, so "start the server first, open Tekla
later" recovers without a restart. A folder of the WRONG version is re-probed too (at most every
5 s, from `EnsureVersionMatch`): since v0.8.0 a mismatch no longer sticks for the process
lifetime, and nothing is ever loaded from the mismatched folder. TODO(windows): the recovery
itself — right Tekla started after the mismatch was reported — is not verified live. The API
folder is still found by the Model DLL on Tekla 2026, but there it is not the only folder
assemblies come from ("Tekla 2026 split layout" below).

**Script references (DEV-005 field report, Tekla 2021, verified 2026-09-29 on the maintainer's
2021 install).** With `TEKLA_BIN_DIR=…\2021.0\nt\bin`, connecting and reading worked — the core
API bound from the GAC (2021.0.0.0 is there) — but `tekla_check_csharp` failed every script with
CS0234 for `Tekla.Structures.Model`/`Geometry3d`/`Filtering`: references were globbed from that
folder only, and the loaded-assembly fallback ran only for an EMPTY glob. Reproduced with the
v0.7.0-3 build; fixed in v0.8.0 by `ScriptReferenceSelector` (loaded assemblies authoritative,
folder adds, mixed Tekla years rejected, every decision reported) plus the folder resolution above.
If the Open API folder cannot be listed (locked/protected install) the selection silently degrades
to the loaded assemblies — TODO(windows), never seen live.

**Remoting channel names (SESSIONNAME).** Confirmed by decompiling the Tekla 2023
assemblies: every Open API assembly computes its channel name as

```
{AssemblyName}-{SESSIONNAME}:{AssemblyVersion}
```

where `{SESSIONNAME}` is the `SESSIONNAME` environment variable of the process computing the
name (`TeklaStructuresInternal.Remoter.GetSessionName()`). Tekla's own process has the
Windows session variable (`Console`, `RDP-Tcp#47`, …); a server launched by an MCP client
frequently has none — that is the real mechanism behind issue #7's mysterious `-Console`
suffix. THREE assemblies each have their own Remoter + lazily-connected static
`DelegateProxy`:

- `Tekla.Structures.dll` (base) — hosts `ModuleManager`, whose static ctor connects over
  this channel. **Every `Insert`/`Modify` calls `ModelModuleManager.CheckModules` →
  `ModuleManager`**, so a misaligned base channel produces the deceptive "reads work,
  `apply=true` fails with a ModuleManager type-initializer exception" pattern (v0.7.0 field
  report). A static proxy whose type initializer failed once is dead until the process
  restarts (the API's own doc: "Currently, there's no way to re-establish the connection").
- `Tekla.Structures.Model.dll` — model reads/writes.
- `Tekla.Structures.Drawing.dll` — drawing tools.

`TeklaRemotingChannel.Align()` (called before the first `Model()`) probes the published
`Tekla.Structures*` pipes, derives the session suffix, sets `SESSIONNAME` for this process
(so every Remoter computes the right name itself) and belt-and-braces patches the three
internal `Remoter.ChannelName` fields. `WarmUpWriteProxies()` then force-initializes
`ModuleManager` right after the first successful connection — the only moment the channels
are known-good. Override with the `TEKLA_MCP_CHANNEL` env var (model channel; its session
suffix is applied to the others). "Not connected" errors include the model + base channels,
`SESSIONNAME`, loaded API version/path, and the published Tekla pipes.

Alignment is a 2021–2023 mechanism with two rules (pure logic in `Core/RemotingChannelNames`,
unit-tested):

- **Only the build's own version counts.** With only another Tekla version publishing, `Align()`
  waits (returns "retry") instead of adopting that Tekla's session. Adopting it used to end
  alignment for the process.
- **2024+ builds are never aligned.** Trimble.Remoting names the channels itself —
  `{Assembly}-{ProductName}-{SESSIONNAME|Console}:{FileVersion}`, no pipes. Writing 2021–2023-style
  names into those Remoters (which happened whenever an older Tekla ran alongside) poisons the
  proxies. `TEKLA_MCP_CHANNEL` on 2024+ patches the exact Model name and the same name with the
  base and Drawing assembly prefixes, and leaves `SESSIONNAME` alone. This is from decompiled
  2024–2026 assemblies. TODO(windows): verify on a live 2024+ install.

**Two different dead connections** (probed on live Tekla 2023 with a scratch client,
2026-09-29; `tekla_get_connection_info` classifies them via
`TeklaRemotingChannel.DiagnoseConnectionFailure`):

- *Stale* — connected once, then Tekla restarted/closed. `Model.GetConnectionStatus()` is only
  `DelegateProxy.Delegate != null` in 2021–2026 (decompiled), so it keeps returning **true**;
  the first real call (`GetInfo()`) throws `RemotingException` ("Requested service not found",
  then "Failed to write to an IPC port"). **Reconnected in-process since v0.8.0**
  (`TeklaRemotingChannel.TryReconnect`, backlog §1): `ConnectModel` makes one real `GetInfo()` at
  the start of every tool call; on a connection failure it recreates every LOADED client —
  `{Model, TeklaStructures, Drawing, Catalog}Internal.DelegateProxy`, identical members in 2021 and
  2023 (reflection on both installs) — with a new CAO from the public
  `Tekla.Structures.Internal.RemotingProxyHelper.CreateInstance<CDelegate>("ipc://" + Remoter.ChannelName)`
  (two attempts: the IPC client may hold a connection to the dead pipe) assigned through the
  non-public `DelegateProxy.Delegate` property. Same channel names only — a channel under another
  session/instance name may be a different Tekla (§2), so that still says "restart the server".
  **Do not use the public `CDelegateSetter.SetInstanceForUnitTesting`** for the swap: verified on
  live Tekla 2023 that after it the first `CatalogHandler.GetMaterialItems()` throws
  `NullReferenceException` inside `MaterialItemEnumerator.GetMaterialsFromDB`; the property setter
  does not. The swap itself is verified live on 2023 WITHOUT a restart (three rounds; model,
  drawing and catalog clients keep working, catalogs also when first used after a swap).
  Real restarts: **Tekla 2023 passed** three close/reopen cycles (2026-09-30, see backlog §1); the
  reconnect happens as soon as the restarted Tekla publishes its pipe, and the next real call then
  blocks until Tekla has opened the model (22–70 s measured). TODO(windows): the same on Tekla
  2021 (the code's `TryReconnect` TODO still names both versions; 2023 is done); whether the first
  activation after a restart needs the second attempt is not logged yet. 2024+ (Trimble.Remoting)
  is not reconnected: `DelegateProxy.Initialize()` exists there, unverified (backlog §3).
- *Poisoned* — the first touch happened while the channel did not exist. Fixing `SESSIONNAME` /
  `Remoter.ChannelName` afterwards does not help; only a new process (or AppDomain) recovers.
  Two faces: a cached `TypeInitializationException` (the `DelegateProxy` static ctor threw), or —
  **verified on Tekla 2021 (NuGet 2021.0.0 from the GAC), 2026-09-30, no Tekla running** — no
  exception at all: `new Model()` succeeds, `GenericDelegateProxy`'s ctor catches the
  `RemotingException` ("Failed to connect to an IPC port: file not found" from
  `CDelegate..ctor`), prints `Connection failed : …` to stdout and leaves `Delegate` null, so
  `GetConnectionStatus()` answers **false** for the rest of the process, Tekla running or not.

**The poisoning guard** (`TeklaRemotingChannel.EnsurePublished`, called from
`EnsureTeklaReady` for the Model client and from `GetDrawingHandler` for the Drawing client)
prevents the second case instead of diagnosing it: before a client is created it reads that
client's `Remoter.ChannelName` (the Remoter's own static ctor only computes the name — `Align()`
reads it too) and looks for exactly that pipe. Not published → a
`TeklaChannelUnavailableException` saying "not reachable, nothing was sent to Tekla, call again
once the model is open" and no proxy is created, so the next call can still connect. Published
under another suffix while no client has dialed yet → align again first. It blocks only on
evidence: 2024+ builds (no pipes — see §3 of `docs/backlog.md`), a pipe listing that broke off,
or an unreadable channel name let the call through as before. Verified 2026-09-30 on a 2021
build with no Tekla running: every model, drawing and script tool refuses cleanly and stderr
shows no `Connection failed`. TODO(windows): the positive half — start Tekla afterwards and
connect without a server restart — is part of the live acceptance. TODO(windows): a 2024+ guard
would test `EventWaitHandle.TryOpenExisting(channel + "$S")` (decompiled, backlog §3) — not
implemented until someone can run it, so 2024+ builds are not guarded.

With the guard in place, `GetConnectionStatus() == false` while the channel IS published means a
dead client (a fail-open pass, or Tekla still registering its services when the pipe appeared);
`NotConnectedMessage` then says "restart the MCP server" instead of "is Tekla running?".

Classification is by exception type, never message text: the .NET remoting messages are
localized (RU installs). The same classification (`Core/ConnectionErrors`) decides which tool
errors `ToolErrorFilter` replaces with `DiagnoseConnectionFailure`'s cause + action: a
`RemotingException` or a failed `Tekla.Structures*` type initializer anywhere in the chain — not
IO errors, which the file-exchange tools raise for ordinary file problems. TODO(windows): Tekla 2024+ uses Trimble.Remoting (shared memory +
named kernel objects, not named pipes — from decompiled assemblies, unverified live), so the
pipe list in `Describe()` is empty there by design.

Also: the Open API writes `Connection failed : …` to **stdout** when a channel connect
fails (`GenericDelegateProxy` ctor). `Program.cs` routes `Console.Out` to stderr before any
Tekla type loads — the MCP transport itself uses the raw `Console.OpenStandardOutput()`
stream and is unaffected.

**Build overrides**: `-p:TeklaVersion=<nuget version>` picks the Tekla version to compile for
(see [docs/releasing.md](releasing.md) for the version-per-year table);
`-p:TeklaBinDir="...\bin"` compiles against a local install's DLLs (e.g. a version not on
NuGet; on 2021 the folder is `nt\bin\plugins`). Neither bundles the DLLs — the runtime resolver
still supplies them.

## APIs used by the model backend (`TeklaModelService` partials)

`TeklaModelService` is one class split across `TeklaModelService.cs` (connection, queries,
analytics, writes, connections, scripts, reference geometry) and the partials
`TeklaFileExchangeService.cs`, `TeklaCurveGeometryService.cs`, `TeklaSchematicService.cs`,
`TeklaViewCaptureService.cs` (+ the Win32 helper `TeklaWindowCapture.cs`),
`TeklaComponentService.cs`, `TeklaModelFileService.cs`, `TeklaSolidService.cs` and
`TeklaEnvironmentService.cs`. The drawing partials have their own table below.

| Area | API | Status |
|---|---|---|
| Connection | `new TSM.Model()` + `GetConnectionStatus()` | Verified (Tekla 2023) |
| Connection check per call (v0.8.0) | every model-tool call and live script run starts with `EnsureTeklaReady` (version check → `Align()` → `EnsurePublished`) and one real `Model.GetInfo()`; a connection failure → `TeklaRemotingChannel.TryReconnect` once, before anything is read or written — see "Two different dead connections" | ✅ verified live on Tekla 2023 (three real restarts, 2026-09-30); TODO(windows) Tekla 2021; 2024+ not reconnected |
| Write-path warm-up | `RuntimeHelpers.RunClassConstructor(typeof(ModuleManager))` right after the first successful connection | v0.7.0 field-report fix; `apply=true` writes have worked live on Tekla 2023 since (connections, 2026-07-27), but the field report's scenario is still on the [pending list](#live-validation-still-pending) (SESSIONNAME item) |
| Model info | `model.GetInfo()` → `ModelInfo.ModelName`, `ModelPath` | Verified |
| Write target (v0.8.0) | `GetInfo()` model name/path + the Tekla PID from the channel suffix (`…-Console-<PID>:…`) or from the only running `TeklaStructures.exe` whose file major version equals the build (`Process.MainModule.FileVersionInfo`, not an Open API call) | `GetInfo()` verified; the PID resolution is unit-tested in Core only. ⚠️ The `-<PID>` suffix of a second same-version instance is from code reading, not seen with two live instances (backlog §2) |
| Components with input | `new Component(ComponentInput)` with `AddInputObject` / `AddOneInputPosition` / `AddTwoInputPositions` / `AddInputPolygon(Polygon)`, plus `new Detail()` (`SetPrimaryObject` + `SetReferencePoint`, `kind='detail'` in v0.9.1 for single-part system/custom details like `1004`), `Number` = `PLUGIN_OBJECT_NUMBER` / `CUSTOM_OBJECT_NUMBER` / system number, `LoadAttributesFromFile`, `SetAttribute(name, string/int/double)`, `Insert()`, `MCP_ORIGIN`; a `CommitChanges()` before (fresh input parts) and after; read-back `Select()` + `GetChildren()` (zero children = error) | Compiles 2021–2026. ✅ Plugins verified live on Tekla 2026 (#49: `LayoutPointPlugin` childCount=3, `CapPlateDetail` childCount=7); `Component` rejects system details/connections (use `kind='detail'` for `Detail` and `tekla_create_connection` for `Connection`). Base plate `1004` inserted as `Detail` with 117 children on 2026 SP5 (2026-11-23). |
| Save / open model | `new ModelHandler()`: `IsModelSaved()`, `Save(comment, user)`, `IsModelAutoSaved(folder)`, `Open(folder, openAutoSaved)` — Open DISCARDS unsaved changes (API doc); outcome read back from `new Model().GetInfo().ModelPath`, a third model = `unknown` | Compiles 2021–2026; TODO(windows) live: whether a Tekla dialog (locked model, version upgrade) blocks `Open()` |
| Part solids | `Part.GetSolid(SolidCreationTypeEnum)` (all 7 values exist in 2021) → `MinimumPoint`/`MaximumPoint`, `GetFaceEnumerator()` → `Face.Normal`, `Face.OriginPartId`, `GetLoopEnumerator()` → `Loop.GetVertexEnumerator()`; all "in the current plane" → read inside `InGlobalWorkPlane`; vertices read lazily, so the caps also stop the remoting reads | Compiles 2021–2026. ⚠️ **Tekla 2026 field report (#49 F4):** in `NORMAL` and `RAW` modes `Face.OriginPartId` returned stale/unrelated part IDs (including an ID of a previously deleted beam); `HIGH_ACCURACY` returned the right ID once — warned in `tekla_get_part_solid` description. |
| Advanced options | `TeklaStructuresSettings.GetAdvancedOption(name, ref string)`, then the `bool`/`int`/`double` overloads only if the string call answered false; `GetAdvancedOptionPaths(name, out List<string>, InvalidPathCallback)` for `asPaths` | ✅ run live on Tekla 2023 (2026-09-30): an unknown option answers `true` with `""`, so an empty value is reported `found=false` ("unset or unknown"). ⚠️ No live record for `asPaths` or the typed fallbacks. The file's header comment still says "compile only" — stale |
| Catalogs | `new CatalogHandler()` + `GetConnectionStatus()`; `GetLibraryProfileItems` / `GetParametricProfileItems` (`ProfileItemEnumerator.SelectInstances` = `details`), `GetMaterialItems`, `GetComponentItems`, `GetUserPropertyItems([CatalogObjectTypeEnum])`; `UserPropertyItem.GetLabel()` / `GetObjectTypes(ref List)` | Compiles 2021–2026. `GetMaterialItems()` has run live on Tekla 2023 (the reconnect probes, including first use after a client swap); the component, material and profile listing tools ran on Tekla 2026 SP5 (2026-11-23). TODO(windows): whether UDA-definition items come fully selected for `details=true` (`UserPropertyItem.Select()` exists if not). Own Catalogs channel — reached only after `GetConnectedModel()` |
| API reference source | no remoting: the Open API DLLs (`ApiReference.CoreAssemblyNames`) looked up across the resolver's folders (`TeklaAssemblyResolver.ProbeDirectories` — on 2026 `Tekla.Structures.dll` is only in `bin\Net48Runtime`, issue #17), cache key `tekla-<FileVersion of Tekla.Structures.Model.dll>-r<FormatVersion>`, XML docs from the same folders, dependencies also from the API folder's parent (2021: `nt\bin` next to `nt\bin\plugins`); the status warns when the Model, Drawing or Geometry3d pages are missing | ✅ verified in a net48 server against Tekla 2021 (1 740 types, ~7 s; regenerated as r3 in 8 s on 2026-10-01); a code comment records ~6 s on a 2023 install for an earlier, shorter assembly list. ⚠️ A 2026 reference generated by v0.8.0 (r2) lacks Tekla.Structures and still said "ready" — r3 regenerates it; not seen on 2024+ |
| Enumeration | `GetModelObjectSelector().GetAllObjects()` | Verified; ~50 s on a ~400k-object model before any property is read — scans prefer the part-type chain |
| Enumeration setup | `ModelObjectEnumerator.AutoFetch = true`, set once per process (static, applies to every enumerator) | Verified in use. The API doc says objects are fetched when the enumerator is CREATED, and that changing the `TransformationPlane` afterwards needs a re-select to refresh values — so enumerators that read coordinates are created inside `InGlobalWorkPlane`. Cost of that creation-time fetch: backlog §7 |
| Part-type chain | `GetAllObjectsWithType(ModelObjectEnum)` × 8 part types (`PartTypeEnums`); single types via `TypeEnumMap`. `GetAllObjectsWithType(System.Type[])` also exists (2021 included) but is not used | ✅ measured live on a ~470k-object model: ~5 s vs ~52 s for `GetAllObjects()`; the `Type[]` overload is unmeasured (backlog §7) |
| Unfiltered count | `GetAllObjects().GetSize()` | ⚠️ documented as instant, but took **~20 s** on model 3219 (Tekla 2023, 2026-09-30) — consistent with the AutoFetch creation-time fetch; see backlog §7 |
| Streaming analytics (v0.8.0) | `AggregateBy`: `MapBasic` + one group key (field, `uda:`, `attr:`) + `GetReportProperty("WEIGHT", ref double)` per object; cursor = bare `MoveNext()` skips | Compiles 2021–2026 and uses only calls verified elsewhere; ⚠️ no live timing recorded for the paged analytics tools |
| UDA inventory (v0.8.0) | `ModelObject.GetAllUserProperties(ref Hashtable)` (one call per sampled object), budget split across the part types | ✅ signature from the reference; ⚠️ no live run of `tekla_discover_udas` recorded; value types other than string/int/double are rendered with `ToString()` |
| Parts | Cast `mo is TSM.Part`; read `Name`, `Class`, `Profile`, `Material`, `Finish` | Verified |
| Identifiers | `part.Identifier.ID`, `part.Identifier.GUID` | Verified |
| Report props | `GetReportProperty("WEIGHT"`, `"LENGTH"`, `"ASSEMBLY_POS"`, …) | Verified; confirm units per template |
| Solid AABB (`Enrich`, export `solidAabb`) | `Part.GetSolid()` → `MinimumPoint`/`MaximumPoint` (~1.5 ms per part) | ✅ `tekla_export_parts_file` with `solidAabb`: 45 082 parts in 3 pages live (Tekla 2021, model 3155). TODO(windows): `Enrich` swallows failures — reliability for every object type unverified |
| Lookup by GUID | `new Identifier(guid)` + `SelectModelObject(identifier)` | Verified |
| UI selection read | `Model.UI.ModelObjectSelector().GetSelectedObjects()` | Verified |
| UI selection write | `ModelObjectSelector.Select(ArrayList)` | Verified |
| UDA read | `GetUserProperty(name, ref …)` | Implemented; verify on your template |
| UDA write | `SetUserProperty(name, int/double/string)` (typed by parsing the value) + `Modify()`; `tekla_set_object_udas` / `tekla_set_udas_by_filter` do not call `CommitChanges()` afterwards | Implemented; verify on your template. TODO(windows): whether `Modify()` is needed for every object type — `ApplyUdaUpdates` ignores its result and swallows its exception, so the UDA tools count a field as written once `SetUserProperty` accepted it (backlog §4) |
| Bulk UDA import (v0.8.0) | the UDA write above per object (`tekla_set_udas_from_file`), then one `CommitChanges()`; an exception from it is reported as `unknown` (it used to be swallowed and read as `committed`) | ⚠️ Ran live in preview only (Tekla 2021, 3155 — the commit that added it; the CHANGELOG note is corrected accordingly). TODO(windows): an `apply=true` run on a scratch model |
| Scope = selection | `EnumerateSource` switches scan to `Model.UI.ModelObjectSelector().GetSelectedObjects()` when `ObjectQuery.UseSelection` | Implemented; verify selection scan |
| Generic property read | `tekla_get_properties` → `TryGetAttributeValue` (report props + UDA + built-ins) | Implemented; verify report-property names |
| Assembly grouping | `ASSEMBLY_POS` report property as assembly mark (no `GetAssembly()` in hot path) | Verify `ASSEMBLY_POS` is populated after numbering |
| Create beam | `new Beam(Point, Point)` + `Profile/Material/Class/Name` + `Insert()` | ✅ Signatures verified via reference (`Beam(Point, Point)`, `Boolean Insert()`) |
| Create plate | `new ContourPlate()` + `AddContourPoint(new ContourPoint(Point, null))` + `Insert()` | ✅ Verified (`AddContourPoint(ContourPoint)`, `ContourPoint(Point P, Chamfer C)`) |
| Modify part | set `Profile.ProfileString`/`Material.MaterialString`/`Class`/`Name`, `Beam.StartPoint/EndPoint`, then `Modify()` | ✅ Verified (`StartPoint/EndPoint { get; set; }`, `Modify()`) |
| Swap handles | swap `Beam.StartPoint` ↔ `Beam.EndPoint` then `Modify()` | ✅ Signatures verified |
| Delete | `ModelObject.Delete()` | ✅ Verified (`Boolean Delete()`) |
| Commit | `Model.CommitChanges()` once after a batch | ✅ Verified (`Boolean CommitChanges()`) |
| Coordinate system | `Model.GetWorkPlaneHandler()` + `SetCurrentTransformationPlane(new TransformationPlane())` to force global before mutating, restore after | ✅ Signatures verified (`TransformationPlane()` ctor, `Get/SetCurrentTransformationPlane`); ⚠️ **runtime: confirm placement on model** |
| Origin tag | `SetUserProperty("MCP_ORIGIN", …)` on created/modified objects | ✅ `SetUserProperty(String, String)` verified; confirm persistence after commit |
| Grids | `GetAllObjectsWithType(GRID)` → `Grid.CoordinateX/Y/Z`, `LabelX/Y/Z`, `GetCoordinateSystem()`; parsed by Core `GridMath` | ✅ **verified live (Tekla 2023, 3219, 2026-09-29)**: real labels are space-separated in line order (`"1 2 … 20"`, `"А Б В Г Д"`, `"0.000 +0.200 …"`; extra labels beyond the lines are ignored); Z is ABSOLUTE (`"0.00 200.00 300.00"` labelled `0.000 +0.200 +0.300`); `n*step` repeats a spacing; a second grid had its own origin (−4950, −7250, −260) with axes returned as 1000-mm vectors (normalized). ⚠️ X/Y plain tokens are treated as SPACINGS per Tekla's documentation — the live grids used only repeats, so an irregular plain X/Y string is not yet verified |
| Part position | `Part.Position` → `Plane/Rotation/Depth` + offsets; copied field-by-field or parsed from DTO strings | ✅ Signatures/enums verified; ⚠️ **runtime: verify LEFT/RIGHT and FRONT/BEHIND orientation on live beams** |
| Control lines | `ControlLine.Line.Point1/Point2` | ✅ Signatures verified; ⚠️ live enumeration not yet verified |
| List components | `Part.GetComponents()`; `Connection.GetPrimaryObject/GetSecondaryObjects`, `UpVector`, `AutoDirectionType`, `Status`. `tekla_find_connections` (v0.8.0, tool layer) = `FindObjects` over the part filter (which enriches every part, i.e. one `GetSolid()` each) + `GetComponents()` per part, capped by `partLimit` | ✅ Signatures verified; ⚠️ custom connection runtime behavior not yet verified; no live run of `tekla_find_connections` recorded |
| Create connection | `new Connection`, `Name`, `Number`, `SetPrimaryObject`, `SetSecondaryObjects`, `UpVector`, `LoadAttributesFromFile`, `Insert` | ✅ verified live (Tekla 2023, 2026-07-27): system connection inserted, `MapComponent` round-trips name/number/pair/UpVector. A geometry commit runs before insert. One connection per pair — see "Known model-layer quirks" |
| Modify connection | `Connection.UpVector`, `AutoDirectionType`, `BaseComponent.LoadAttributesFromFile`, `Modify` | ✅ verified live (2026-07-27): UpVector persists ONLY under `AUTODIR_NA`; `AUTODIR_BASIC` returns true and discards it |
| Replace connection | `FindComponentsOnPair` → `Delete()` → `CommitChanges()` → `Insert()` | ✅ verified live (2026-07-27): insert on an occupied pair fails; succeeds once the delete is committed |
| Reference metadata | `ReferenceModelObject.GetReferenceModel()`, `ReferenceModelObjectAttributeEnumerator`, report-property fallbacks; newer custom-attribute API invoked reflectively | ✅ common signatures compile against Tekla 2021; ⚠️ exporter/version key names vary |
| Reference custom attributes | Duplicate-tolerant replay of the internal sequence `DelegateProxy.Delegate.GetReferenceModelObjectCustomAttributes` → `ListExporter.ImportStringList` (all reflective; confirmed by decompiling Tekla 2023). Tekla's own public wrapper `Dictionary.Add`s `"key;value"` rows and THROWS on duplicate attribute names — the internal replay keeps every row; the public wrapper stays as fallback for other versions | ✅ verified live (Tekla 2023, 2026-07-23): 24 attributes for an IFC window that previously errored; ⚠️ internal surface must be re-checked per Tekla version |
| Reference faces | `ModelInternal.Operation.GetReferenceModelObjectFaces(Identifier)` → capped global point lists + derived AABB (`aabbSource: "tekla-faces"`) | ✅ common overload compiles against Tekla 2021; ⚠️ **internal API and world-coordinate behavior require live verification on rotated/scaled/base-point IFCs**; v0.7.0 field report: throws for IFC overlay windows — see IFC fallback |
| Reference IFC fallback | `IfcPlacementReader` (TeklaMcp.Core, pure C#) parses the reference IFC by GlobalId: `IFCLOCALPLACEMENT` chain → world origin + axes, unit-scaled to mm; insertion via `ReferenceModel.Position/Scale` (+ `Rotation`/`ActiveFilePath`/`BasePointGuid` read reflectively — newer members). Reads `.ifczip`/`.zip` (Tekla's `DataStorage\ref` cache — often the ONLY on-disk copy; `ActiveFilePath` points there) and plain `.ifc`; tries every existing copy (cache first, then `Filename`) until the GlobalId resolves. Project length unit = the `LENGTHUNIT` referenced from `IFCUNITASSIGNMENT` — files carry auxiliary length units (Renga IFC4: project `MILLI METRE` + bare `METRE`) and last-wins scales ×1000 | ✅ verified live (Tekla 2023, 2026-07-23) against `3219-АР.ifc` window `0VZkpIecn7$9mG$7iL8u45`: `ifc-file` placement + estimate AABB match the exact `tekla-faces` AABB; ⚠️ **runtime: verify Rotation semantics, base-point offsets and `Scale ≠ 1` overlays live** |
| Reference lookup by IFC GUID | `ReferenceModel.GetReferenceModelObjectByExternalGuid(String)` invoked reflectively over `GetAllObjectsWithType(REFERENCE_MODEL)` | ⚠️ API availability varies by Tekla version; falls back with a clear message |
| Export: coordinate system | `ModelObject.GetCoordinateSystem()` → `Origin`, `AxisX`, `AxisY`; Z derived as X×Y (documented definition), all normalized | ✅ Signature verified via reference (`CoordinateSystem GetCoordinateSystem()` on `ModelObject`); ⚠️ **runtime: not yet verified per part type** |
| Export: contour polygon | `ContourPlate.Contour` / `PolyBeam.Contour` → `Contour.ContourPoints` (an `ArrayList` of `ContourPoint : Point`) | ✅ Signatures verified (`ArrayList ContourPoints { get; set; }`, `ContourPoint` inherits `Point`); ⚠️ **runtime: bent/lofted plates not verified** |
| Export: centre of gravity | `GetReportProperty("COG_X"/"COG_Y"/"COG_Z")` | ⚠️ standard part report properties; **confirm they are populated for `CustomPart`/`Brep` live** |
| Reference export source | `ReferenceModel.GetChildren()` when one model is named, else `GetAllObjectsWithType(REFERENCE_MODEL_OBJECT)`; model matched via `ReferenceModel.Identifier` (it inherits `ModelObject`) | ✅ Signatures verified (`ModelObjectEnumerator GetChildren()`); ⚠️ **runtime: not yet verified against a large IFC overlay** — no live run of `tekla_export_reference_objects_file`'s default path (faces off, IFC-file estimates) is recorded; with `includeFaceAabb=true` it froze Tekla 2021 (see below), so that ships off |
| Curve geometry: centerline | `PolyBeam.GetCenterLinePolycurve()` → `Polycurve` (`IEnumerable<ICurve>`) of `LineSegment` / `Arc`; `Arc.StartPoint/ArcMiddlePoint/EndPoint/CenterPoint/Radius/Angle/Length/Normal` | ✅ compiles against 2021–2026; ✅ **verified live (Tekla 2023, 3219, 2026-09-29)** on I30M monorails, D30/D24 anchors and PL40*4 flats: `Angle` is RADIANS, `Length` = R·Angle, `ArcMiddlePoint` is the ANGULAR midpoint, `Normal` = normalize((start−center)×(mid−center)), `StartDirection` = unit(start−center), `StartTangent` = direction of travel. The polycurve is the true centerline, offset from the reference line by the position (PL40*4 with Plane=RIGHT: centerline R 344 vs rounding X = 346). An `ARC_POINT` bend comes back as TWO arcs split at the arc point (merged by `CurveMath.MergeArcs`). ⚠️ Boolean parts / fittings are NOT applied: a D30 anchor with a `BooleanPart` has centerline 1380.1 mm vs `LENGTH` 1480.1 mm (the tool warns). `CheckReportedArc` cross-checks Radius/Angle/Length against the points on every call, so a per-version semantic change shows up as a warning. TODO(windows): Tekla 2023 is the only version seen; a failing `GetCenterLinePolycurve()` on another version is reported as a warning (issue #15 was filed on 2025) |
| Curve geometry: straight parts | `Part.GetCenterLine(false)` → first/last point | ✅ used for `Beam`; ⚠️ on a PolyBeam it returns a SEGMENTED polyline (19 points for one 90° bend) — never derive arcs from it |
| Curve geometry: chamfers | `ContourPoint.Chamfer` → `Type` (`CHAMFER_NONE/LINE/ROUNDING/ARC/ARC_POINT/SQUARE/SQUARE_PARALLEL/LINE_AND_ARC`), `X`, `Y`, `DZ1`, `DZ2` | ✅ verified live: `ROUNDING` X = fillet radius on the reference line, tangent points X from the corner along both legs of a 90° corner; `ARC_POINT` marks the point an arc passes through |
| Curve geometry: view projection | `MatrixFactory.ByCoordinateSystems(global, View.DisplayCoordinateSystem)` via `GlobalToViewMatrix`, the SAME helper `coordinateSpace=model` uses in the content tools | ✅ shared code path; ⚠️ **not yet exercised live on an open drawing** (no drawing was open during the 2026-09-29 run); verify on a rotated single-part drawing |
| Schematic: context | `Model.ModelObjectSelector.GetObjectsByBoundingBox(Point, Point)` (Tekla's spatial index; approximate boxes, every hit re-checked) | ✅ compiles 2021–2026; ✅ verified live (3219): a 18 × 5 × 20 m region → 546 parts in ~2 s |
| Schematic: geometry | `Beam.StartPoint/EndPoint`, `ContourPlate/PolyBeam.Contour.ContourPoints`, `PolyBeam.GetCenterLine(false)` (segmented — right for drawing, wrong for dimensions), `BoltGroup.BoltPositions` (bolts via `GetAllObjectsWithType(BOLT_ARRAY/BOLT_CIRCLE/BOLT_XYLIST)` when no region is given), `Part.GetSolid()` AABB as a fallback capped at 300 per scene | ✅ verified live (3219): 20 000 parts ≈ 5.7 s (whole-model overview, capped). TODO(windows): an object that faults during remoting materialization is skipped (stderr) and counts as "no drawable geometry" — mirrors the drawing enumeration, never seen live here |
| Views | `ViewHandler.GetVisibleViews()` → `View.Name/DisplayType/ViewProjection/WorkArea`, `IsPerspectiveViewProjection()` | ✅ verified live (Tekla 2023): returns every OPEN view, covered ones included; `Name` is the bare name ("3D"), the window title is "View 4 - 3D"; the section views of 3219 are `DISPLAY_3D` with narrow work areas |
| Camera | `ViewCamera { View }` + `Select()` → `Location`, `DirectionVector`, `UpVector`, `ZoomFactor`, `FieldOfView`; `Modify()` to apply | ✅ `Select()` verified live: `DirectionVector` is the direction the camera LOOKS along (3D view looked along (−0.37, −0.93, 0.04) from +Y); `ZoomFactor` is documented as m/px but the live values (8.9 for a close 3D view, 98–152 for whole sections) behave like **mm per pixel**; ⚠️ **`Modify()` (rotate + restore) not yet exercised live** — TODO(windows): does the target stay in view after a rotation |
| Zoom | `ViewHandler.ZoomToBoundingBox(View, AABB)` | ✅ compiles 2021–2026; ⚠️ **not yet exercised live** |
| Temporary colours | `ModelObjectVisualization.SetTransparencyForAll(TemporaryTransparency)`, `SetTemporaryState(List<Identifier>, Color)`, `ClearAllTemporaryStates()` | ✅ compiles 2021–2026; ⚠️ **not yet exercised live**; docs: permanent representation returns on redraw or clear — TODO(windows): do the temporary states survive the redraw that follows a zoom |
| Temporary text | `GraphicsDrawer.DrawText(Point, String, Color)` (active rendered view only), removed with `ViewHandler.RedrawView(View)` | ✅ compiles 2021–2026; ⚠️ **not yet exercised live** — placement and that the redraw removes it are assumptions |
| View pixels | Win32 `PrintWindow(renderSurface, hdc, PW_RENDERFULLCONTENT)` — not a Tekla API; see "Viewport capture" below | ✅ **verified live (Tekla 2023, Windows 10 19045)**: clean DirectX view in ~25 ms, overlapping windows excluded |

### Viewport capture (`tekla_capture_view`)

The Open API has no screenshot call (no member mentions one, 2021–2026). Probed read-only on Tekla
2023 (model 3219, 2026-09-29):

- Window tree: `HwndWrapper[TeklaStructures.exe;…]` (main, title "Tekla Structures - <model path> -
  <active view>") → `MyFakeWindow1` → `AfxMDIFrame140` → `MDIClient` → one `AfxFrameOrView140` per
  open view, titled "View N - <View.Name>" → the render surface (class `Afx:…`, title "dakit external
  view for zkit"), the largest visible descendant. `WM_MDIGETACTIVE` on the MDI client names the
  active view. The model path in the main title picks the right Tekla when several run.
- `PrintWindow(surface, hdc, PW_RENDERFULLCONTENT)` → the rendered view, ~25 ms, **even with other
  applications and Tekla's own dialogs on top**. `PrintWindow` without the flag → a blank frame.
- It returns the main window's composition in the surface rectangle: a view covered by another MDI
  view comes back as the covering view + side panel. Covered views are therefore refused; only the
  active view or tiled views can be captured.
- ⚠️ A desktop copy (`CopyFromScreen`/`BitBlt`) of the same rectangle captured an overlapping
  Explorer window listing the user's private files. The server must never capture the screen.
- The capture runs under per-monitor DPI awareness (`SetThreadDpiAwarenessContext`) so window
  rectangles and pixels agree on scaled displays — ⚠️ only exercised at 100 % scaling so far.
- The server must run in the user's desktop session (a stdio child of the MCP client does); a
  service in session 0 cannot see Tekla's windows.

### Drawing capture (`tekla_capture_drawing`, issue #31)

Probed read-only on Tekla 2021 (model 3155, GA drawing [268] on an A2 sheet 594×420, editor as the
user opened it, 2026-10-16):

- Window tree: the drawing editor is one more MDI child of the same `MDIClient` as the model views —
  `AfxFrameOrView140` titled with the drawing type letter and mark ("G   [268]"), maximized, with one
  child (class `Afx:…`, title "View_10 window_1") that draws the sheet. The model view ("View 1 -
  3D-view") stays open behind it. The main title becomes "Tekla Structures - <model path> - G   [268]".
- `PrintWindow` returns the sheet with and without `PW_RENDERFULLCONTENT` (GDI drawing, unlike the
  DirectX model view), ~40 ms for 2523×1208. The window rectangle includes a 2-px sunken border
  (grey/white lines); the capture keeps only the client area.
- The Open API has no drawing-editor zoom or scroll position (2021–2026: only
  `DrawingInternal.LayoutManager.ZoomToLayout`, which zooms the LAYOUT editor). The sheet is
  therefore located on the picture: freshly opened, the sheet filled the editor's height — left,
  right and top edges drawn as full-length lines, the bottom edge on the window border — at
  1703 px / 594 mm = 2.867 px/mm, sheet left edge at client x = 408. The title-block frame (20/5 mm
  margins) is the next rectangle inside and does NOT have the paper's aspect ratio.
- View frames: `View.GetAxisAlignedBoundingBox()` = `Origin + FrameOrigin` and `Width × Height`, in
  sheet paper mm with the origin at the sheet's lower-left corner (sheet AABB 0,0–594,420). Both
  views of the drawing, cropped with that mapping, framed exactly what Tekla drew for them.
- End to end through the tool (own MCP client, same session): sheet zoomed out inside the window →
  four edges at 1.964 px/mm, sheet and view crops correct; zoomed in on a plan → `scope="visible"`.
- ⚠️ A first version took title-block CELLS for the sheet: zoomed in on the title block, the cells
  around "Лист / №док. / Подпись" (91×65 px) matched A2's aspect ratio to 0.3 %. Table lines run on
  past a cell's corners, the sheet's edges do not — `SheetLocator` now rejects a rectangle whose edge
  lines continue beyond a corner.
- With a drawing open, `tekla_capture_view` without `viewName` captured the drawing window as "the
  active view" (title "G   [268]") — it does not tell model views from the drawing editor yet.
- ⚠️ Not verified: the window title and a drawn sheet edge on 2022–2026; display scaling above
  100 %.

### Cost of a whole-model export (why the exchange tools page)

Measured on the field model (3155, ~65 700 parts, Tekla 2021): `Part.GetSolid()` + AABB ≈ **1.5 ms
per part**, so a full geometric export is ~90–100 s of pure API time. MCP clients abort the request
at ~60 s and the reply is lost even when the server finishes — hence `maxObjects` + `cursor` +
`append` on `tekla_export_parts_file`, and the `<path>.status.json` sidecar as the out-of-band
completion record. `GetAllObjects()` alone costs ~50 s on a 400k-object model; the part-type chain
(`GetAllObjectsWithType` × 8) does the same scan in ~5 s.

### ⚠️ `GetReferenceModelObjectFaces` can wedge Tekla itself (field report, 2026-08-13)

Running `ModelInternal.Operation.GetReferenceModelObjectFaces` in a loop over an IFC overlay in
model 3155 (Tekla 2021 SP7) left **Tekla unresponsive with one core pegged**. Killing the MCP
client process did **not** release it: by then the work had been handed to Tekla, and nothing on
the client side can interrupt it. Resident memory fell in steps (2043 → 1476 → 958 MB) while CPU
kept climbing, so it was computing rather than deadlocked — but it had not returned 35+ minutes
later. Same internal API that the v0.7.0 report saw *throw* for IFC overlay windows.

Consequences baked into the code:

- `tekla_export_reference_objects_file` has **`includeFaceAabb=false` by default**. The exact
  face-derived AABB is opt-in; the default path uses IFC-file placement estimates, and every row
  says which it got via `aabbSource`.
- The tool description tells the agent to probe an untried reference model with `maxObjects=5`
  first and report the cost.
- `maxSeconds` bounds a page that is merely *slow* — it is checked between objects and therefore
  **cannot** bound one call that never returns. Do not present it as protection against this.

There is no server-side fix for the underlying behavior: the Open API offers no cancellation, and
the script escape hatch's execution deadline has the same blind spot (it can abort the worker
thread, not the computation inside Tekla). Treat any per-object internal `Operation.*` call over a
whole reference model as capable of taking the application down, and gate it accordingly.

An AABB spanned by a face set that hit the per-object budget is too small and is labelled
`aabbSource="tekla-faces-truncated"` rather than reported as exact.

## Known model-layer quirks (verified live)

The drawing layer is labelled experimental, but the MODEL layer has its own sharp edges. These
were reproduced on live Tekla 2023 (2026-07-27) after a field report; each one previously cost an
agent a long debugging detour because the API reports success while doing something else.

### 1. `Connection.UpVector` is only stored under `AUTODIR_NA`

Setting `UpVector` and calling `Modify()` returns **true** under `AUTODIR_BASIC`, but the vector
is silently recomputed from the members and the written value is lost. The identical write with
`AutoDirectionType = AUTODIR_NA` persists.

```
BASIC: Modify()=true, CommitChanges()=true → re-read UpVector = (0,0,1000)   // the OLD value
NA:    Modify()=true, CommitChanges()=true → re-read UpVector = (1000,0,0)   // as written
```

`ModifyConnections` therefore switches a component to `AUTODIR_NA` whenever an explicit
`UpVector` is supplied and the caller did not name a mode; `tekla_modify_connections` /
`tekla_create_connection` warn when a caller pins a non-NA mode *and* passes a vector.

### 2. Tekla canonicalizes `Part.Position` on commit

A written Position comes back in an equivalent-but-renamed form, so a naive read-back looks like
the write was lost. Verified on a live beam:

| Written | Stored and read back |
|---|---|
| `Rotation=TOP`, `RotationOffset=45` | `Rotation=BACK`, `RotationOffset=-45` |
| `Rotation=TOP`, `RotationOffset=180`, `Plane=LEFT` | `Rotation=BELOW`, `RotationOffset=0`, `Plane=RIGHT` |

The physical orientation is correct in every row — the offset is folded into the enum quadrant.
**Do not treat `RotationOffset == 0` as proof the write failed.** This affects the Open API and
the dedicated tools identically; there is no discrepancy between them.

### 3. Write results must be read back from the database

Because of (2), echoing the in-memory object after `Modify()` reports values the model does not
agree with. `ModifyParts`, `ModifyConnections` and `CreateConnections` re-select every committed
object by GUID after `CommitChanges()` and map *that*. Keep this when adding write paths — the
alternative is a tool that confidently contradicts the next read.

The same honesty applies to the outcome (backlog §4, `Core/WriteProgress`): there are no
transactions — `Insert`/`Modify`/`Delete`/`SetUserProperty` are in the model as soon as they
return, and `CommitChanges()` flushes rather than commits. A failure after the first of those
calls is therefore reported as `unknown`, never as "not written". `ModifyParts` now treats
`Modify() == false` as a refusal and `DeleteObjects` treats `Delete() == false` the same way.
TODO(windows): confirm live that a no-op `Modify()` of an unchanged part returns true, and
break the connection mid-batch on a scratch model to see the `unknown` path end to end.

### 4. One connection per primary/secondary pair

Tekla **rejects** `Connection.Insert()` when the pair already carries a connection (the failure
surfaces as a plain "rejected connection insert"). Swapping a node type is therefore
delete → `CommitChanges()` → insert, and the intermediate commit is required. This is what
`ConnectionSpec.ReplaceExisting` does; verified live (insert on an occupied pair failed, the same
insert succeeded after the delete was committed).

### 5. Component names differ between the UI and the API

The Tekla UI shows a component as `…ГК (1)` where the API's `Name` is `…ГК 1` (and custom
components carry Cyrillic names in full). Filtering on a name copied from the UI silently matches
nothing. Read names from `tekla_list_connections` / `tekla_find_connections` and copy identity
from an existing detail rather than retyping it.

### 6. Custom-component insertion is attribute-file sensitive

Field report: `LoadAttributesFromFile("standard")` followed by `Insert()` failed for custom
components that inserted fine without the attributes call, or when copied from an existing
detail. Arbitrary custom-component attributes cannot be enumerated through the API, so the
reliable path is **copy from a working source detail** (`tekla_copy_connection`) and only pass
`attributesFile` when a specific saved set is genuinely required. Not yet reduced to a minimal
repro — treat as environment/component dependent.

### 7. Every `GetUserProperty` overload succeeds for a set UDA

Verified live on Tekla 2021 (model 3155, 300 beams, read-only, 2026-10-16; issue #21): for an
attribute that is SET, the string, int and double overloads of `ModelObject.GetUserProperty` all
return **true**, and only the one matching the stored type returns the value — the string
overload gives `""` for an integer or double, the int/double overloads give `0` for a string. An
attribute that is not set returns false from all three. "Try string, then int, then double"
therefore read every numeric UDA as blank (exported empty, `udaIsEmpty` true, the import's
non-empty guard open).

The backend reads by the DECLARED type (`Core/UdaValues`): `UserPropertyItem { Name }.Select()`
gives `Type` (`TYPE_INT`/`TYPE_DOUBLE`/`TYPE_STRING`) in ~6 ms per name — cached per model; the
whole `CatalogHandler.GetUserPropertyItems()` list (620 items) took ~5 s. Names are
case-sensitive (2021 defines both `comment` and `COMMENT`). Names the catalog does not declare
(plugin attributes such as `DIMENSION_A`, `MCP_ORIGIN`) answer `Select() == false`; for those a
non-empty string is a string, and a `""` is resolved once per name through
`GetAllUserProperties`, whose boxed values carry the stored type. Writes use the declared type
too: a string UDA keeps `"123"` a string (servers up to v0.8.1 stored it as an integer, which the
string overload then reads as `""`), and a value that does not parse as a declared number is
refused before anything is written. Option lists (raw index vs. displayed label) are not mapped
yet — values are the raw stored numbers.

## Drawing API implementation notes

`Tekla.Structures.Drawing.dll` is referenced only by the `net48` live backend and uses the same
`$(TeklaVersion)` as the other Tekla packages. The calls below are signature-checked against the
common 2021 reference surface. The drawing layer arrived in v0.7.0 and is still **experimental**;
v0.8.0 changed only its connection handling (guard, reconnect, no more empty lists without a
connection) and write outcomes (a lost connection during apply → `unknown`). Apart from a v0.7.0
smoke test on Tekla 2023 (which found and fixed the `DetailMark` enumeration fault), what is
stated below and the v0.9.0 live run on Tekla 2021 (2026-10-19, a test copy of model 3155: a new
GA drawing with a plan by frame, a section, straight and radius dimensions, custom and copied
marks, standalone detail/section marks, attribute files, labels, rescale, save), the Drawing API
path has **not** been exercised against a live Windows drawing editor.

| Area | API | Status |
|---|---|---|
| Connection/editor state | `new DrawingHandler()`, `GetConnectionStatus()` (a real round trip, unlike Model's — a false answer triggers the same in-process reconnect, 2021–2023), `GetActiveDrawing()`; `EnsurePublished(Drawing)` before the first client | ✅ 2021 signatures; ✅ the Drawing client keeps working after a client swap (Tekla 2023, 2026-09-30); ⚠️ live editor transitions unverified |
| Drawing enumeration | `DrawingHandler.GetDrawings()`, `DrawingSelector.GetSelected()`, `DrawingEnumeratorBase.AutoFetch` | ✅ 2021 signatures; ⚠️ Drawing List selection behavior unverified |
| Drawing identity | `DrawingInternal.DatabaseObjectExtensions.GetIdentifier(DatabaseObject)` → ID/ID2/GUID | ✅ 2021 signature; ⚠️ internal/version-sensitive and best-effort |
| View identity | `DrawingInternal.DatabaseObjectExtensions.GetIdentifier(DatabaseObject)` (own ID); `GetViewIdentifier` means containing view | ✅ 2021 signatures; ⚠️ internal/version-sensitive and best-effort |
| Drawing metadata | `Drawing.Mark/Name/Title*`, issue/lock/freeze/master/ready flags, dates, `UpToDateStatus`, `GetPlotFileName` | ✅ 2021 signatures; ⚠️ nullable/default semantics unverified |
| Model links | assembly/part/cast-unit identifiers; `DrawingHandler.GetModelObjectIdentifiers(Drawing)` | ✅ 2021 signatures; ⚠️ GUID/ID coverage by drawing type unverified |
| Open/save/close | `SetActiveDrawing`, `SaveActiveDrawing`, `CloseActiveDrawing(save)` | ✅ 2021 signatures; ⚠️ UI and unsaved-change behavior requires live validation |
| Drawing creation | `AssemblyDrawing`, `SinglePartDrawing`, `CastUnitDrawing`, `GADrawing`, then `Insert()` / `CommitChanges()` | ✅ 2021 constructors/signatures; ⚠️ live numbering/editor preconditions unverified |
| AutoDrawing | `Automation.AutoDrawingRule`, `Automation.DrawingCreator.CreateDrawings` | ✅ 2021 signatures; ⚠️ saved rule resolution/status is environment-dependent |
| Metadata edit | assign drawing properties, `Modify()`, `CommitChanges(message)` | ✅ 2021 signatures; ⚠️ writable-field restrictions vary by drawing/status |
| Lifecycle | `IssueDrawing`, `UnissueDrawing`, `UpdateDrawing`, `Drawing.Delete`, `Drawing.PlaceViews` | ✅ 2021 signatures; ⚠️ exact active-editor/numbering restrictions need live validation |
| PDF output | `DPMPrinterAttributes`, `PrintDrawing` with output/color/orientation/paper/scaling enums | ✅ 2021 signatures; ⚠️ printers, paths, naming and enum behavior are environment-dependent |
| View enumeration | `Drawing.GetSheet().GetViews()`, `View` frame/scale/restriction/coordinate systems | ✅ 2021 signatures; ⚠️ units and view-type behavior need live validation |
| Sheet geometry/layout | `Drawing.GetSheet()` width/height/origin/frame + drawing `Layout.SheetSize`/size mode | ✅ 2021 signatures; ⚠️ auto-size semantics need live validation |
| Basic view creation | `View.CreateFrontView/CreateTopView/CreateBackView/CreateBottomView/Create3dView` | ✅ 2021 signatures; ⚠️ sheet placement and default attributes unverified |
| GA model-view creation | `new View(ContainerView, ViewCoordinateSystem, DisplayCoordinateSystem, AABB[, attributes])`, `Insert()` | ✅ 2021 signatures; ⚠️ axes/restriction/paper placement need live validation |
| Section/detail views | `CreateSectionView`, `CreateCurvedSectionView`, `CreateDetailView` plus mark attributes | ✅ 2021 signatures; ✅ depth and look direction (Tekla 2021, issue #34): box z ∈ [−depthUp, +depthDown], +z toward the viewer, the view looks along the cut direction rotated +90° in the source view; a zero depth gives the box no thickness on that side (refused now); ⚠️ the `ViewAttributes` passed here are NOT applied on 2021 (parent filters/marks, 0 bolts) — the file is loaded after creation |
| View edit | `View.Modify/Delete`, width/height/origin/scale, `RotateViewOnAxis*`, `RotateViewOnDrawingPlane` | ✅ 2021 signatures; ⚠️ rotations and frame effects unverified |
| Object enumeration | placed `View.GetObjects/GetAllObjects`, sheet `ContainerView.GetObjects`, `DrawingObjectSelector.GetSelected/SelectObjects` | ✅ 2021 signatures; ⚠️ selection and recursive ordering unverified |
| Object identity | DrawingInternal identifier plus enumeration-index fallback | ✅ 2021 signature; ⚠️ ID may be zero and index is intentionally ephemeral |
| Object metadata | drawing `ModelObject.ModelIdentifier`, `IHideable`, type-specific geometry, optional database-object UDAs | ✅ 2021 signatures; ⚠️ geometry/visibility/UDA availability varies by type |
| Coordinate transform | `MatrixFactory.ToCoordinateSystem(view.DisplayCoordinateSystem).Transform(point)` | ✅ common signature; ⚠️ global-to-view orientation must be checked on rotated/mirrored views |
| Graphics/annotations | `Text`, `Line`, `Rectangle`, `Circle`, `Arc`, `Polyline`, `Polygon`, `Cloud`, `Symbol`, `LevelMark` | ✅ 2021 constructors/signatures; ⚠️ insertion/attributes/bulge behavior unverified |
| Dimensions | straight and curved dimension-set handlers, `AngleDimension`, `RadiusDimension` | ✅ 2021 signatures; ✅ straight-set distance units and radius point order (Tekla 2021, issues #26/#27, see "Dimension quirks"); ⚠️ radius/curved distance units and attributes unverified |
| Object marks | `View.GetModelObjects(Identifier)`, `new Mark(ModelObject)`, optional insertion/attributes | ✅ 2021 signatures; ⚠️ represented-object and duplicate-mark behavior unverified |
| Mark content (issue #32) | `Mark.Attributes.Content` (`ContainerElement`: `PropertyElement.Name/Value`, `TextElement`, `GetUnformattedString()`), `DrawingObject.GetRelatedObjects()` → drawing `ModelObject.ModelIdentifier` | ✅ 2021 signatures; the field workaround script read exactly these on Tekla 2021; ⚠️ the listing itself, `WeldMark` (different attributes) not covered |
| Mark merge/split | `Drawing.Operations.Operation.MergeMarks` / `SplitMarks` | ✅ 2021 signatures; ⚠️ mark compatibility/result identity unverified |
| Object edit | `IMovableRelative.MoveObjectRelative`, `IHideable.Hideable`, `Attributes.LoadAttributes`, `Modify/Delete` | ✅ 2021 signatures; ⚠️ capability varies by concrete object type |
| Drawing origin tag | drawing `DatabaseObject.SetUserProperty("MCP_ORIGIN", ...)` + `Modify()` | ✅ common database signature; ⚠️ support/persistence varies by object/environment |

### Drawing addresses and coordinate spaces

The public Drawing API has no single durable ID property across drawings, views, and child
objects. The backend (since v0.7.0) tries the DrawingInternal extension methods inside `try/catch`. If a drawing ID is
unavailable, its MCP key falls back to an escaped composite of type, associated model GUID,
sheet number, mark, and name. That fallback can change when public properties change. View and
object indices are only enumeration positions; re-list after inserts/deletes and prefer non-zero
ID/ID2 pairs.

Drawing content uses:

- `view`: target-view local/display-coordinate-system coordinates;
- `model`: global model coordinates transformed through `View.DisplayCoordinateSystem`;
- `sheet`: drawing-paper millimetres on `Drawing.GetSheet()`.

View placement/frame and dimension-line distances use paper millimetres; section/detail points
are source-view-local and section depths are model millimetres. Read-side object geometry is
returned in the coordinate system Tekla exposes for that object; callers should use the
coordinate systems returned by `tekla_list_drawing_views` instead of assuming global values.

### Dimension quirks (issues #26, #27)

- **`StraightDimensionSetHandler.CreateDimensionSet(…, Distance)` takes VIEW units**, not paper mm
  — verified live on Tekla 2021 (v0.8.1, plan view at 1:50): `distance = 8` put the dimension line
  8 model-mm (0.16 paper mm) off the parts and the set read back `Distance = 8`; `400` gave the
  intended 8 paper mm. The Open API docs call `StraightDimensionSet.Distance` paper mm. The line
  is offset from the OUTERMOST point of the set along the up direction. The tools keep paper mm as
  their contract and multiply by `View.Attributes.Scale` (`DimensionMath.PaperToViewDistance`;
  the sheet counts as 1).
- **Reading behaves like writing** (Tekla 2021, truss node views at 1:5/1:10): `StraightDimensionSet.Distance` reads back in view units at the view's CURRENT scale. After a scale change Tekla keeps the line at the same paper offset by itself, so the value read doubles from 1:5 to 1:10 although nothing moved — an agent that "fixed" it doubled the real offset. The listing reports both `dimensionDistance` (as read) and `dimensionDistancePaperMm`.
- With the default FREE placing Tekla moved dimension lines away from nearby marks, so the requested offset was not kept; `Placing.Placing = Placings.Fixed` keeps it (`placing=fixed`).
- `AngleDimension.Distance` and `CurvedDimensionSetBase.Distance` are documented as paper mm and
  are passed unchanged; `RadiusDimension.Distance` is undocumented and passed unchanged
  (`TODO(windows)`). None of the three is verified live yet.
- **`RadiusDimension` draws its arc CLOCKWISE (view XY) from point 1 to point 3**, whatever point 2
  — verified live on Tekla 2021 on five arcs (R1715, R2500 ×3, R2800): a counter-clockwise arc
  passed start → mid → end comes out as the complementary, near-full circle; the radius value is
  right either way. `DimensionMath.OrderArcClockwise` swaps points 1 and 3 for counter-clockwise
  input (a warning says so) and refuses collinear points. Rounded input points shift the value
  (`R1714.5` for R1715); take the points from `tekla_get_part_curve_geometry`'s view block.

### Enumerating view objects with AutoFetch: one DetailMark empties the view (Tekla 2021)

With `DrawingEnumeratorBase.AutoFetch = true` (set since v0.7.0) Tekla fetches the whole snapshot
when the enumerator is CREATED, and a `DetailMark` cannot be serialized
(`DetailMarkSymbolAttributes` is not `[Serializable]`). On Tekla 2021 the
`SerializationException` therefore comes out of `View.GetObjects()` itself — not out of
`MoveNext()`, where `SafeMoveNext` would have skipped the object (that is what v0.7.0 saw on
2023). Before v0.9.0's fix, one detail mark in a view (a standalone callout, or the mark of a
detail view) made `tekla_list_drawing_objects` answer `[]` for the whole drawing, and modify,
delete, `keepMarkOffsets` and `renameMark` found nothing. `ReadOwnedObjects` now reads such an
owner again without AutoFetch (one object per `MoveNext`, under a lock, AutoFetch restored); the
detail mark then enumerates fine (live, 2026-10-19). A read-only script that ran before any
listing had enabled AutoFetch enumerated the same view without errors — that is how the cause was
found.

### View placement and view attribute files (issues #33, #28)

- `View.Origin` is where the MODEL origin lands on the sheet, not the frame: a plan restricted to
  X 55 200…62 600 at 1:50 with origin 720,150 lands ~1 100 mm off the sheet (Tekla 2021, field
  report). Frame margins (grid labels, ~13–23 mm) exist only after the insert. `placeBy=frame_*`
  therefore inserts, commits, reads `GetAxisAlignedBoundingBox()` (sheet paper mm) and moves the
  origin by the difference (`Core/Geometry/ViewPlacement`), then commits again. ⚠️ The bounding
  box right after the insert is not verified live (`TODO(windows)` in `PlaceViewsByFrame`).
- `View.Attributes.LoadAttributes(name)` + `Modify()` overwrites scale and view size from the
  file — and also the view **label** (`Attributes.TagsAttributes`) and the view **Name** (~20
  detail/section views, Tekla 2021). Working recipe: keep tags, name, scale and restriction box;
  load; restore them; `Modify()`; `Select()`, restriction box (and origin); `Modify()` again.
  `tekla_modify_drawing_view attributeFile` does that and reports the view's model-object count
  before and after. File names are used verbatim: `" Truss node"` (leading space) loads only with
  the space. Reloading recreates marks for newly visible parts only.
- **`LoadAttributes` rewrites the `TagsAttributes` object it holds IN PLACE** (Tekla 2021,
  2026-10-19, read-only script: the reference kept before the load showed the file's label after
  it, `ReferenceEquals` true). So "keep tags, load, restore" restored the file's label. The server
  loads the file into a NEW `View.ViewAttributes` and takes scale, label and label position from
  the view's untouched attributes (`LoadViewAttributeFile`); verified live afterwards: the label
  stays, scale/box/origin/name stay, and the file's filters apply (449 → 372 objects).
- After `LoadAttributes` + `Modify`, `GetAxisAlignedBoundingBox()` returns the OLD box within the
  same call — re-list views before laying them out.
- A section created by `View.CreateSectionView` gets a mark named by Tekla (`"1"`), not the view
  name, so `renameMark` (which looks for a mark named like the view's old name) finds nothing and
  says so (Tekla 2021, 2026-10-19).
- **The view frame includes HIDDEN marks** (Tekla 2021): hidden member marks stay at their parts'
  midpoints, often far outside a detail view's restriction box, and still extend
  `Origin + FrameOrigin`/`Width × Height` and push the view label. Moving each hidden mark to its
  leader start (or the restriction-box centre) made frames hug the visible content. Placement by
  frame warns when a view has hidden marks.
- **Tekla caches view filters by attribute-file NAME within a session** (verified on Tekla 2021 by
  counting parts in the view): after editing `<name>.vi.npfilter`, loading `<name>` again keeps the
  old neighbour filter, while edits to the `.vi` itself apply. Save under a new name instead.

### Drawing editor preconditions

- Drawing status/list/QA can run without an active drawing.
- View/object/content calls require an active drawing.
- Creating drawings and AutoDrawing require the drawing editor to be closed.
- A drawing cannot be deleted, updated, or printed while active; update also requires current
  numbering.
- `PlaceViews()` is intended for the matched active drawing.
- `CloseActiveDrawing(save: false)` discards unsaved changes and remains preview-by-default in
  the MCP tool.

### Useful report properties

`WEIGHT`, `WEIGHT_NET`, `LENGTH`, `HEIGHT`, `WIDTH`, `AREA`, `VOLUME`, `PROFILE`, `MATERIAL`,
`CLASS`, `NAME`, `ASSEMBLY_POS`, `PART_POS`, `PHASE`. Full list in Tekla documentation
(Template/Report properties section).

Profile facts, verified live on Tekla 2023 (model 3219, 2026-09-29): `PROFILE_TYPE` (`RO` round
tube, `RU` round bar, `I`, `B` plate/flat, …), `PROFILE.DIAMETER` (O51X3.5 → 51, D30 → 30),
`PROFILE.PLATE_THICKNESS` (tube wall: 3.5). ⚠️ `HEIGHT`/`WIDTH` are NOT profile dimensions on a bent
PolyBeam: a bent D30 anchor reports `HEIGHT = 2655.98` (and `WIDTH = 30`). Use the `PROFILE.*`
properties for section sizes.

## Windows build environment

- Windows x64; Tekla Structures installed and running with a model open.
- .NET SDK 8+ and .NET Framework 4.8 Developer Pack.
- `Tekla.Structures`, `.Model`, `.Drawing` and `.Catalogs` (new in v0.8.0) are compiled against
  the NuGet version given by `-p:TeklaVersion`, which must match the installed Tekla's year — or
  against the install's own DLLs with `-p:TeklaBinDir` (local `<Reference>` + `<HintPath>`, not
  copied to the output).

## MCP SDK on .NET Framework 4.8

The MCP C# SDK targets `netstandard2.0` + `net8.0`. It should work on `net48`, but
transitive dependency conflicts (`System.Text.Json`, `Microsoft.Extensions.*`) may require
binding redirects (`AutoGenerateBindingRedirects` is enabled in the server project).

If the single-process `net48` build fails to start, consider the two-process fallback
described in [architecture.md](architecture.md).

## Roslyn scripting on .NET Framework 4.8 (tekla_run_csharp)

The script escape hatch uses `Microsoft.CodeAnalysis.CSharp.Scripting` 4.9.2 (the last line
targeting `netstandard2.0`, so one package serves both server builds).

**Verified on live Tekla 2023 (2026-07-08)**: read-only scripts compile and execute against a
real ~400k-object model; `Print(...)` + JSON return value work; results match the dedicated
tools (e.g. beam count 4367 == `tekla_count_objects`); policy blocks (`Console`, `System.IO`,
`#r`) and compile errors (CS1061 + guidance) behave as designed. Also verified on macOS against
the 2023 NuGet DLLs: policy → compile pipeline, all default imports resolve (mock backend,
`TEKLA_MCP_SCRIPT_REF_DIR`).

**Native DLLs in the reference glob (issue #15).** Both backends glob `Tekla.Structures*.dll`
(and `Tekla.Dialog*.dll` / `Tekla.*.dll`), and Tekla 2025 ships a NATIVE
`Tekla.Structures.Native.DbvDatabase.dll` next to the managed API. `MetadataReference.CreateFromFile`
does not validate the image — it only prefetches the bytes — so a native (or garbage) file becomes a
reference without an exception and EVERY compile then fails with `CS0009`. `ScriptEngine.BuildReferences`
therefore admits a file only when `PEReader` finds managed metadata and an assembly manifest
(`IsReferenceableAssembly`). Checked against all 374 DLLs in a Tekla 2023 `bin` (95 native): identical
verdicts to `AssemblyName.GetAssemblyName`, and all 29 `Tekla.Structures*.dll` stay referenced.
Unit tests use a hand-built PE32 image without a CLI header (`ScriptReferenceTests`). Shipped in
v0.8.0; not yet confirmed on a Tekla 2025 install (the issue #15 reporter's machine is the only one).

### Assembly loading history (constraints that must not be violated)

`TeklaAssemblyResolver` now simply `Assembly.LoadFrom`s the matching per-version install's
DLLs — plain and policy-free. `Assembly.Location` is real again, and script metadata
references start from the loaded Tekla assemblies plus the DLL files in the resolver's folders
(`TeklaAssemblyResolver.ProbeDirectories`; Drawing/Dialog/Datatype/Plugins included) — see
`TeklaModelService.SelectScriptReferences`.

**Tekla 2026 split layout (issue #17, field report on 2026.0.57099.0, 2026-09-30).** The 2026
install keeps `Tekla.Structures.Model.dll`, `Trimble.Remoting.dll` and `DotNetKit.dll` in `bin`, but
`Tekla.Structures.dll` and `Tekla.Structures.Internal.dll` ONLY in `bin\Net48Runtime`; Tekla's own
process finds them through `<probing privatePath="Net48Runtime"/>` and a codeBase in
`TeklaStructures.exe.config`, which an external process does not inherit. The NuGet packages point
the same way: `Tekla.Structures` 2024–2026 ship `net48` + `netstandard2.0`, `Tekla.Structures.Model`
2026 is `netstandard2.0` only, and the 2026 Model references `Trimble.Remoting`, `DotNetKit`,
`Newtonsoft.Json`, `Polly`, `SemanticDb.NET`, `Microsoft.Extensions.Logging.Abstractions` 9 and
`Microsoft.Bcl.AsyncInterfaces` 10. v0.8.0 failed there twice:

1. it searched `bin` only → `FileNotFoundException: Tekla.Structures, Version=2026.0.0.0`;
2. with `Tekla.Structures` supplied from `Net48Runtime` (the reporter's codeBase workaround), its
   dependencies `Trimble.Remoting`/`DotNetKit` were never resolved. The LoadFrom context probes a
   DLL's dependencies in that DLL's OWN folder only, so every bind that crosses `bin` ↔
   `Net48Runtime` reaches the handler — which answered `Tekla*` names only. `DelegateProxy`'s type
   initializer failed, and the Open API turned that into `connected=false` plus "Is Tekla running
   with a model open?" while it was.

While an install keeps the API in one folder (2021 `nt\bin\plugins`, 2023 `bin`; both local
installs checked), the parent-folder probing hides both gaps — that is why 2021/2023 never showed
them. The resolver now:

- searches `TeklaAssemblyResolver.ProbeDirectories`: the API folder, then `Net48Runtime` when it
  exists (`TeklaBinLayout.ProbeDirectories` — the order of Tekla's own config: app base, then
  privatePath);
- answers ANY name found there except satellite `*.resources` and the server's own `TeklaMcp.*`.
  Outside `Tekla*` the file must BE the requested assembly (`TeklaAssemblyProbe.Accepts`: same name,
  the requested public key token, version ≥ requested — what Tekla's own redirects hand out); every
  failed bind of the process reaches this handler, and Tekla's folders hold hundreds of third-party
  DLLs. The server's own redirected dependencies (`Microsoft.Extensions.Logging.Abstractions`,
  `Microsoft.Bcl.AsyncInterfaces`, both up to 10.0.0.7) bind from the server folder before the
  handler is ever asked;
- keeps the Tekla-side binds it could not satisfy (`LoadProblems`, at most 8,
  `TeklaAssemblyProbe.ConcernsTekla`) and reports them in `tekla_get_connection_info`
  (`assemblyLoadProblems`, `teklaAssemblyFolders`) and at the head of `NotConnectedMessage` /
  `DiagnoseConnectionFailure`. The latter checks for a failed assembly bind BEFORE its IOException
  branch: `FileNotFoundException` is an `IOException` and used to read as "Tekla process is gone".
  `GetConnectionInfo` also catches what fails while `ProbeConnection` is being COMPILED (it mentions
  Tekla types) — the first symptom on 2026 reached the agent as a bare `FileNotFoundException`.

Verified: unit tests (`TeklaBinLayoutTests`, `TeklaAssemblyProbeTests`); a harness with real Tekla
2023 files laid out like 2026 — the non-GAC `Tekla.Structures.WebBrowser` and
`Tekla.Common.Geometry.Shapes.Tools` in `Net48Runtime`, their dependencies `Newtonsoft.Json`,
`LibTessDotNet` and `DotNetKit` in `bin`, binds triggered with `Module.ResolveType` on TypeRef tokens
(no Tekla code runs): the v0.8.0 2023 release fails every cross-folder bind, the fix resolves all of
them, refuses a too-new `DotNetKit 2099` and reports a missing `Trimble.Remoting` with both folders;
a read-only live run on Tekla 2021 (2026-10-01: connection, list, summary, `tekla_check_csharp`, API
reference r3) with `assemblyLoadProblems: []`. A live 2021/2023 run cannot reproduce the 2026
failure on the maintainer's machine: the GAC holds `Tekla.Structures*` 2021 and 2023, so the core
API binds from there. TODO(windows): a real 2026 install (the reporter's); the 2024/2025 layouts
are unknown — `Net48Runtime` is handled wherever it appears.

**What the CLR caches when a bind fails** (probed on .NET Framework 4.8 with a fake strong
assembly, 2026-09-29):

- An exception THROWN by an `AssemblyResolve` handler is cached for the AppDomain: the handler
  is never called again for that assembly and every later bind rethrows it. A handler that
  returns null is asked again next time. So the resolver must never throw. On a version
  mismatch it returns null, and the "wrong build" message comes from `EnsureVersionMatch`
  instead.
- A failed static initializer (TypeInitializationException) is cached for good, even when the
  handler returned null. That is why `TeklaModelService`, whose static fields hold Tekla enum
  tables, is created through `TeklaBackendFactory` only after the version check passes. The DI
  container retries a singleton factory that threw (checked with
  Microsoft.Extensions.DependencyInjection 8).
- Compiling a method that merely mentions a Tekla type binds its assembly, even when that code
  path never runs. Decisions that must work without the Open API (e.g. skipping alignment for
  2024+ builds) belong in a method that mentions no Tekla type.

Two hard-won constraints from the universal-build era (the PR #10 failure matrix) still apply to
ANY future change here:

- **Never combine an `AssemblyResolve`-based resolver with anti-GAC bindingRedirects.** On
  .NET Framework `Assembly.Load(byte[])` (unlike `LoadFile`) APPLIES binding policy to the
  image's identity, so a `Tekla.* → 2999.9.9.9` redirect turns the resolver's own load into a
  bind for 2999.9.9.9 — a circular resolve ending in FileNotFound (with a re-entrancy guard)
  or StackOverflow/hangs (without). Verified live twice: cbe716b and the d167ff4 re-attempt
  (reverted).
- **Do not switch to `Assembly.LoadFile` either.** It binds in a separate load context whose
  dependency binds re-entered `AssemblyResolve` until StackOverflow on live Tekla (the
  original issue #7 crash).

The old issue #7 failure mode — a stale GAC copy at the compiled version binding silently
while a different Tekla runs — is now caught by `TeklaAssemblyResolver.EnsureVersionMatch`
(called per operation from `EnsureTeklaReady`): the tools fail fast with the "wrong build for
this Tekla version" message instead of failing cryptically on the remoting channel.

## Windows verification of v0.9.1

Tested on 2026-11-23 using Tekla Structures 2026 SP5, Open API 2026.0.64612.0,
and the net48 server built against NuGet 2026.0.3.

- A frame of six columns and seven beams yielded 13 sampled parts out of 20 requested,
  `truncated=false`, 13 objects with weight and 2709.21 kg total. QA found all 13
  unnumbered marks. The HEA300 column was centered on its insertion point.
  Material preview showed S235JR while a separate read still showed S355J2. Apply verified S235JR.
- The 1004 catalog item supplied `Base plate (1004)` via its UI name. End plate 144
  returned 10 children and Base plate 1004 returned 117 through `Detail`. Both list and find
  returned child types and both objects carried `MCP_ORIGIN`.
- Missing GUID and closed-editor reads returned explicit status objects. Script checks hid the
  41 references on success, included them on request and on compile errors, and distinguished
  collection insertion from Tekla, delegate and unresolved calls. A malformed script retained
  the mutation diagnostic after the fix.
- An unnumbered drawing retained its requested name and model GUID. Update refused stale
  numbering. After numbering, title, mark content and model GUIDs were available on read-back.
  A closed editor yielded `No active drawing.` and a sheet text preview used sheet coordinates.
- The three-point through arc returned radius 1300 mm and center (500, -1600). The 2026
  editor rendered the complementary segment on the original patch. After adapting the native
  endpoints and `IsLargeArc`, captures of two sheet arcs showed the requested minor and major
  sweeps. Other Tekla versions still need visual verification.
- An up-to-date closed drawing returned `true` from `PrintDrawing` without creating the
  requested PDF on this installation. The server now checks the target for a changed file
  with PDF header and end marker. An unconfirmed print reports `unknown` and omits its path
  from `outputFiles`. A successful live PDF export remains outstanding.
- On 2026-11-24 a positional `Component.Insert()` for 1004 with `kind='system'` returned
  false and left an orphan `ControlPoint` with an empty GUID at the input coordinates. The
  preview left the point count unchanged. `ComponentItem.Select("", 1004)` reported
  `DETAIL`, allowing the server to refuse this combination before insertion. Other failed
  positional component inserts report an uncertain outcome.
- Re-verified on 2026-12-07 on Tekla 2026 SP5 (`playground.db1`, Open API `2026.0.64612.0`,
  `net48` build against NuGet `2026.0.3`, cleaned back to the 24-object baseline):
  - **Rotated IFC overlay (#44):** inserted a synthetic IFC2X3 model at `(1000, 2000, 0)` with
    scalar `Rotation=0` and `Rotation3D` `AxisX=(0,-1,0), AxisY=(1,0,0)` (−90° about Z). For a
    local column at `(5000, 1000, 0)` (400×400×3000), both `tekla_get_reference_geometry` and
    `tekla_export_reference_objects_file` returned `solidAabb`
    `[1800..2200, -3200..-2800, 0..3000]` (`aabbSource='tekla-report-bbox'`),
    `placementOrigin=(2000, -3000, 0)` (`placementSource='ifc-file'`, matching Tekla to 0 mm),
    `overlayTransform.source='rotation3d'` / `overlayCoordSystem`, and the `Rotation` vs
    `Rotation3D` warning.
  - **Selective export time budget (#45):** exported `entityFilter='IFCCOLUMN'` across a 200-object
    IFC overlay (2 `IFCCOLUMN`, 198 rejected `IFCBEAM`) with `maxSeconds=0.15`. All 16 truncated
    pages (including 14 consecutive pages with `written=0`) stopped in 0.157–0.183 s wall time;
    resuming via `cursor=nextCursor, append=true` covered all 200 objects in 17 pages and wrote
    exactly the 2 `IFCCOLUMN` rows.
  - **PDF export (#49 F10):** `tekla_export_drawings_pdf` verified a fresh 2,804-byte GA PDF on
    disk (`%PDF-` … `%%EOF`) while a failed un-numbered assembly PDF print kept `outputFiles=[]`.
  - **Pre-insert detail guard, drawings & read-only mode:** `#1004` with `kind='system'` was
    refused in both preview and apply with 0 orphan `ControlPoint`s (`16 -> 16`); `kind='detail'`
    inserted 117 children; GA drawing mark `contentText` update read back immediately as `NEW_MK`;
    `tekla_get_drawing_model_objects` resolved all 3 model GUIDs after save; `TEKLA_MCP_READ_ONLY=1`
    on the live `net48` server served 50 tools with `serverReadOnly=true` and blocked writes.
- Verified in `v0.9.2` on 2026-12-29 on Tekla 2026 (`playground.db1`, `net48` build against NuGet
  `2026.0.3`, cleaned back to the 24-object, 0-drawing baseline):
  - **Model database fingerprint (#48 §11):** `tekla_get_connection_info` populated
    `modelLastSavedUtc` (`2026-11-24T07:21:52Z`), `modelDbSizeBytes` (`42834`) and
    `modelFingerprint` (`42834:639311017125903895`).
  - **Position overrides & global work plane (#54 items 3 & 5):** `tekla_create_column`
    (`rotation='TOP'`, `rotationOffset=45`, `plane='MIDDLE'`, `depth='MIDDLE'`) and
    `tekla_create_plate` (`depth='FRONT'`, `depthOffset=10` → `minZ=10`, `maxZ=30`, `centerZ=20`)
    committed; `endX=6000` matched consistently across `tekla_get_object_by_guid`,
    `tekla_select_objects`, `tekla_modify_part(apply=false)` and `tekla_delete_objects(apply=false)`.
  - **Numbering-audit export fields & `ReferenceModel` pre-filter (#25 §2 & §3):**
    `tekla_export_parts_file` populated `partPos` (`P-0(?)`), `partPrefix` (`P`),
    `partStartNumber` (`1`), `assemblyPrefix` (`A`), `assemblyStartNumber` (`1`), `phase` (`1`),
    `ownerAssemblyGuid`, `ownerAssemblyId` and `mainPartGuid` (`parentAssemblyGuid` was `null` in
    the flat assembly). `tekla_find_objects(type='ReferenceModel')` succeeded cleanly (`[]`).
  - **Strict selector validation & coverage (#58):** refused `tekla_delete_drawings(keyIn=';')`,
    `tekla_modify_drawing_objects(objectIds='12002:typo')` and
    `tekla_delete_drawing_objects(types=';')`; `tekla_find_drawing_issues(limit=1)` returned
    `limit=1`, `checkedCount=1`, `truncated=false`.
  - **Drawing UDAs (#59):** `Drawing.GetUserProperty`/`SetUserProperty` + `Modify()` +
    `CommitChanges()` succeeded on both closed and active drawings (preview, apply, read-back via
    `tekla_list_drawings(udaNames=...)` and `tekla_get_active_drawing(udaNames=...)`, clearing a
    string UDA, and `activeOnly=true` with `saved=false`).
  - **Drawing marks & selection enumeration (#56):** `Mark` (`LeaderLinePlacing`), `LevelMark`
    (`InclinedLeaderLine`) and `Text` created, modified (`MCP_MARK_MOD`), listed (all 11 objects,
    no `SerializationException`), selected (5), read back via `tekla_get_selected_drawing_objects`
    (5) and deleted (5).

## Live validation still pending

The following checks require additional Tekla environments or test models. See the tables
above and [the backlog](backlog.md) for version-specific coverage.

**New in v0.9.2**

- **`tekla_capture_view` `activate=true` (`ViewHandler.SetActiveView`/`GetActiveView` via
  reflection), `ids` and `externalGuids`:** unit-tested and compiled across 2021–2026, not yet
  run interactively against a live Tekla window (the automated shell had `MainWindowHandle=0`).
- **Non-empty `ReferenceModel` metadata and nested `parentAssemblyGuid`:** `playground` had 0
  reference models and no nested assemblies.
- **Tekla 2021–2025 live runs** for `v0.9.2` changes (only Tekla 2026 was requested/tested).

## Issue #60 Tekla 2021 Field Notes & v0.10.0 `Operation.CopyObject` Gate

Verified field observations reported from a ~232 MB multi-user Tekla 2021 (CP1251) session (#60):

- **`TSD.Text` quirks (Tekla 2021):** forward slash `/` triggers stacked-fraction rendering
  (`+/-40`, `t8/t6`, `A/B`); long lines (~95–100+ chars) or strings >~1000 chars silently clip or
  corrupt at the right edge; `Text.Modify()` / `MoveObjectRelative()` can leave stale GDI
  dirty-rectangle artifacts visible in `tekla_capture_drawing` until manual redraw (`Ctrl+R`).
- **`.vi` / `.vi.filter` authoring (Tekla 2021, relevant to #29):** nested parentheses
  `(A && B) || (C && D)` are misparsed (`||` acts as `&&`) — use flat expressions
  (`PHASE == 10 && (A || B || C)`); automatic bolt marks on GA views require `vsm.create 0` and
  `vsm.in_all_views 1`; `.vi` files use CP1251 + CRLF overall, while Cyrillic inside embedded
  `ContentString* "<?xml ... encoding=\"UTF-8\" ...>"` stays raw UTF-8 bytes.
- **Unfiltered `view.GetObjects()` (Tekla 2021):** enumerating `PickerInput` throws
  `SerializationException` in addition to `DetailMark` — always enumerate with typed
  `view.GetObjects(new[] { typeof(...) })`.

**`Operation.CopyObject` live gate (Tekla 2026, `playground.db1`, 2026-12-29) — `tekla_copy_objects` rejected (#48 §1):**

- Starting from 24 objects, inserting 1 beam + 1 contour plate + 1 `BoltArray` + 1 shop `Weld`
  brought the model to 35 objects.
- Calling `Operation.CopyObject(part, vector)` on the **parts alone** increased the count by +13
  (`35 → 48`) and **automatically duplicated both the bolt group and the weld** onto the copied
  parts (`bTBolts=1`, `bTWelds=1`).
- Also calling `Operation.CopyObject` explicitly on the bolt group and weld created **2×
  duplicates** (`48 → 52` on translation, `52 → 69` on 90° rotation with `bRBolts=2`, `bRWelds=2`).
- Deleting the copied parts, bolts, and welds left **4 orphan `ControlPoint` objects** with empty
  GUIDs (`00000000-...`, IDs from the `BoltArray` positions), requiring explicit cleanup to return
  from 28 back to 24 objects.
- Decision: **do not ship `tekla_copy_objects`** until a hack-free copy strategy is proven.

**`v0.10.0` live verification notes (Tekla 2026, `playground.db1`, 2026-12-29):**

- **IFC4 Open API (`tekla_export_ifc`):** verified via `Tekla.Structures.Model.xml` and live run:
  the trailing string parameter on both 8-param (`CreateIFC4ExportFromAll` /
  `CreateIFC4ExportFromSelected`) and 10-param (`CreateIFC4ExportFromSelectedAndTheirAssemblies`)
  overloads is `basePointGuid` (not `settingsFile`); on the 10-param overload,
  `attributesOverridesFileNames` precedes `propertySets`; `IFCExportFlags.IsAssembliesEnabled` is
  deprecated in Tekla 2026 in favor of `IncludeAssemblyHierarchy` (we set both reflectively). Passing
  `"__Name__"` / `"ByObjectClass"` and a full `.ifc` path wrote the exact file (`10245` bytes, no
  double `.ifc`, SHA-256 verified, `ModelHandler.IsModelSaved()` reported `modelHasUnsavedChanges=true`).
- **`new TSD.Mark.MarkAttributes(related, file)`:** on Tekla 2026, passing a nonexistent attribute
  filename (`no_such_mark_attr_xyz`) does **not** throw — it returns empty `Content`, which silently
  wiped existing mark content (`isEmptyMark=true`). `TeklaDrawingContentService` now refuses an
  empty `rebuilt.Content` before assigning `mark.Attributes` (verified live: throws and preserves
  the existing mark).
- **`ModelObject.SetPhase(new Phase(n))`:** returns `false` when phase `n` does not exist in
  `Model.GetPhases()` (e.g. `playground.db1` ships with only `1:Phase 1`). Error messages in
  `CreateParts` and `ModifyParts` now note that only existing phases can be assigned.
- **Confirmed accuracies on Tekla 2026:** fixed anchored `TSD.Text` (`middle_left`, `GOST type A
  Tekla`, `3.5 mm`) landed at `boundingMin.x = 40.04` for target `40.0` (`0.04 mm` delta);
  `TransformDrawingPoints` round-trips (`model↔view`, `view↔sheet`) had `0 mm` error;
  `ModifyBoltGroup` cleared `[100, 100]` to `[350]` with no trailing stale spacing;
  `GetDrawingViewBom` returned both parts (`372.051 kg`, phases `10`/`20`), `2` bolts and `2` welds.
  `tekla_create_drawing_table` (`16` objects), multiline/symbol/font-preserving `Mark` edits,
  `MarkAttributes(related, "standard")` load, and direct `SectionMark` `markName` rename all passed.

**`v0.10.0` Wave 2 live verification notes (Tekla 2026, `playground.db1`, 2026-12-30):**

- **`RebarMesh.Insert()` managed validation (`RebarMeshParametersCheck`):** inspecting IL in
  Tekla 2026's `Tekla.Structures.Model.dll` showed `CatalogName == ""` is explicitly rejected with
  `ArgumentException: RebarMesh is not valid for insert, required info missing`. Defaulting an empty
  `CatalogName` to `"CUSTOM"` (and initializing `StartHook`/`EndHook`, `OnPlaneOffsets`, and non-zero
  `Length`/`Width` for `RECTANGULAR_MESH`) fixed insertion (`8/8`, `2750 mm`, `3.002 kg`). Client-side
  validation runs before `progress.BeginWrite()` so missing fields report `not_written` instead of
  `unknown`.
- **`RebarGroup` report properties on Tekla 2026:** `LENGTH_TOTAL` returned `false`; `LENGTH`
  returns per-bar length (`1162.058 mm`). `MapRebar` now falls back to `LENGTH * NUMBER` when
  `LENGTH_TOTAL` is unavailable or `<= 0` (`18592.9 mm` for 16 stirrups) and `WEIGHT` when
  `WEIGHT_TOTAL` is unavailable or `<= 0`. With `Grade="A500C"` (absent from `playground.db1`'s
  catalog) `WEIGHT_TOTAL` was `0`; with `Grade="Undefined"`, Tekla returned `11.472 kg` for the
  stirrup group and `3.002 kg` for the mesh (`21.343 m`, `14.474 kg` combined in
  `tekla_rebar_schedule`).
- **`.vi` / `.vi.filter` / `.vi.npfilter` live round-trip (#29):** writing all three files to
  `<model>\attributes\`, reading back via `tekla_get_view_attributes`, loading onto a live GA view
  via `tekla_modify_drawing_view`, and rejecting a subsequent overwrite of the loaded name (prompting
  `_v2`) all passed on Tekla 2026. Files preserve CP1251 outer encoding and raw UTF-8 XML in
  `*ContentString*`.
- **Organizer XML interop (#24 Stage 1):** tested directly on copies of Tekla 2026's shipped
  `default.propertytemplate` (`15` columns) and GOST `.category` (`58` categories) XML files;
  `tekla_analyze_organizer_scope` matched `2` live parts and stamped the `.db1` fingerprint.
- **2021-vs-2026 API differences handled via reflection:** `ReferenceModel.Title`,
  `ReferenceModel.ActiveFilePath`, `ReferenceModel.BasePointGuid`, `ReferenceModel.Rotation`
  (obsolete CS0618 in 2026), and `BasePoint.IsLocked` (missing in 2021). `ReferenceModel.Revision.Time`
  is `DateTime` (formatted as ISO-8601 `"O"`).

- Tekla 2022, 2024 and 2025 still need local runtime verification. Restart recovery for Tekla
  2024–2026 also remains open. Issue #15 provides field evidence for 2025.
- **3-point `through` drawing arc** visual sweep verification on Tekla 2021–2025 (the
  endpoint/`IsLargeArc` swap is scoped to Tekla 2026).
- **Large real IFC overlays (#44, #45):** verified on a 200-object synthetic rotated IFC2X3
  overlay on Tekla 2026 SP5; confirm multi-thousand-object performance and `Rotation3D` on a
  production rotated overlay.

**New in v0.8.0**

- Reconnect after a Tekla restart **on Tekla 2021** (Tekla 2023 passed three real restarts) —
  backlog §1.
- The **`unknown` write outcome** end to end (break the connection mid-batch on a scratch model),
  and whether a no-op `Modify()` of an unchanged part returns true — backlog §4.
- **`tekla_get_part_solid`**: loop order/winding, `OriginPartId` on cut faces — backlog §5.
- **`tekla_save_model` / `tekla_open_model`**: whether a Tekla dialog (locked model, version
  upgrade) blocks `Open()` — backlog §5.
- **`tekla_create_component` with a real plugin**: does Run happen inside `Insert()` or at
  `CommitChanges()`, attribute types — backlog §5.
- **`tekla_list_catalog` UDA definitions with `details=true`** (do the items need `Select()`) —
  backlog §5. The component, material and profile catalogs were queried on 2026 SP5.
- The **`view` block of `tekla_get_part_curve_geometry`**: never run with a drawing open; check it
  on a rotated single-part drawing against `coordinateSpace=model` points.
- **`tekla_export_reference_objects_file`**: `includeFaceAabb=true` froze Tekla 2021 across an IFC
  overlay and ships OFF; the default path (IFC-file estimates) has no recorded live run.
- **`tekla_capture_view` side effects**: camera `Modify()` (rotate + restore),
  `ZoomToBoundingBox`, temporary colours/ghosting, `DrawText` numbers and their clean-up — only the
  plain active-view capture is verified (Tekla 2023), and only at 100 % display scaling.
- **`tekla_set_udas_from_file` with `apply=true`** (conflicting records, see the table)
  and multi-page analytics on large models.
- **Grids**: an irregular plain X/Y spacing string (the live grids used only `n*step` repeats).
- **Unfiltered count cost** (`GetSize()` took ~20 s on model 3219) — backlog §7.

**Carried over from v0.7.0 and earlier**

- Script timeout abort uses `Thread.Abort` (supported on net48, no-op catch on net8) — verify an
  aborted script doesn't wedge the Tekla remoting channel.
- The script mutation path (`allowMutations=true`) has not been run against a live model.
- v0.7 hardening added the remoting-free `tekla_check_csharp` compile-only path, source SHA-256,
  conservative model+drawing mutation detection, explicit execution-attempt semantics and
  partial-mutation warnings. Verify the check works with Drawing/Dialog types on each supported
  Tekla version. `Tekla.Structures.Drawing` is intentionally not a global script import because
  `Part` and `View` collide with Model/UI names; scripts should alias it explicitly.
- v0.7 drawing tools: validate DrawingInternal IDs/fallback keys, drawing-list/editor selection,
  lifecycle/create/AutoDrawing/print, view coordinate conversion and all supported content
  object types across the 2021–2026 release builds.
- "Server started before Tekla" flow: `Align()` retries until Tekla publishes its pipes, the
  resolver re-probes for the Tekla bin on demand, and since v0.8.0 a call while Tekla is down
  dials nothing (the poisoning guard above, verified on 2021 with Tekla closed). Verify the
  positive half: the first call after the model is opened connects without restarting the
  server, on 2021 and 2023.
- SESSIONNAME channel alignment (v0.7.0 field-report fix): on the live machine verify that
  (a) `tekla_create_beam` with `apply=true` creates the beam (stderr shows
  "write-path proxies initialized (ModuleManager configuration: …)"), and (b) the drawing
  tools connect. If several Tekla sessions run under different Windows sessions, verify the
  suffix choice or force `TEKLA_MCP_CHANNEL`.
- IFC placement fallback: ✅ verified live 2026-07-23 (Tekla 2023, `3219_Model_playground`)
  against the 3219-АР reference window `0VZkpIecn7$9mG$7iL8u45` — `placementSource:
  "ifc-file"` origin (-496, 5795.82, 9200) and the `ifc-placement-estimate` AABB match the
  exact `tekla-faces` AABB; resolved from the `DataStorage\ref\*.ifczip` cache (the original
  `.\INCOMING\*.ifc` did not exist on disk). Still TODO: a rotated (`Rotation ≠ 0`) and a
  scaled overlay, and a base-point model.
- Per-version fail-fast (issue #11): on a machine whose GAC holds a DIFFERENT Tekla version
  than the build (e.g. tekla2023 build, 2021 in the GAC), verify the dedicated tools work and
  that a deliberately wrong zip (e.g. tekla2021 on running Tekla 2023) produces the
  "wrong build for this Tekla version" message — and (v0.8.0) that starting the right Tekla
  afterwards recovers without a server restart.
