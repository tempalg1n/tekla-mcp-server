<div align="center">

<img src="integrations/codex/tekla-mcp.svg" width="88" alt="Tekla MCP Server">

# Tekla MCP Server

**Native C# (.NET) Model Context Protocol (MCP) server for Tekla Structures (2021–2026).**<br>
Lets Claude, Codex, Cursor, and other AI assistants read, analyze, script, and — after a preview —
safely edit live Tekla Structures models and drawings via the Tekla Open API.

[![Release](https://img.shields.io/github/v/release/tempalg1n/tekla-mcp-server?color=1F5FA8)](https://github.com/tempalg1n/tekla-mcp-server/releases)
[![Downloads](https://img.shields.io/github/downloads/tempalg1n/tekla-mcp-server/total?color=1F5FA8)](https://github.com/tempalg1n/tekla-mcp-server/releases)
[![CI](https://github.com/tempalg1n/tekla-mcp-server/actions/workflows/ci.yml/badge.svg)](https://github.com/tempalg1n/tekla-mcp-server/actions/workflows/ci.yml)
[![Tekla Structures 2021–2026](https://img.shields.io/badge/Tekla%20Structures-2021%E2%80%932026-1F5FA8)](#supported-tekla-versions)
[![Tools](https://img.shields.io/badge/MCP%20tools-150-555)](docs/tools.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-555)](LICENSE)
[![Glama](https://glama.ai/mcp/servers/tempalg1n/tekla-mcp-server/badges/score.svg)](https://glama.ai/mcp/servers/tempalg1n/tekla-mcp-server)

[Quick start](#quick-start-windows) · [What it can do](#what-it-can-do) · [Safety](#safety) ·
[Tools](#tools) · [Skills](skills/README.md) · [Docs](#documentation)

English · [Русский](README.ru.md)

</div>

> [!NOTE]
> **v0.10.0 — active development.** Verified live on Tekla 2021, 2023 and 2026 models; tools and
> behavior may still change between releases. Using Tekla 2022, 2024 or 2025?
> [Tell us how it goes](#supported-tekla-versions).

## Why Tekla MCP Server

- **Native C# / .NET** — talks directly to the Tekla Open API with no Python/`pythonnet` bridge;
  ships as prebuilt per-version Windows ZIPs for Tekla Structures 2021–2026 plus a cross-platform
  `net8.0` mock server for CI and local testing without Tekla.
- **Safe on live production models** — preview-first writes (`apply=false` by default),
  `TEKLA_MCP_READ_ONLY=1` mode (66 read-only tools), `expectedModelPath` target lock, `MCP_ORIGIN`
  UDA audit trail, and SHA-256 approved sandboxed C# scripting.
- **Built for 400k+ object models** — streamed and cursor-paged aggregations, native
  `GetObjectsByBoundingBox` queries, file-exchange tools for bulk geometry/UDA sync, and
  field-proven [`skills/tekla-large-models`](skills/tekla-large-models/SKILL.md) playbooks.
- **150 tools in 7 toolsets** — 3D modeling, reinforcement/rebar, connections/components,
  bolts/welds, Organizer XML interop, IFC4/wireframe export, drawing automation, visual
  view/schematic capture, and C# Open API scripting, with `TEKLA_MCP_TOOLSETS` and
  `TEKLA_MCP_COMPACT=1` to keep LLM context compact.
- **MIT licensed** — free for personal and commercial engineering workflows.

## How it works

```mermaid
flowchart LR
    A["AI assistant<br/>Claude · Codex · Cursor"] -- "MCP over stdio" --> S["Tekla MCP Server<br/>150 tools"]
    S -- "Tekla Open API" --> T["Tekla Structures<br/>open model and drawings"]
```

The server runs on your computer next to Tekla: the assistant calls its tools, and the server
answers from the open model. It makes no network calls of its own — model data leaves the machine
only in what the assistant sends to its provider.

## What it can do

- 🔎 **Ask and analyze** — find and count objects, sum and group weights by profile, material,
  assembly or any UDA, discover attributes, check numbering, run QA checks, build rebar schedules,
  read Organizer XML templates and categories. Streamed and paged for models with 400k+ objects.
- 📐 **Read geometry** — part solids with cuts, exact arcs of curved members, grids, base points,
  IFC reference objects and bulk IFC → native conversion.
- 👁️ **See the model** — pictures of a live Tekla view or the open drawing, and server-drawn
  numbered schematics (beta), returned to the assistant as images.
- 📦 **Move bulk data through files** — export parts, IFC objects, IFC4, or node-merged wireframe
  JSON; write UDAs from a GUID-keyed file.
- 🏗️ **Edit the model** — create, modify and delete parts, reinforcement (rebar groups/meshes),
  bolts, welds, connections and components; set UDAs; save or switch models.
- 📄 **Work on drawings** *(experimental)* — list and check drawings; create, update, issue and
  print them; edit views, view filter attributes (`.vi`/`.vi.filter`), dimensions, marks and annotations.
- 🧩 **Script the rest** — policy-checked C# against the Open API, with signatures looked up in a
  reference generated from your own Tekla.

**Things to ask:**

> “Group all parts by `USER_FIELD_1` and show the weight per group.”<br>
> “I’ve selected some parts — sum their weight by profile.”<br>
> “Give me the radius, chord and arc length of this curved tube.”<br>
> “Which assembly drawings are issued but modified? Don’t open them.”

## Quick start (Windows)

1. Download the zip for **your** Tekla version from
   [Releases](https://github.com/tempalg1n/tekla-mcp-server/releases):
   `TeklaMcp.Server-v0.10.0-tekla2021.zip` … `-tekla2026.zip`. Each zip is built for one Tekla
   version and loads the Tekla DLLs from your installation.
2. Extract it to a folder, keeping all files together.
3. Open a model in Tekla Structures and add the server to your MCP client:

   ```json
   {
     "mcpServers": {
       "tekla": { "command": "C:\\Tools\\TeklaMcp-tekla2023\\TeklaMcp.Server.exe" }
     }
   }
   ```

4. Ask the assistant to call `tekla_get_connection_info`: it shows the open model and which Tekla
   the server talks to.

> [!TIP]
> **Codex:** run `codex\Install-CodexPlugin.ps1` from the zip instead of step 3 — it builds a
> Tekla MCP plugin card ([details](docs/setup.md#codex-plugin-card)).<br>
> **No Tekla at hand?** The `…-net8.0-mock.zip` (or `dotnet run --project src/TeklaMcp.Server` in
> a source checkout) serves a small synthetic model on any OS.

Requirements, troubleshooting and building from source: [docs/setup.md](docs/setup.md).

## Safety

| Guard | How it works |
|---|---|
| **Preview first** | Model and drawing writes take `apply=false` by default: they return a plan and change nothing, and the assistant is told to show it and ask before `apply=true`. Only UI actions (selection, view capture) happen at once. |
| **Honest results** | Every write says what happened — `outcome` (`planned`, `committed`, `partial`, `unknown`, …) — and where — `target` (model path, Tekla process). With `expectedModelPath`, a write aimed at another open model is refused before anything is written. |
| **Traceable** | Created and changed objects carry the `MCP_ORIGIN` UDA (with optional `TEKLA_MCP_SESSION_LABEL`); overlapping writes are rejected immediately as busy; Tekla's Ctrl+Z undoes committed changes. |
| **Approved scripts only** | Scripts are read-only by default; a mutating one runs only with the SHA-256 of the exact source the user approved. Scripts get no file, network or process access. |
| **Read-only mode** | `TEKLA_MCP_READ_ONLY=1` serves only the 66 read tools and blocks writes at runtime too. Every tool carries MCP annotations, so clients can approve reads and ask before writes. |
| **Your folders** | The file-exchange tools (including `tekla_export_ifc` and `tekla_export_wireframe`) use only folders under `TEKLA_MCP_FILE_ROOT` (default: `%LOCALAPPDATA%\TeklaMcp\exchange` and the model folder). PDF export prints to the path shown in its preview. |

## Tools

150 tools in seven toolsets. `TEKLA_MCP_TOOLSETS` can serve fewer of them, and
`TEKLA_MCP_COMPACT=1` trims tool descriptions to one line (`tekla_describe_tool` returns the full
guide on demand). Every tool, filter and convention: **[docs/tools.md](docs/tools.md)**.

| Toolset | Tools | What |
|---|---:|---|
| `core` | 9 | connection info & readiness, multi-instance list/select (2021–2023), model summary, numbering status, project info, base points, `tekla_describe_tool`, `tekla_report_gap` — always on |
| `model` | 56 | queries (native bbox/phase, `resolve_ids`), properties, geometry, grids, IFC references & converter, assemblies, catalogs, UDAs, part/rebar/connection/component/bolt/weld writes, generators, save/open |
| `analytics` | 14 | count, sum and group weights, distinct values, rebar schedule, Organizer XML interop, attribute search, UDA discovery, QA checks, selection |
| `files` | 5 | bulk export of parts and IFC objects, UDA import from a file, IFC4 export (Tekla 2022+), wireframe JSON export |
| `drawings` | 59 | drawing list and checks, drawing capture, lifecycle and PDF, views, view filter attributes (`.vi`/`.vi.filter`), view BOM, point transform, tables, dimensions, marks, annotations *(experimental)* |
| `scripting` | 5 | API reference search, check and run C# scripts |
| `visual` | 2 | `tekla_capture_view`, `tekla_render_schematic` *(beta)* |

When no tool fits, the assistant follows a ladder built into the server: a dedicated tool, then a
checked script, then `tekla_report_gap`, which drafts a ready-to-file issue.

## Configuration

All settings are optional environment variables, e.g. in the client's `env` block:

| Variable | Use it to |
|---|---|
| `TEKLA_BIN_DIR` | point at the Tekla Open API folder when auto-detection fails |
| `TEKLA_MCP_FILE_ROOT` | choose the folders the file tools may use (`;`-separated) |
| `TEKLA_MCP_READ_ONLY` | `1` = serve read tools only |
| `TEKLA_MCP_TOOLSETS` | serve only some toolsets, e.g. `model,analytics` |
| `TEKLA_MCP_COMPACT` | `1` = shorten tool descriptions to save context (`tekla_describe_tool` gives full docs) |
| `TEKLA_MCP_SESSION_LABEL` | tag concurrent sessions in `activeOperations`, busy rejections and `MCP_ORIGIN` |

All variables: [docs/setup.md](docs/setup.md#configuration).

## Agent Skills

Windows release zips bundle field-proven [`agentskills.io`](https://agentskills.io/) playbooks in
[`skills/`](skills/README.md) (starting with [`tekla-large-models`](skills/tekla-large-models/SKILL.md)).
Only workflows distilled from real production Tekla sessions are accepted — never synthetic guides
generated from source code.

## Supported Tekla versions

| Tekla Structures | Status |
|---|---|
| 2021, 2023, 2026 | ✅ run on live models by the maintainers |
| 2025 | 🟡 used in the field ([#15](https://github.com/tempalg1n/tekla-mcp-server/issues/15)) |
| 2022, 2024 | ⚪ built and compiled, not run yet |

Tekla 2024 and later talk over another transport (Trimble.Remoting), so automatic reconnect and
in-process instance switching are not active there yet. If you run any version not marked ✅, please
[open an issue](https://github.com/tempalg1n/tekla-mcp-server/issues) or
[start a discussion](https://github.com/tempalg1n/tekla-mcp-server/discussions) with the
`tekla_get_connection_info` output — `tekla_report_gap` drafts one for you.

## New in 0.10.0

- **End-to-end 3D, rebar, Organizer & drawing upgrades** ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60), [#51](https://github.com/tempalg1n/tekla-mcp-server/issues/51), [#29](https://github.com/tempalg1n/tekla-mcp-server/issues/29), [#24](https://github.com/tempalg1n/tekla-mcp-server/issues/24), [#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25), [#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48), [#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54), [#20](https://github.com/tempalg1n/tekla-mcp-server/issues/20), [#53](https://github.com/tempalg1n/tekla-mcp-server/issues/53)):
  native `GetObjectsByBoundingBox` + `phase` filtering; `tekla_resolve_ids`; bolts & welds CRUD;
  reinforcement (`tekla_list_rebars`, `tekla_rebar_schedule`, `tekla_create_rebar_group`,
  `tekla_create_rebar_mesh`, `tekla_modify_rebars`); plate corner chamfers; `phase` & numbering
  series writes; `object_group` + `tekla_get/modify_component`; `tekla_list_reference_models`,
  `tekla_list_base_points` & `tekla_convert_reference_objects`; `tekla_get_project_info`;
  Organizer read-only XML interop; `tekla_export_ifc` (Tekla 2022+) & `tekla_export_wireframe`;
  GA view filter attributes (`.vi`/`.vi.filter`/`.vi.npfilter`); `tekla_transform_drawing_points`,
  `tekla_create_drawing_table`, `tekla_get_drawing_view_bom`, multiline/symbol/font-preserving
  marks, fixed anchored text, `SectionMark`/`DetailMark` rename & font audit/override;
  multi-instance list/select (2021–2023) & session/busy tracking; `TEKLA_MCP_COMPACT=1` +
  `tekla_describe_tool`; and field-proven `skills/`.
- **Includes all `0.9.2` fixes** ([#58](https://github.com/tempalg1n/tekla-mcp-server/issues/58), [#59](https://github.com/tempalg1n/tekla-mcp-server/issues/59), [#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54), [#56](https://github.com/tempalg1n/tekla-mcp-server/issues/56), [#47](https://github.com/tempalg1n/tekla-mcp-server/issues/47)):
  strict selector validation, checked `SetCurrentTransformationPlane()`/`CommitChanges()`, drawing
  UDAs, `tekla_capture_view` `activate=true` & `ids`/`externalGuids`, `.db1` fingerprint, and
  numbering-audit export fields.

> [!IMPORTANT]
> A drawing write that says `committed` is **not saved** yet — results show `drawingSaved`. Call
> `tekla_save_drawing` after each milestone: Tekla drops unsaved drawing edits when the model is
> reopened.

Release notes: [docs/releases/v0.10.0.md](docs/releases/v0.10.0.md) · previous:
[v0.9.1](docs/releases/v0.9.1.md) · history: [CHANGELOG.md](CHANGELOG.md).

## Known limitations

- The drawing layer is **experimental**, and `tekla_render_schematic` is **beta**.
  `tekla_capture_drawing` is live-verified on Tekla 2021 and 2026 (dark-background assembly sheet
  detection can still fall back to `scope=visible`, see [#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F12).
- **Not yet run on live Tekla:** the mid-batch `unknown` write outcome, `tekla_open_model` apply,
  3-point `through` arc sweeps on Tekla 2021–2025, and Tekla 2022/2024/2025 locally. Details in
  [docs/tekla-api-notes.md](docs/tekla-api-notes.md) and [CHANGELOG.md](CHANGELOG.md).
- **Multiple Tekla instances:** in-process switching (`tekla_select_instance`) works on Tekla
  2021–2023 (IPC named pipes); on Tekla 2024+ (`Trimble.Remoting`) pass `expectedModelPath` to writes
  or run one server per instance with `TEKLA_MCP_CHANNEL`.
- **Whole-model scans** are limited by the client's ~60 s request timeout — page them with
  `maxObjects` + `cursor`.

Next up: reconnect and instance switching for 2024+, Organizer write interop, and scan speed on
400k+ models — see [docs/backlog.md](docs/backlog.md).

## Documentation

| Document | What is inside |
|---|---|
| [Setup](docs/setup.md) | install, MCP clients, Codex card, configuration, build from source |
| [Tools](docs/tools.md) | every tool, shared filters, write and drawing conventions, example prompts |
| [Architecture](docs/architecture.md) | how the server is built, and why |
| [Tekla API notes](docs/tekla-api-notes.md) | Open API findings and version quirks |
| [Contributing](CONTRIBUTING.md) · [AGENTS.md](AGENTS.md) | development and conventions |

## Credits and license

Developed with the help of [Claude](https://www.anthropic.com/claude) (Anthropic).
Tekla Structures is a product of [Trimble](https://www.tekla.com/); this project is not affiliated
with or endorsed by Trimble. Licensed under [MIT](LICENSE).
