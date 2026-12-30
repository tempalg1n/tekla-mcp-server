---
name: tekla-large-models
description: >-
  Safety rules and fast query patterns for large and multi-user Tekla Structures
  models via Tekla MCP (tekla, tekla2021, tekla2026) and tekla_run_csharp.
  Use BEFORE running tekla_run_csharp scripts, whole-model queries, filter tests,
  or drawing view edits on live Tekla models — especially models with large .db1
  databases (50+ MB / 100k+ objects) or multi-user (.This_is_multiuser_model).
---

# Tekla Large & Multi-User Models — Safety Guide

## 1. Hard Bans: Calls That Freeze Tekla Uncancellably

Tekla Open API calls execute **synchronously on Tekla's main UI thread**. A `tekla_run_csharp` timeout does **not** cancel an in-flight Tekla IPC call — Tekla stays frozen until its internal C++ loop completes (tens of minutes on 200+ MB `.db1` models), blocking both the UI and the MCP server.

**NEVER do any of the following on a live Tekla model:**
- **NEVER call `ModelObjectSelector.GetObjectsByFilter(...)` or `GetObjectsByFilterName(...)`** — especially with inverted conditions (`!=`, `*NOTCONTAINS*`) or assembly-level properties (`AssemblyFilterExpressions.Phase`). It scans the entire model database without spatial bounds and also leaves a stray `GetObjectsByFilterTempFilter.SObjGrp` in `attributes\`.
- **NEVER call `ModelObjectSelector.GetAllObjects()`** — enumerates every bolt, weld, cut, fitting, and polygon (400k+ objects).
- **NEVER call `GetSolid()` inside a whole-model loop** or scan large enumerators without type filtering and caps.
- **NEVER retry a timed-out `tekla_run_csharp` or queue more MCP calls while Tekla is busy.** First check `TeklaStructures` CPU delta over 1.5–2 s via `Get-Process`: if it burns ~1 full core continuously, the previous IPC call is still running. Never kill `TeklaStructures` without the user's explicit instruction.

## 2. Fast & Safe Query Patterns (Use Instead)

1. **Check model scale cheaply first (0.1 s, no Tekla IPC):**
   - Check `<model>.db1` size (`> 50 MB` = large, `> 150 MB` = very large) and whether `.This_is_multiuser_model` exists in the model folder.
2. **Scope spatially or to the active drawing view:**
   - Prefer `tekla_find_objects(bboxMin, bboxMax, phase)`, `tekla_count_objects(bboxMin, bboxMax, phase)` and `tekla_find_connections(bboxMin, bboxMax, phase)` (backed natively by `GetObjectsByBoundingBox` in the global work plane).
   - For drawing view parts/bolts/welds without scanning the model, prefer `tekla_get_drawing_view_bom(viewId, viewId2)`.
   - In C# scripts for drawing view analysis, compute the global AABB from `view.ViewCoordinateSystem` + `view.RestrictionBox` and call **`ModelObjectSelector.GetObjectsByBoundingBox(minPt, maxPt)`**, then filter the small returned set in C# memory (`Part.Name`, `GetPhase()`, `GetAssembly()?.Name`).
   - For objects already visible on a view, use **`view.GetAllObjects(new[] { typeof(TSD.Part) })`** (fast, view-local).
3. **Inspect Tekla filter syntax without hitting the model DB:**
   - Call **`new Tekla.Structures.Filtering.Filter(expr).ToString()`** in memory (1 ms) — never pass `expr` to `GetObjectsByFilter` just to preview matches.
   - To dry-run a view filter, evaluate the rules in C# against the small list from `GetObjectsByBoundingBox`.
4. **Whole-model analytics and bulk export:**
   - Prefer dedicated streaming/paged MCP tools (`maxObjects` + `cursor`): `tekla_get_model_summary(includeWeights=false, maxObjects=...)`, `tekla_group_weight_by`, `tekla_sum_weight`, `tekla_list_distinct_values`, `tekla_export_parts_file`.
   - If C# model enumeration is unavoidable, use **`GetAllObjectsWithType(ModelObjectEnum.<CONCRETE_TYPE>)`** (e.g. `BEAM`, `CONTOURPLATE`), never `GetAllObjects()`, and cap/page iterations.

## 3. Multi-User & Drawing View Filter Guardrails

- **Always pass `expectedModelPath`** on every mutating MCP call when multiple Tekla instances/models are open (e.g. `tekla2021` and `tekla2026`).
- **Never edit or overwrite colleagues' attribute files** in `<model>\attributes\`. Create personal uniquely named files (`_<user>_<purpose>.vi`, `.vi.filter`, `.vi.npfilter`) — or delete temporary files after `view.Modify()` if not needed for reuse.
- **Session filter cache:** Tekla caches `.vi` / `.vi.filter` / `.vi.npfilter` by filename within a session. After editing a filter file, save it under a **new** name (e.g., `_v2`), or the view keeps the old filter.
- **Windows-1251 (CP1251) encoding (Tekla 2021 Russian locale):** Write `.vi`, `.vi.filter`, and `.vi.npfilter` in **CP1251** with CRLF (`\r\n`), never UTF-8 — otherwise Cyrillic names silently fail to match. Always read back and verify Cyrillic bytes/text.
- **Filter rules & quirks (Tekla 2021):**
  - "Does not contain" operator in `TITLE_OBJECT_GROUP` is `*NOTCONTAINS*` / `albl_DoesNotContain`.
  - Prefer `co_part` + `proPHASE` (numeric) over `co_assembly` + `proPHASE`. Note that secondary plates welded to an assembly can have a different `PartPhase` than the main part — check via `GetObjectsByBoundingBox` first.
  - When neighbour parts are enabled (`vnp.np_collect_by = 4` By extreme, `vnp.np_which = 3` All), exclusions (e.g., hiding `Балка`) **must be in both `.vi.filter` and `.vi.npfilter`**, otherwise excluded main parts fall through into neighbour parts.
  - `.vi` color integers match `Tekla.Structures.Drawing.DrawingColors` (`Blue = 162`, `Black = 153`, `Gray70 = 132`, `Yellow = 164`; `SolidLine = 1`).
- **Selected view detection:** `tekla_get_selected_drawing_objects` can return `[]` when a view frame is selected; verify with `DrawingHandler.GetDrawingObjectSelector().GetSelected()` or `tekla_capture_drawing`.

## 4. Pre-Flight Checklist Before Any `tekla_run_csharp`

1. Can a dedicated `tekla_*` tool do this? If yes, use it.
2. Does the script call `GetObjectsByFilter`, `GetObjectsByFilterName`, or `GetAllObjects()`? If yes, **stop and rewrite** with `GetObjectsByBoundingBox`, `view.GetAllObjects(Type[])`, or `GetAllObjectsWithType(...)`.
3. Is `GetSolid()` avoided in wide loops?
4. For writes: is `expectedModelPath` passed, user approval obtained, and no shared colleague file overwritten?
