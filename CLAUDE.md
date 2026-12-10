# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is
A four-layer MCP server (FastMCP, stdio) that drives ArcGIS end to end, plus the
ArcGIS Pro .NET add-in that pairs with it. Each layer is a tool prefix backed by
a different Esri technology:
- `pro_*`    → ArcPy (headless geoprocessing on `.aprx` projects & `.gdb` files)
- `live_*`   → loopback HTTP to the SalahAIBridge .NET add-in inside the OPEN Pro session
- `portal_*` → ArcGIS API for Python 2.4.3 (ArcGIS Online / Enterprise), signed in through ArcGIS Pro first
- `webapp_*` → static ArcGIS Maps SDK for JS **5.0** generator (no backend):
  `webapp_create` (`kind=app|dashboard`), `webapp_github_pipeline` (deploy to GitHub + Pages)

75 tools (was 156: related operations were merged into one tool with an `action` argument), 24 MCP
resources + 1 template (playbooks `arcgis://guide/<topic>`, live project, my content, one item) and 11 MCP
prompts, grouped into toolsets (see
**Performance** below).

Canonical agent workflow: **Pro (analyze) → Portal (publish) → WebApp (visualize)**.

## Commands
```bash
# Tests — must pass with NO ArcGIS installed (this is the whole CI surface)
PYTHONPATH=src python -m pytest tests/test_core.py
PYTHONPATH=src python -m pytest tests/test_core.py::test_webapp_generator_with_webmap

# End-to-end, with a real ArcGIS Pro install (skipped without arcpy). The live group runs only with Pro open
# + the add-in + ARCGIS_E2E_LIVE=1: it adds a temporary layer to the open map, edits it and removes it.
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" -m pytest tests/test_full_e2e.py -q
```
```powershell
# PowerShell equivalent (this repo is Windows-only in practice; `&&` is not valid in PS 5.1)
$env:PYTHONPATH = "src"; python -m pytest tests/test_core.py -q
```
```bash
# Install into ArcGIS Pro's bundled interpreter (the only one that has ArcPy)
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" -m pip install -e .
# portal_* dependency (heavy, optional):
"...\arcgispro-py3\python.exe" -m pip install -e ".[portal]"

# Run the server — ALWAYS via the entry point or -m, never `python server.py`
arcgis-pro-salah-mcp                                  # package-relative imports need the install
"...\arcgispro-py3\python.exe" -m arcgis_pro_salah_mcp.server

# Regenerate llms.txt + llms-full.txt (tool reference read from the code) after changing any tool
"...\arcgispro-py3\python.exe" scripts/build_llms.py

# Build a sample.gdb to exercise the Pro tools (needs arcgispro-py3)
"...\arcgispro-py3\python.exe" demos/setup_sample.py
```
```powershell
# The .NET add-in (net8.0-windows, WPF). The Pro API is the NuGet package Esri.ArcGISPro.Extensions30 3.6.0.59527
# (IncludeAssets=compile), so it targets ArcGIS Pro 3.6 (desktopVersion 3.6) and loads in every later 3.x (Esri:
# add-ins are forward compatible within 3.x, and 3.0-3.6 add-ins run on the .NET 10 Pro 3.7+ without recompiling).
# Zipping still uses the INSTALLED Pro's Esri.ProApp.SDK.Desktop.targets (the package's own targets use
# CodeTaskFactory, MSB4801 under dotnet build); those targets also run RegisterAddIn.exe: -p:ArcGISFolder=none skips it.
dotnet build SalahAIBridge\SalahAIBridge.csproj -c Release -p:ArcGISFolder=none
# → bin\Release\net8.0-windows\SalahAIBridge.esriAddinX ; double-click to install.
# Release builds map source paths to /_/ (ContinuousIntegrationBuild): an unmapped build wrote E:\... into the DLL/PDB,
# and the PDB feeds the "where" of every bridge error. Scan a package for local paths before publishing it.
# ArcGIS Pro MUST be closed before reinstalling, or the old add-in stays loaded.
# Pro installs it to  …\Documents\ArcGIS\AddIns\ArcGISPro\{6f3a1c2e-…}\  — check the
# version in Add-In Manager (Config.daml `version`, currently 0.1.9; `live_ping` returns `addin_version`) to confirm a reload.
# The machine has ArcGIS Pro 3.8.1 since 2026-11-20 (arcpy.GetInstallInfo). The released 0.1.2-0.1.7 files were
# rebuilt here on 2026-12-10 against the installed DLLs (HintPath): they reference Pro assemblies 13.8 and need
# Pro 3.8+ although their Config.daml says desktopVersion 3.7, and they carry local build paths. 0.1.8 is the first
# built against the 3.6 package. Checked without a 3.6 install: every Esri type and member it references (114 / 205)
# exists with the same signature in the 3.6, 3.7 and 3.8 reference assemblies, and .NET 10 resolves all 1,792 of
# its references against the installed Pro 3.8.1 (scratch tool, System.Reflection.Metadata).
```

## Architecture
Two-file pattern per layer: **`ops.py` does the work, `server.py` exposes it.**
- `server.py` — the only place `@mcp.tool()` wrappers, `@mcp.resource` and `@mcp.prompt` live. Each tool is a
  thin pass-through to `@guard`-ed ops; **its docstring is the entire spec the model sees**, so keep docstrings
  accurate and self-contained. Related operations share ONE tool with an `action` (or `kind`/`what`/`task`/
  `operation`) argument, routed by `_dispatch(tool, action, {name: lambda: ...})` (unknown action ->
  `code="bad_action"` listing the valid ones); `_need(arg=value, ...)` reports missing arguments before any
  backend import. When adding an operation, prefer a new action on an existing tool over a new tool.
- `pro_batch` (server.py): N tool calls of any layer in one round trip; `_ORIGINAL_FN` holds every tool's sync
  function; `{{callN.<path>}}` / `{{prev...}}` resolve into earlier envelopes (a string that is exactly one
  placeholder keeps the original type); arcpy tools go through `arcpy_thread.run`, others run in place or in a
  thread pool (`parallel=true`); `background=true` runs the batch on `pipeline._JOB_POOL` (NOT the arcpy thread,
  which would block arcpy while waiting on the network). Jobs are polled with `pro_server(action="job")`.
- Resources: every `guides/*.md` file is registered as a static resource `arcgis://guide/<stem>` (a static
  resource function must take no parameters, hence `_guide_reader`'s closure), plus `arcgis://guides`,
  `arcgis://live/project`, `arcgis://portal/my-content` and the TEMPLATE `arcgis://portal/item/{item_id}`
  (`content.item_context`). Resources are only CONTEXT worth attaching without a tool call; status, toolsets
  and the module map were removed as resources because they duplicated `pro_server` / `portal_api`.
  Network-touching resources are `async` + `asyncio.to_thread`: FastMCP awaits a coroutine resource but calls
  a plain function on the event loop. Claude Desktop only shows a resource to the model when the USER
  attaches it, so the playbooks are also served by `pro_server(action="guide", topic=...)`, and the prompts
  point there, not at the URIs.
  A test fails if a playbook names a tool that does not exist.
- `stdio_guard.py` — `main()` replaces `sys.stdout` with a router whose `.buffer` is the real stdout (FastMCP's
  stdio transport wraps that) and whose text writes go to a per-thread capture buffer or stderr, so a library
  `print()` can never corrupt the JSON-RPC stream. `portal_python` captures through it.
- `pro/ops.py`, `live/ops.py`, `portal/ops.py`, `webapp/{generator,dashboard,github}.py`
  — the implementations, every public function `@guard`-decorated.
- `_result.py` — the `ok()` / `err()` envelope and the `guard` decorator. `guard`
  catches all exceptions into `err(...)` envelopes (so a tool never breaks the
  MCP transport), maps `NotImplementedError` → `code="not_implemented"`, and
  accepts either a raw payload (auto-wrapped in `ok()`) or a full envelope.
- `config.py` — `CONFIG` singleton, all env-driven (table below). The same build
  targets AGOL or Enterprise; `CONFIG.is_enterprise()` just checks the URL.
- `pro/cache.py`, `pro/context.py`, `pro/pipeline.py` — the latency layer; see
  **Performance** below.
- `pro/schema.py` (domains/subtypes/attribute rules), `pro/validate.py`
  (topology + geometry), `pro/geoai.py` (deep learning / VLM / foundation
  models), `pro/unet.py` (Utility Network) — each follows the same
  `@guard`-per-op convention.
- `pro/dl_notebooks.py` — **pure Python** deep-learning *notebook* authoring, exposed as
  ONE tool, `pro_dl_notebook` (every tool schema is sent on every request, so four tools
  became one: ~1,180 -> ~660 tokens). Flow: called with only a `goal` it returns
  `status=ask_user` (recommended model + the interview questions) or `status=choose`
  (plain "classification" is ambiguous: pixel / object / detect); the agent ASKS the user;
  called again with the answers it writes the `.ipynb` (`status=created`) into the open
  Pro project's folder, found through the live bridge. It keeps asking until
  `training_data`, `batch_size` and `epochs` exist, and `create_training_notebook`
  refuses with `needs_answers`, so the interview cannot be skipped
  (`data_path_later=True` waives only the path, and only when the user said so).
  Routing used to send EVERY classification request to Mask R-CNN (found by testing it);
  object classification is `FeatureClassifier` (formats Labeled_Tiles / MultiLabeled_Tiles
  / Imagenet, metric `plot_confusion_matrix` only, applied with
  `ClassifyObjectsUsingDeepLearning`). Every constructor/`fit` keyword it emits was read
  from the installed `arcgis.learn` (API 2.4.3) with `inspect.signature`;
  `MODELS[...]["init_args"]` is that record, so add a model only after re-reading its
  signature. Other facts that shaped it: `import arcgis.learn` took **138 s** cold;
  `prepare_data` defaults to `batch_size=64`, `chip_size=224`, `val_split_pct=0.1`;
  SamLoRA/MMSegmentation have no metric method; MMDetection/MMSegmentation need a
  mandatory `model` name (left out). GroundingDINO was dropped from the notebooks:
  `arcpy.ia.DetectObjectsUsingText` returned zero-size boxes at the raster's top-left
  corner in two CPU runs (1024x1024/4 tiles, and a clean 512x512 single tile) and one
  detection for a scene with dozens of buildings; cause unknown (GPU / tile size /
  `return_box_only` untried). `pro_geoai_text` still exists, but do not
  present its output as locations.
  Change detection has TWO routes and plain "change" asks which: the ready-made Esri
  "Building Change Detection" DLPK (item `a779106c...`, 93 MB) via
  `create_pretrained_notebook` — no training, so NO batch size/epochs questions; per its
  item page: 10-20 cm aligned imagery for both dates, continuous change-magnitude output,
  not fine-tunable, flagged 'Requires Subscription' (Esri Master License) — or a trainable
  `ChangeDetector` (data exported with `in_raster2` -> folders images/images2/labels,
  which `prepare_data` auto-detects as ChangeDetection; metric `precision_recall_score`;
  `attention_type` PAM|BAM). Both are applied with `DetectChangeUsingDeepLearning`. Add a
  new ready-made model only after reading its item page the same way (`PRETRAINED`).
- Notebooks: Pro writes **nbformat 4.4**, kernelspec `{"name": "python3",
  "display_name": "ArcGISPro"}`, and the `ArcGISPro` kernelspec folder has no
  `kernel.json`, so headless execution (`nbclient`, kernel `python3`) works only when
  launched from Pro's own Python. A `.ipynb` in the project folder is **not**
  registered: the `.aprx` is a zip whose `GISProject.json` holds a `CIMProjectItem`
  (`itemType: "Notebook"`, relative `catalogPath`, absolute `pathHint`) per notebook.
  The SDK's public `Geoprocessing.OpenNotebook` takes no path, so we cannot open one in
  the live session; the user adds it via Catalog > Notebooks > Add and Open Notebook.
- `pro/egdb.py` — the `egdb` toolset (8 `pro_egdb_*` tools, was 35 before the merge into actions): enterprise geodatabase create/enable,
  connections, users/roles/privileges, versioning, archiving, administration, replication, cloud
  preparation. Each user brings their OWN keycodes (`authorization_file` or env
  `ARCGIS_EGDB_AUTHORIZATION_FILE`) - never put a license in the repo. Secrets are env-var NAMES. Arguments
  are validated before `_arcpy()`; irreversible ops need `confirm=True` (`confirm_required`). The account
  chores with no GP tool (drop user/role, set password, per-privilege GRANT/REVOKE) go through
  `arcpy.ArcSDESQLExecute` with names validated by `_NAME` and passwords as escaped literals; the
  statement shown to the caller is built separately with the password masked (replacing the raw
  password missed its escaped form and leaked it - caught by a test). See **Enterprise geodatabase -
  verified facts** below.
- `pro/layout*.py` — print layouts (`pro_layout`): see **Print layouts — verified facts** below. The design is
  pure Python and the tool is in `_NOT_ARCPY`: it chooses between the bridge and the arcpy thread itself.
- `pro/symbology.py` — AM/FM utility symbology (`ESRI AMFM Water` glyph font) built on
  CIM. A hand-built `CIMUniqueValueRenderer` inspected as valid yet drew nothing; the
  working approach lets `lyr.symbology.updateRenderer` build the renderer and only
  swaps each class's symbol. ArcPy locks an `.aprx` for the life of the process, so
  open it once per call and run render steps in a fresh process.
- `pro/toolbox.py` (`.pyt`) and `pro/modelbuilder.py` (`.atbx`) — **pure Python,
  no arcpy**, so both are fully unit-tested with no ArcGIS installed. See
  **Toolbox authoring** below.
- `pro/metadata.py` — **backend-free** (no arcpy/arcgis) theme inference: turns a
  layer's name + field names + geometry into an AGOL item summary/description/tags.
  Keyword *prefix* matching, not substring ("age" must not match "acreage").
  Because it is pure it is unit-tested in `test_core.py` and also runs inside the
  publish script the ribbon shells out to.
- `pro/locks.py` — **a dataset that is a layer in the open Pro map is locked for this process** (reported by the
  user: they had to remove the layer from the Contents pane before `pro_*` edits). Reproduced with two arcpy
  processes on a file gdb: AddField / DeleteField -> `ERROR 000464: Cannot get exclusive schema lock`,
  CalculateField -> `ERROR 160706: Cannot acquire a lock`; reads are fine. `ops._arcpy()` returns
  `lock_aware(arcpy)`: every `arcpy.<toolbox>.<Tool>` call that fails with a lock error is sent once to the
  bridge's `run_gp` (named parameters turned positional with `inspect.signature`, skipped ones `""`, 900 s
  timeout), where the lock is Pro's own; the op's result then carries `ran_in`. No bridge / read-only mode ->
  `DatasetLocked` (`guard` returns `code="locked"` + `hint`). So `schema.py`, `validate.py` and `pipeline.py`
  and `egdb.py` get it too (they use `ops._arcpy()`); `unet` and `geoai` import `arcpy.un` / `arcpy.ia` /
  `arcpy.geoai` themselves and wrap them with `locks.wrap_toolbox`. **Verified live** (Pro 3.8.1, add-in 0.1.7 and 0.1.8):
  `pro add_field` on a layer of the open map returned `ran_in` and the field appeared in Pro. One case stays
  locked even inside Pro: a layer with UNSAVED edits cannot change its schema; the error then says to save or
  discard (`tests/test_full_e2e.py` covers both).
- `arcpy_thread.py` — **one thread owns arcpy** (the Python counterpart of Pro's MCT). Measured: with a
  PostgreSQL gdb, `arcpy.ListVersions` (ERROR 87395), `ArcSDESQLExecute` (ERROR 87413) and
  `arcpy.da.ListVersions` (TypeError(path)) fail on ANY thread other than the one that imported arcpy -
  main thread included, every retry; SQL Server was fine. `bootstrap.start_warmup` submits the import to that
  thread, `pipeline` jobs run there, and `server._route_tools()` re-points every registered sync tool: arcpy
  `pro_*` tools -> `arcpy_thread.make_async` (single thread, serialised), the rest (`_NOT_ARCPY`, `live_*`,
  `portal_*`, `webapp_*`) -> `asyncio.to_thread`. Reason for the second half: FastMCP calls a sync tool
  directly on the event loop (`func_metadata.call_fn_with_arg_validation`), so one long call froze the server
  and the calls behind it hit the client's ~1 min timeout (reported from a real Claude Desktop session).
  Verified over real stdio: `pro_server action=status` answered in 0.0 s during a 15 s call. Module-level tool
  functions are untouched; `_ORIGINAL_FN` keeps them for `pro_batch` (any tools, `background=true` = a job,
  polled with `pro_server action=job`). The first arcpy call after start waits for the import (~47 s measured with a
  PostgreSQL connection).
- `"CURRENT"`: `pro.ops._resolve_current` maps it to the open project's `.aprx` via the bridge's `ping`;
  `execute_code` rewrites `ArcGISProject("CURRENT")` and returns a note (saves from here are overwritten when Pro
  saves). After code changes the MCP CLIENT must be restarted: a real test ran a server started before the
  egdb branch was checked out, so none of the new tools existed in it.
- `bootstrap.py` — ArcPy discovery, `os.execv` re-exec under `arcgispro-py3`,
  and the **arcpy warm-up**. `prepare()` is called from `main()`.
  `running_under_arcgis_python()` is a *path* check on purpose: probing with
  `import arcpy` would cost the very 25 s the warm-up exists to hide.

State & backend notes:
- `portal/` — the ArcGIS API for Python layer (see **Portal - verified facts**). `connections.py` keeps NAMED
  `GIS` connections; `get("default")` opens itself on first use (`source="auto"`: `GIS("pro")` -> profile ->
  url+username+`password_env` -> `api_key_env` -> anonymous) and reconnects once on 498/499. `content.py`
  (search, items, folders, publish, share, clone), `access.py` (users, groups, roles, CSV onboarding ported
  from the user's `bulk_add_users.py`; its validation helpers are pure and unit-tested), `layers.py`, `maps.py`
  (web-map JSON written directly, no `arcgis.map` import), `apps.py`, `analysis.py`, `admin.py`,
  `knowledge.py` (index of the installed library), `pyexec.py` / `rest.py` (escape hatches), `safety.py`
  (confirm, secrets, audit log, limits, credits), `serialize.py` (never return raw arcgis objects),
  `_common.py` (ids over names: items, groups, folders), `_imports.py` (one lock for every arcgis import).
- `webapp/` has **no ArcGIS dependency** — `generator.py` / `dashboard.py`
  string-replace `__JS_SDK_VERSION__` / `__APP_TITLE__` in their template
  (`templates/index.html` / `dashboard.html`), copy the JS verbatim (`app.js` /
  `dashboard.js`), and emit `config.js` (`window.APP_CONFIG`). Built on Maps SDK
  for JS **5.0** (single CDN module bundle, Calcite + `<arcgis-*>` components,
  `$arcgis.import()` — no AMD `require`). The dashboard introspects fields in the
  browser, which is *why* the generator stays ArcGIS-free and testable.
  Valid `widgets`: `legend, layerList, search, basemapGallery, home`.
- Escape hatches in `pro/ops.py`: `run_gp(tool, args, kwargs)` runs any GP tool by
  dotted name (`"analysis.Buffer"`); `execute_code(code)` execs arbitrary ArcPy.

## The live bridge (`live_*` ⇄ SalahAIBridge)
`docs/PROTOCOL.md` is authoritative for the wire contract — update it whenever
you touch either side. `live/client.py` is stdlib-`urllib` only and **never
raises**: transport failures come back as `err("bridge unreachable: …")`. It first probes the port with a
0.25 s socket: with Pro closed urllib took **2.1 s** per call to report the refused connection (measured),
now 0.28 s. `post(..., timeout=)` is 30 s by default and 900 s for `run_gp`.

- **`live/policy.py` gates every mutating command client-side, before the HTTP
  request is sent.** Two rails: read-only mode (`ARCGIS_BRIDGE_READONLY` blocks
  `run_gp`/`add_layer`/`export_layout`/`layer_set`/`edit_features`/`edit_session`, code `readonly`) and
  destructive confirmation (`run_gp`; deletes in `edit_features`; `save`/`discard` of the edit session, which
  act on the user's own unsaved edits too: `policy.needs_confirm`, code `confirm_required`). `selection` and
  `layer_info` are reads. Adding a
  new `live_*` op means classifying its command in `READ_ONLY` / `MUTATING` /
  `DESTRUCTIVE` and calling `policy.check(...)` first. Names there are *protocol*
  commands (`run_gp`), not tool names (`live_run_gp`).
- **Reverse channel.** MCP is client→server only, so the add-in cannot call the
  agent. Instead a ribbon button parks the user's intent in the C# static
  `AppRequest` (`AppRequest.cs`) and the agent polls it with `live_get_request`
  (`{pending, kind, text, created_at}`; `kind` is `web_app` or `publish`).
- **Registering a notebook in the open project was tried and REMOVED — do not retry the same way.**
  `arcpy` has no notebook API (`ArcGISProject` has no `getDefinition`) and the public SDK cannot add one
  by path. Reading `ArcGIS.Desktop.Catalog.dll` metadata found `GeoDatabaseModule.AddNotebookProjectItem
  (notebookFilePath, bAddToFavorite)` (`internal static Task<Item>`); called by reflection on Pro 3.7 it
  returns WITHOUT an item, and the public `ItemFactory.Create` + `Project.AddItem` returns `false`, so
  nothing registered (note `Project.GetNotebooks()` is null while a project has no notebooks). An untried
  lead: a notebook file's context menu has the generic `esri_core_addToProject` command
  (`Resources/.../Extensions/Catalog/ADGeoDatabase.daml`). Until then the user adds the notebook by hand.
- **Tests must never reach a real bridge**: with the add-in running they could register temp files in the
  developer's project, so the autouse fixture in `tests/test_core.py` blocks `client.post` and the bridge
  probe for the DL and toolbox-registration tests.
- **`add_database`** (`Commands/AddDatabaseCommand.cs`, add-in 0.1.5): same public route as add_toolbox for
  `.sde` files / `.gdb` folders, verified against `GetItems<GDBProjectItem>()` (`ArcGIS.Desktop.Catalog`).
  `pro_egdb_connection action=create` calls it after writing the file (MCP wrapper default). Compiles; it has not
  been run in a live Pro yet (Pro was closed when it was built).
- **`add_toolbox`** (`Commands/AddToolboxCommand.cs`, add-in 0.1.4): registers an `.atbx`/`.tbx`/`.pyt`
  in the open project's Toolboxes via the PUBLIC `ItemFactory.Create` + `Project.AddItem`, verified
  against `GetItems<GeoprocessingProjectItem>()` (type lives in `ArcGIS.Desktop.GeoProcessing`).
  **Verified live** (Pro 3.7, add-in 0.1.4): a generated `.pyt` was registered in the open project and
  confirmed by `GetItems<GeoprocessingProjectItem>`. Trap: the FIRST time a `.pyt` is loaded Pro shows a
  "trust the code source" dialog on the UI thread; every bridge command (even `ping`) then times out until
  the user clicks Trust, after which the pending call completes.
- **`run_gp`** (`Commands/RunGpCommand.cs`): failed with a NullReferenceException for EVERY tool until add-in
  **0.1.7** (0.1.6's thread fix was not the cause). `ExecuteToolAsync` has two overloads (read by reflection
  from `ArcGIS.Desktop.Core.dll` 3.7: `Geoprocessing` lives there, not in `ArcGIS.Desktop.GeoProcessing.dll`):
  `(toolPath, values, environments = null, CancellationToken? cancelToken = null, callback = null, flags)` and
  `(toolPath, values, environments, CancelableProgressor progressor, flags)`. The old five-argument call
  `(tool, values, env, null, flags)` bound to the SECOND with a null progressor and `execute_helper.eval_modal`
  threw. Now the first overload is called with `flags:` named (fallbacks: `CancelableProgressor.None`, then
  without `AddOutputsToMap`), arguments built in `QueuedTask.Run`, started on the UI dispatcher.
  **Verified live**: AddField and CalculateField ran in Pro 3.8.1. `BridgeServer` errors carry `where`.
- **Add-in 0.1.7 commands, all verified live on Pro 3.8.1** (33 scripted steps + `tests/test_full_e2e.py`):
  `selection` (get / select / clear; `Map.GetSelection().ToDictionary()`, `FeatureLayer.Select`),
  `layer_info` / `layer_set` (definition query, visibility, transparency, Arcade labels through the CIM label
  class, renderers through `CreateRenderer` with CIM colour ramps built in code so no style is needed, rename,
  remove), `edit_features` (adds / updates / deletes in ONE `EditOperation`: undoable, inside the user's edit
  session, geometry `{x, y, wkid}` or Esri JSON projected to the layer, dates as ISO strings) and
  `edit_session` (status / undo / redo / save / discard). MCP tools: `live_map` actions `selection`, `select`,
  `clear_selection`; `live_layer`; `live_edit`. Traps found live: with `QueryFilter.SubFields` a row still
  lists every field (the others null), so `query`/`selection` keep only the requested ones; after a GP tool
  ran, `MapView.Active` was null, so `MapUtil.ResolveMap` falls back to the project's first map; reading
  `FrameworkApplication.Panes` from the MCT to find another view left Pro NOT RESPONDING - do not.
- **How the live checks were run**: Pro closed -> copy the built `.esriAddinX` over the installed one ->
  start `ArcGISPro.exe <throwaway .aprx>` (a `saveACopy` of a small project, emptied, one test feature class)
  -> wait for port 2026 -> run the checks -> `taskkill /F`. The bridge answers ~20 s after Pro starts.
- C# handlers must do all project/map/layout work inside `QueuedTask.Run(...)`
  (Main CIM Thread); the HttpListener callback is a worker thread.

## The C# ⇄ Python shell-out contract
The ribbon's Publish / Create Web App / Create Dashboard / Deploy buttons do NOT
go through MCP or the bridge — they spawn `arcgispro-py3\python.exe -m
arcgis_pro_salah_mcp.webapp.{generator,dashboard,github}`, write a JSON payload
to **stdin** (secrets like the GitHub token go here, never argv), and scan stdout
for a single `SALAH_RESULT:<envelope-json>` line. Each of those modules has a
`_main()` implementing that contract; keep the two sides in step.

**Naming trap in `SalahAIBridge/UI/`:** the filenames do not match the buttons.
`CreateWebAppButton.cs` is the **Deploy Web App** button (`Salah_MCP_CreateAppBtn`);
`PreviewWebAppButton.cs` is the **Create Web App** button (`Salah_MCP_PreviewAppBtn`).
`Config.daml` is the source of truth for which class backs which caption.

Other add-in notes:
- **No licensing/auth gate.** The ribbon has seven buttons across three groups,
  all always enabled — `Config.daml` declares no `<conditions>` and no button
  carries a `condition=` attribute. (An API-key/plan-tier system was removed; do
  not reintroduce `condition=` gating without also restoring a manager for it.)
  The only sign-in anywhere is ArcGIS Pro's own portal login, which
  `PublishButton` checks before publishing.
- `UI/PillButton.cs` is the shared button factory (rounded "pill" chrome via a
  small `ControlTemplate`, since WPF's default Button ignores `CornerRadius`).
  Use it for new dialog buttons so they match.
- `ZoomToActiveLayerButton` runs fully in-process (`QueuedTask` + `MapView.Active`)
  — it does not go through the bridge. Its icon is not produced by
  `Images/make_icons.py`, which only generates the other six.

## Performance — the numbers that drive the design
Measured on this repo's machine (ArcGIS Pro 3.x). Re-measure before "optimising"
anything here; several obvious ideas turned out to be wrong.

| Operation | Cost |
| --- | --- |
| `import arcpy` | **25.1 s** (once per process) |
| Opening an `.aprx` | 0.15 s cold, 0.01 s warm — **not** a bottleneck |
| `Describe` / `ListFields` / `GetCount` | 73 / 172 / 189 ms |
| one uncached describe (`pro_query action=describe`) | ~430 ms |
| `import arcgis` | 17 s after arcpy is loaded; 33-60 s cold |
| `GIS("pro")` / a portal search | 1.0 s / 0.2-0.6 s |
| arcgis API index build | 13 s once per arcgis version (256 s before the walker stopped importing `arcgis.learn` and skipped `arcgis.map.dataclasses`); disk cache 0.1 s |
| full tool schema, sent every request | 75 tools = **~25.6k tokens** (chars/4; `pro_layout` alone is ~700; the old 156 tools were ~22.8k the same way) |
| `pro_layout`, headless on an `.aprx` | 1.5-3.5 s without a basemap, 4-17 s with one (per layout, arcpy already imported) |
| `pro_layout` inside the open Pro session | 12 s to build (was 42 s before the renderer was reworked), 8-20 s per call with preview + PDF; +~75 s for the FIRST Python tool of a Pro session; 130 s on a machine at 100 % CPU |
| server start over stdio -> `initialize` answered | 5.4 s; `tools/list` 40 ms; `pro_server action=status` 12 ms |
| a `live_*` call with Pro closed | 0.28 s (was 2.1 s before the socket probe) |

The dominant cost is **round trips**, not ArcPy: every extra tool call is a full
model inference. Four mechanisms address that:

1. **Warm-up** (`bootstrap.start_warmup`) — imports arcpy on THE arcpy thread at
   startup so the user's first call does not pay the 25 s (see `arcpy_thread.py`). Disable with
   `ARCGIS_SALAH_NO_WARMUP=1`.
2. **`pro_context`** — project + maps + layers + schemas + counts + sample rows
   in ONE call. Measured 5.4 s cold / 1.2 s warm for 11 datasets.
3. **`pro/cache.py`** — caches the Describe+ListFields+GetCount triple; measured
   0.354 s -> 0.001 s on a repeat. **Do not** stamp geodatabase datasets by
   container mtime: ArcGIS writes `.lock` files there on every *read*, so the
   cache then never hits (verified: 0 hits over two identical calls). Gdb entries
   use explicit invalidation plus a TTL (`ARCGIS_SALAH_CACHE_TTL`, default 300 s;
   0 disables). Plain files (shapefile, GeoTIFF) do use their own mtime.
4. **`pro_pipeline` / `pro_batch`** — chain N geoprocessing steps in one
   call (`{{prev}}`, `{{stepN}}` placeholders), or run them as a job on the arcpy thread
   and poll with `pro_server action=job` (`pro_batch` runs any tools of any layer in one call, with
   `parallel` and `background`).

**Toolset gating.** `ARCGIS_SALAH_TOOLSETS` prunes tool groups at startup: `core` = 15 tools ~3.7k, `core,live` =
23 ~5.7k, `core,egdb` = 23 ~7.7k, `core,portal` = 37 ~12.1k, `core,geoai` = 20 ~6.3k (chars/4, measured 2026-12-10). Groups: `core` (always kept),
`geoai`, `unet`, `schema`, `validate`, `authoring`, `egdb`, `live`, `portal_base`, `portal_data`, `portal_maps`,
`portal_admin`, `portal_analysis`, `webapp`; the alias `portal` (`TOOLSET_ALIASES`) turns on every portal group.
`_toolset_of` returns the FIRST matching group, so the specific portal groups precede `portal_base` ("portal_").
`pro_server action=toolsets` reports what is active.

**Portal warm-up** (`bootstrap.start_portal_warmup`, only when a portal toolset is on): after the arcpy warm-up
Future resolves, it imports the base arcgis modules under `_imports._LOCK`, tries `connections.connect(source="pro")`
and loads the API index. `ARCGIS_SALAH_NO_PORTAL_WARMUP=1` disables it.

**Where notebook creation time actually goes** (measured, `-X importtime` + timers):
writing a 32-cell notebook is **~5 ms** (compile + save) — not the bottleneck. The costs
are: server start **~6 s warm / ~16 s cold**, of which the MCP SDK alone is ~14 s cold
(`mcp.client.session` ~4 s, pulled in by `mcp.server.fastmcp`; not our code); the live
bridge's project lookup **120-1300 ms** (so `pro_dl_notebook` only does a ~1 ms socket
probe while interviewing and defers the real lookup to the moment it writes); and the
tool schema (hence one DL tool, not four). The generated notebook's own first run is
dominated by `import arcgis.learn` (~2 min) — unavoidable.

Also: `field_statistics` uses `TableToNumPyArray` + numpy (329 ms -> 184 ms on
13.5k rows) with a cursor fallback for non-numeric fields, and `get_features`
excludes Geometry/Blob/Raster fields unless `include_geometry=True` — a
stringified polygon is slow and costs hundreds of tokens for nothing.

## Toolbox authoring — verified facts
Both generators are pure Python, and both were validated by generating a
toolbox, importing it with `arcpy.ImportToolbox`, and **running it on real data**.

- **`.pyt`** is a plain Python module. `pro/toolbox.py` renders it and
  `compile()`s the source before writing, so a malformed `execute_code` snippet
  fails at generation time rather than silently at load.
- **`.atbx` is a ZIP of JSON** (verified against Pro's own
  `Resources/ArcToolBox/Services/PrintingTools.atbx`): `toolbox.content`,
  `toolbox.content.rc`, and per tool `<Name>.tool/{tool.content, tool.content.rc,
  tool.model, tool.model.diagram}`. `tool.model` holds `variables` (the canvas
  data elements) and `processes` (the tool boxes); chaining is exactly process A
  writing to variable *n* and process B reading `element_id` *n*.
- **Two non-obvious requirements for a chained model**, both found empirically:
  an intermediate variable needs BOTH a `value` (without it the wrapped tool
  fails "Output Feature Class: Value is required") AND a `datatype` (without it
  the *next* step fails validation with "The value is not a Feature Class").
  The value uses an inline `%scratchgdb%` variable that ModelBuilder resolves at
  run time, so the generated model stays portable.
- **Which path to use for "workflow -> tool with parameters":** the `.pyt` (`pro_create_python_toolbox`).
  It was verified end to end (Clip -> Intersect -> Export on synthetic data, output equal to an
  independent arcpy computation, in-memory intermediates cleaned up, registered in the open project via
  `add_toolbox`). `create_model` is guarded: `_unsupported()` refuses (code `unsupported_model`) a
  multi-input tool (`_MULTI_INPUT`: Intersect/Union/PairwiseIntersect/Merge/Append/...) whose input is a
  `{{ref}}`, and any step output / `extra_outputs` that is not a feature-class intermediate
  (`_VERIFIED_INTERMEDIATE`), because those generated models fail Pro's up-front validation.
  `allow_unverified=True` bypasses it. `.pyt` steps take `kwargs` (preferred) or `args`; `{{memory}}`
  makes an in-memory intermediate deleted in a `finally`; `{{stepN}}` is the earlier output PATH
  (`_first_output(result)`); list values are resolved element by element. Both generators take
  `register_in_project` (the MCP wrappers default it to True; the pure functions to False so tests never
  reach a bridge) and `pro/register.py` turns a bridge timeout on a `.pyt` into `pending` + the
  Trust-dialog hint instead of a bare error.
- No `tool.model.diagram.xml` is written — ModelBuilder auto-lays-out the canvas,
  which is far safer than hand-generating that format. Canvas **Groups** (the yellow boxes) live
  in that diagram file, not in `tool.model`, so the generator cannot make them.
- **Pro's own convention for a tool-output variable** (read from a Pro-authored model): `intermediate`,
  `derived:"true"`, `connection_type:"Parameter"`, a `datatype` and a design-time `value`. Steps may list
  `extra_outputs` (outputs a tool DERIVES, e.g. a trainer's `.dlpk`) and read them as `{{stepN.param}}`.
- **Unsolved (now refused by the guard, not silently generated) — an Export -> Train -> Detect (Image Analyst) chain does not validate.** Running the
  generated model with `arcpy` fails up front with `Parameters are not valid`. Measured on 1 real run
  each: wiring Train's `in_folder` to a model-PARAMETER variable crashes Esri's own validator
  (`self.params[0].values`: "Parameter has no attribute 'values'"; `in_folder` is multivalue); wiring it to
  an intermediate removes the crash but leaves `Input Training Data: Value is required`; a literal path
  validates the trainer; and the derived `.dlpk` only stops failing `Model Definition: Value is
  required` when it has an explicit design-time `value`. The remaining `Input Training Data` / `Output
  Folder` errors were not resolved. A Pro-authored model of the same chain is the missing reference.
  Esri docs (https://doc.esri.com/en/arcgis-pro/latest/arcpy/geoprocessing_and_python/): a validator can
  call `isInputValueDerived()` ("tool runs inside a model and its input comes from another tool's output").

## Print layouts (`pro_layout`) — verified facts
The server could only EXPORT an existing layout, so an agent asked for "a layout" wrote ad-hoc arcpy.mp code and the
user called the result ugly (2026-12-10). Now: `pro/layout_plan.py` (the design: pure Python, drawn on a *canvas*,
unit-tested on a recording canvas), `pro/layout_render.py` (`ArcpyCanvas`, arcpy.mp), `pro/layout.py` (the op:
where it is built), `pro/layout_live.py` (entry point inside Pro), `guides/layouts.md` (the playbook).
Built and looked at on ArcGIS Pro 3.8.1; every claim below was measured there.

- **Where the numbers come from.** Esri's templates in `Resources/LayoutTemplates/en-US` (read as JSON: a `.pagx`
  is the layout's CIM): *Title Bar* = full-bleed map over a 20 mm band on A4, title Avenir 40 pt, legend in a white
  unoutlined box 53 mm wide, scale line bottom-left; *Summary* = 12.7 mm margins, a 38.1 mm strip of cells ruled at
  1 pt (overview map 52.3 mm, title, credits, year, CRS, north arrow + two scale bars), Garamond; *Minimal* =
  full-bleed map, title 14 mm from the corner. Plus published guidance (sources listed in `guides/layouts.md`)
  and 45 example layouts that were downloaded and looked at (Esri, John Nelson, MapAction, OCHA, USGS, Census).
- **Fonts.** Avenir Next LT Pro ships in `Pro/Resources/Fonts`, so it exists wherever the layout opens. Its
  names as Pro wants them (read from the font files): Demi = family `AvenirNext LT Pro Regular` + style `Bold`;
  Bold = `AvenirNext LT Pro Medium` + `Bold`. Esri's Summary/Minimal use Garamond / Gill Sans MT (Office fonts,
  not guaranteed). Avenir has no Arabic glyphs: RTL text gets Segoe UI and Arabic words for the layout's own
  labels (`WORDS`).
- **arcpy facts.** Point text reports `elementWidth/Height` at once, and for dynamic text (`<dyn .../>`) the
  width of the RESOLVED text: text is wrapped and stacked by measuring. Service-layer credits have unknown
  length -> paragraph text; with that tag present Pro stops drawing its own credits in the frame. CIM geometry
  (`frame`, `shape`, `units`) is plain dicts. Class labels set through `lyr.symbology` came back as the
  defaults; through `lyr.getDefinition('V3').renderer.breaks[i].label` they stay. `SpatialReference` has no
  `metersPerUnit` for a geographic system. `closeViews(view_type, wildcard)` exists. A check box caption that is
  a plain string eats the underscore of `roads_clip` (access key): same trap in the add-in's WPF.
- **Inside Pro without a toolbox.** `management.CalculateValue(expression, code_block, type)` runs Python through
  the bridge's `run_gp`: no `.pyt`, so no "trust the code source" dialog. `ArcGISProject("CURRENT")` works there.
  The request goes in a temp JSON file, the result comes back in `result.json` beside it; the modules are
  `importlib.reload`-ed each run so an upgraded package needs no Pro restart.
- **Speed inside Pro is a design constraint** (profiled there): `createMap` 13.6 s, each `setDefinition` 0.7 s,
  `setAnchor` 0.45 s, a property set 65 ms (milliseconds outside Pro). So the locator is a second frame on the
  SAME map with `overrideLayerVisibility` + `layerVisibilityOverrides` (no new map in the project); colours,
  card boxes, text positions, frame borders and the locator's camera / extent indicator are written by ONE
  `layout.setDefinition` (`ArcpyCanvas.finish`); surround anchors are set in the CIM edit they need anyway; the
  map is moved clear of floating cards once (`refit`, `plan.best_safe_rect`), nothing is drawn twice. 42 s -> 12 s.
- **ArcGIS Pro CRASHES** (4 reproductions, step log; dumps in `%LOCALAPPDATA%\ESRI\ErrorReports`) when a layout
  whose view is open is deleted and a map frame is then created on a new layout: the last log line was always
  `createMapFrame`. `closeViews` first did not help; redrawing the open layout in place was safe but took 128 s.
  What works (5 replacements in a row, ~5 s): `swap` - build under a temporary name, open the new view, delete
  the old layout, take its name. `layout.openView()` opens ANOTHER pane each call: call it once.
- **A recursive inner function is a reference cycle**: `finish()` had one, it kept the canvas and so the open
  project alive, and the NEXT layout in the same process could not save the `.aprx` (OSError). ArcPy keeps an
  `.aprx` locked while any object of an earlier `ArcGISProject` on it lives. `_build_headless` also runs
  `gc.collect()` before opening and once before retrying `save()`.
- **Defaults that were decided by looking**: extent = all visible data in Pro as well as outside it (it used to
  be the open view inside Pro, and a view zoomed out to the world gave 1:150,000,000); the legend has priority
  over the locator map; scale bar = line with whole numbers (`SCALE_STEPS`), `computeAtCenter`, left out on Web
  Mercator / degrees beyond 1:5M; north arrow left out beyond 1:15M; cards unoutlined.
- **Preview image.** The tool returns `[envelope, Image]` when a preview was exported (mcp 1.28 makes
  TextContent + ImageContent for a function annotated `-> dict`); `pro_batch` keeps the envelope only.
- **Fixed after the review of 2026-12-10** (each has a test): `overwrite` replaced ANY layout of that name, the
  user's own included; now only a layout carrying the hidden text element `MARK` ("Salah MCP layout", off the
  page, not visible) that `ArcpyCanvas.mark()` leaves, and a name conflict becomes a note (`name_conflict`). The
  e2e test proves it with real ArcPy: a hand-made layout of that name is kept, the new one is "X 2". Class labels
  took their decimals from the largest value, so rates printed '0.00 – 0.00' and were WRITTEN into the layer:
  now the fewest decimals that move no bound by more than 1/20 of the narrowest class, else the labels stay.
  Text holding a `<dyn/>` tag is markup to Pro, so an '&' in sources printed the raw tag: `markup_safe` escapes
  `& < >` outside the tags of such text only (text without a tag is shown as written).
- **Not seen**: the dialogs' light palette (Pro here runs the dark theme); a layout with a raster-only map;
  Pro 3.7 or earlier.

## Add-in 0.1.8 — what changed and what was verified
An independent review of the add-in (bugs + roughness) drove this. Verified live on Pro 3.8.1: 25 scripted bridge
checks, the 3 live e2e tests, every dialog opened and captured, Create Web App driven end to end through the UI,
and the publish script run against the real portal with private `mcp_test_addin*` items (deleted, checked gone).
- **Bridge**: a request with an `Origin` header -> 403 and a body not declared JSON -> 415 (a web page could post
  `run_gp`); 8 MB body cap; non-object body / non-text command -> 400; the accept loop survives one bad
  connection; `ping` answers `busy: true` after 8 s instead of timing out, reads the pane caption on the UI
  thread, and carries `active_map`, `active_layout`, `last_transport_error`; unknown command names the add-in
  version and its commands. One unexplained connection reset was seen once under 100 % CPU and not reproduced.
- **Commands**: `run_gp` list arguments are multivalue parameters (they arrived as the text `["A","B"]`), `env`
  is the documented name (`kwargs` still read), a tool that started is never run again; two layers of one name
  are refused with their paths (`MapUtil.FindLayer`, `EditUtil.FindMember`) and `list_layers` returns `path`;
  `query` / `add_layer` / `zoom_to` take `map` and fall back like the others; `add_layer` normalises mixed
  slashes; `export_layout` writes pdf/png/jpg/tif/svg and checks the file; save/discard results are checked.
- **Ribbon**: the Start/Stop button shows the real state (`loadOnClick="false"` + `OnUpdate`; it said "Start
  Server" while running and the first click stopped the bridge); `Module1.LastError` explains a port in use;
  Ping shows the project; Zoom to Layer uses the Contents selection.
- **Dialogs**: `UI/Ui.cs` (theme-following palette, `ProWindow` owned by Pro's main window, one error dialog
  with details behind an expander, `ProgressWindow` with Cancel that kills the child), `UI/ProPython.cs` (active
  environment from `proenv.txt`, UTF-8 pipes, stdin JSON, `SALAH_PROGRESS:` / `SALAH_RESULT:`),
  `UI/PreviewServer.cs` (in-process static server: `python -m http.server` started a second server on a taken
  port without an error and outlived Pro), `UI/WebAppWizard.cs` (Create Web App and Create Dashboard were two
  files, one an 80 % copy).
- **Publish**: the layer is taken from the ACTIVE map (it used to be the first of that name in any map);
  nothing the user owns is replaced unless the box is ticked (a Vector Tile re-publish used to delete every
  item of that title; verified on the portal: ERROR 001398 without the box, same item ids with it); item ids
  come back from `UploadServiceDefinition`'s outputs and prefill Create Web App; an Arabic layer name publishes.
- **Deploy**: only a folder with `index.html` + `config.js` and at most 200 files / 25 MB is pushed (the
  repository is public; `github.py` checks this before any request, also for the MCP tool); the default folder
  is the one just generated; `pages_error` is reported.
- `get_request` is now written by every ribbon action (it was dead: nothing ever called `AppRequest.Set`).
- The four shell-outs all use stdin JSON + `SALAH_RESULT:` now, Publish included.

## Add-in 0.1.9 — fixes from the review of 2026-12-10 (released as addin-v0.1.9)
A read-only multi-agent review of the 0.1.8 change found these; each is fixed with a test in `tests/test_core.py`.
- **Publish, Replace ticked (Tile / Vector Tile)**: 0.1.8 lifted delete protection and removed every hosted layer,
  package and definition of that title (a hosted FEATURE layer included) before the new layer was even staged.
  Now `_replace_plan` picks only the old hosted layer of the same kind (`RECREATES`), its `Service2Data` sources,
  and same-kind leftovers that back nothing; a protected item stops the layer; `_remove` runs after
  `StageService` (Tile) or right before `arcpy.sharing.Publish` (Vector Tile, one step); a failure after the
  removal lists what was removed. The embedded script is exec'd in the tests with fake arcpy / arcgis (its own
  `__import__`, so it also runs with the real ones blocked). Not run against a portal.
- **`live_edit` add_field / calculate** passed the bare layer NAME to run_gp: geoprocessing takes the first layer
  of that name in the ACTIVE map, past the shared-name refusal and ignoring `map_name`. `run_gp` takes `layers`
  (argument positions) + `map` and passes the Layer object; `live.ops.live_run_gp_on_layer` pings first and sends
  `layers` only to 0.1.9+, refusing itself (`ambiguous`, `needs_addin`) for older add-ins.
- **Layer paths**: a top-level layer that shared its name with one in a group could not be addressed (its path is
  its name). `MapUtil.Match`: a leading '/' means "exactly this path from the top"; refusals list '/' paths.
  `MapUtil.Match` is non-generic on purpose: generic closures with a `T : Layer` constraint tripped the runtime
  reference check (stand-in `object` arguments), not Pro.
- **Deploy** reused an existing repository of that name silently (a second app deployed under the default name
  replaced the first site; any repository of the user could be overwritten). `github_pipeline` now answers
  `repo_exists` (files that would be replaced, whether Salah MCP made it, its default branch) unless
  `overwrite=true`; the dialog asks and runs again. Pushes and Pages use the repository's real name and default
  branch (they assumed the typed name and `main`); `config.js` is required as the docs said. `_main` treats a
  missing `overwrite` as true, because add-in 0.1.8's dialog told the user an existing repository is reused.
- Verified live on Pro 3.8.1 (throwaway project): bridge checks 25/25; run_gp `layers` refuses a shared name with
  '/' paths and passes the Layer of the active AND of another map; `live_edit` add_field + calculate through the
  server in a non-active map (value read back, field removed); '/districts' addresses a layer; the Publish and
  Deploy dialogs open. Not seen live: the Deploy question and the Publish replace path (no throwaway GitHub
  repository or portal tile layer was made for them).
- Observed, not ours: after `run_gp` Merge (of two scratch.gdb feature classes) EVERY later AddField in that Pro
  session failed with ERROR 000464 on an unrelated city.gdb layer - by name, by Layer object and by dataset path
  alike; queries, add_layer, CopyFeatures before it left no lock. Cause unknown (Pro's Merge). Run a live check
  that changes schema BEFORE any Merge, or in its own session.

## Enterprise geodatabase — verified facts
Tested on ArcGIS Pro 3.7 against SQL Server Express (throwaway geodatabases created by
`create_gdb`, then dropped) and PostgreSQL 18 (throwaway objects in an existing geodatabase, removed).
Harness scripts were run outside the repo; `tests/test_core.py` holds the backend-free versions.

- `Version.children` are Version OBJECTS and `Replica.datasets` are STRINGS (docs silent) - both were
  normalised; the originals broke JSON serialisation / raised AttributeError.
- `ReconcileVersions` compares names case-sensitively and silently drops mismatches ("target version has
  no edit versions to reconcile with") while returning success; `BLOCKING_VERSIONS` is a compress mode,
  not "these versions". Names are resolved via ListVersions and the LOG decides `reconciled`/`posted`.
- DEFAULT is `dbo.DEFAULT` in a DBO-schema SQL Server gdb. `DBO_SCHEMA` was used for test gdbs on purpose:
  `SDE_SCHEMA` would reuse the server-wide `sde` login that the developer's other gdbs depend on.
- `EnableEnterpriseGeodatabase` on SQL Server must switch on READ_COMMITTED_SNAPSHOT; this process's own
  cached connection was enough to block it even after `ClearWorkspaceCache`. With RCSI set beforehand by a
  DBA it succeeds; the error now returns that statement.
- POINT_IN_TIME: `GetCount` ignores the historical moment (current count); SearchCursor honours it. The
  date is UTC for non-versioned archives (gdb_from_date is stored UTC) and server-local time for
  traditional-versioned archives. Any date format worked (`historical_timestamp` parsed all four tried).
- `UpgradeGDB` raises ERROR 001046 on a current gdb; `upgrade_gdb` checks `currentRelease` first.
- `arcpy.ListFields` hides branch system fields; check INFORMATION_SCHEMA to prove branch registration.
- SQL Server cannot DROP LOGIN while it has sessions; pooled ODBC sessions are invisible to `ListUsers`
  (so `DisconnectUser` cannot reach them) and `ArcSDESQLExecute` cannot `KILL` (every statement runs in a
  transaction; tried 4 ways). `manage_principal` checks `sys.dm_exec_sessions` first and returns `kill_sql`.
- PostgreSQL: Create Database User grants privileges (PostGIS tables, the database) that block DROP ROLE;
  `DROP OWNED BY` is run only after proving the role owns no relations/functions outside its own schema.
- Esri: "Privileges on datasets in geodatabases must be granted or revoked using ArcGIS" - so
  `table_privileges` refuses versioned / archived / attachment datasets (several tables + views).
- The expired evaluation keycodes still passed "Validated authorization file" for creating/enabling.

## Portal - verified facts
Discovered with `inspect` on the installed arcgis 2.4.3 (arcgis-mapping 5.0.0, Python 3.13, pandas 3) and tested
live on the user's ArcGIS Online org (Publisher account, signed in through Pro) with throwaway `mcp_test_*`
items in the user's own content, kept private and deleted (checked gone). Admin operations (create users/roles,
org reports, Enterprise server admin) could NOT be run live - no admin rights - and are covered by mocked tests.

- `GIS("pro")` works from a thread other than the one that imported arcpy (1.0 s, search 0.2 s). It imports
  arcpy itself, so `connections._ensure_arcpy_on_its_thread` imports arcpy on THE arcpy thread first; otherwise
  that worker would become the importing thread and PostgreSQL calls on the arcpy thread would fail.
- **Import race:** two threads importing arcgis at once (the warm-up and a tool call) failed with "cannot import
  name 'FeatureCollection' from partially initialized module 'arcgis.features.feature'" and "partially
  initialized module 'arcgis' has no attribute 'auth'". Every arcgis import goes through `_imports.load` /
  `_imports.ensure_base` (one RLock); `connections.get` calls `ensure_base` first, and every portal op starts
  with `connections.get`. Do not add a bare `import arcgis...` in portal code.
- Deprecated (decorator writes `.. deprecated::` into the docstring; removed in 3.0): `ContentManager.add`
  (-> `Folder.add(ItemProperties, file=...)`, returns a Job: `.result()`), `Item.share`/`unshare` (->
  `item.sharing.sharing_level` = `SharingLevel.PRIVATE/ORG/EVERYONE`, `item.sharing.groups.add/remove`),
  `ContentManager.create_folder`/`rename_folder`/`delete_folder` (-> `content.folders.create/get().rename/delete`).
  The knowledge index flags 66 deprecated symbols.
- `create_view` has two bugs in 2.4.3, both hit live and both left a view item behind: `view_layers` is
  annotated `list[int]` but each entry needs `.properties` (pass layer objects), and `visible_fields`/`query`
  make it read `item.layers[0]` of the brand-new view before its layers exist ("list index out of range").
  `layers.schema(create_view)` creates the view plain, waits up to 15 s for its layer, applies
  `viewDefinitionQuery` + field visibility itself (object-id field kept visible), and on failure returns
  `possibly_created` ids.
- A `Group` hydrates lazily: `group.id` after `group.delete()` raises 400 - read ids before deleting.
- Non-admins get 403 on `gis.users.license_types` (and may on `roles.all()`): `access._lookups` falls back to
  `USER_TYPE_ALIASES` and returns a warning.
- `update_definition` replaces `drawingInfo` as a whole: renderer and labels are merged into the current one
  (`layers._merge_drawing`). `FeatureLayer.query` defaults to `return_all_records=True` - always page.
- Deleting a hosted feature layer while a view exists fails ("has a related Service item"): delete views first.
- Credits (Esri table): batch/stored geocoding 0.04 each; single unstored geocode, reverse, suggest free;
  `features.analysis.*(estimate=True)` returns credits (measured 0.012 for a 12-point buffer). `safety.credit_gate`.
- `knowledge.public_modules` walks packages with `pkgutil.iter_modules` WITHOUT importing (walk_packages imports
  every package to recurse and so pulled in `arcgis.learn`: 256 s); `HEAVY` skips `arcgis.learn` (138 s) and
  `arcgis.map.dataclasses` (pydantic web-map models, 37 s). Build 13 s, cached as
  `%LOCALAPPDATA%\arcgis_pro_salah_mcp\arcgis_api_index_<version>.json`; `_BUILD_LOCK` stops a second build.
- `portal_python` runs in-process on a worker thread (a subprocess would pay the 17-60 s arcgis import and a new
  sign-in each call); a timed-out call keeps running. Read mode is an AST seatbelt (mutating calls, attribute
  assignments like `sharing_level`/`privileges`, `os.remove`, `open(...,'w')`, `eval`...), not a sandbox.
- `portal_rest` sends the session token only to the portal host, its helper-service hosts, `*.arcgis.com` on
  ArcGIS Online, and `ARCGIS_SALAH_REST_HOSTS`.
- Confirm rail: irreversible / bulk / public / admin / credit-spending writes return `confirm_required` with a
  `preview`; low-risk additive writes (upload, add field, folder, private group, view, web map) run directly.
  Every write calls `safety.audit` (JSON lines, scrubbed of registered secrets and token/password patterns).

## Conventions (follow when adding tools)
1. **Result envelope.** Return `ok(data)` / `err(msg)` from `_result`; decorate
   the op with `@guard`.
2. **Lazy backend imports.** Never import `arcpy`/`arcgis` at module top level —
   import inside `_arcpy()` / `_arcgis()` so the package imports (and
   `test_core.py` runs) on machines without ArcGIS.
3. **Tool naming.** Prefix by layer: `pro_`, `live_`, `portal_`, `webapp_`.
4. **Adding a tool:** write the `@guard` op in the relevant module, then either a new action on an existing
   `@mcp.tool()` (preferred: `_dispatch` + `_need`) or a thin new wrapper in `server.py` with a precise
   docstring. A `pro_*` tool that needs no arcpy goes in `_NOT_ARCPY`. Re-run `scripts/build_llms.py`.
5. **Portal writes:** `safety.confirm_required` for irreversible/bulk/public/admin/credit operations,
   `safety.audit` for every write, secrets only via `safety.secret_from_env`, re-read after writing,
   `serialize.*` for anything returned, arcgis imports via `_imports`.

## Key constraint
ArcPy **cannot attach to a running ArcGIS Pro session** (Esri limitation), so the
`pro_*` tools operate on `.aprx`/`.gdb` files on disk. To drive the *live* session
the `live_*` tools POST to the **SalahAIBridge** .NET add-in — a loopback HTTP
listener (port 2026, no token) running inside Pro.

## Configuration
| Variable | Default | Read by |
| --- | --- | --- |
| `ARCGIS_PORTAL_URL` | `https://www.arcgis.com` | `config.py` (AGOL or Enterprise) |
| `ARCGIS_PROFILE` / `ARCGIS_USERNAME` | — | `config.py` → `portal_connect` |
| `ARCGIS_JS_SDK_VERSION` | `5.0` | `config.py` → generated `index.html` |
| `ARCGIS_WEBAPP_OUT` | `webapp-build` | `config.py`, and the C# buttons |
| `ARCGIS_BRIDGE_PORT` | `2026` | `config.py` **and** the add-in — both sides |
| `ARCGIS_BRIDGE_READONLY` | `false` | `live/policy.py` |
| `CLI_ANYTHING_ARCGIS_PYTHON` | — | **Python only** (`config.py`, `bootstrap.py`) |
| `ARCGIS_PRO_PYTHON` | — | **C# only** (the UI buttons' interpreter lookup) |
| `ARCGIS_SALAH_TOOLSETS` | all | Comma list of tool groups to keep (see Performance) |
| `ARCGIS_SALAH_CACHE_TTL` | `300` | Schema-cache TTL in seconds; `0` disables it |
| `ARCGIS_SALAH_NO_WARMUP` | `0` | Truthy skips the background arcpy import |
| `ARCGIS_SALAH_NO_REEXEC` | `0` | Truthy skips the `arcgispro-py3` re-exec |
| `ARCGIS_EGDB_AUTHORIZATION_FILE` | — | `pro/egdb.py`: the user's OWN keycodes file (never committed) |
| `ARCGIS_SALAH_AUDIT_LOG` | `%LOCALAPPDATA%\arcgis_pro_salah_mcp\audit.jsonl` | `portal/safety.py` (`off` disables) |
| `ARCGIS_SALAH_MAX_EDITS` / `_MAX_USERS` / `_CREDIT_LIMIT` | 5000 / 200 / 100 | `portal/safety.py` limits |
| `ARCGIS_SALAH_ALLOW_PORTAL_WRITE_EXEC` | `true` | `portal/pyexec.py` write mode |
| `ARCGIS_SALAH_REST_HOSTS` | — | `portal/rest.py` extra allowed hosts |
| `ARCGIS_SALAH_NO_PORTAL_WARMUP` | `0` | `bootstrap.py`: skip the arcgis import + Pro sign-in warm-up |
| `ARCGIS_SALAH_CACHE_DIR` | `%LOCALAPPDATA%\arcgis_pro_salah_mcp` | `portal/knowledge.py` index cache |

The last two are *not* interchangeable despite naming the same thing — set both
if you keep Pro somewhere non-standard.

## Tests
`tests/test_core.py` must stay backend-free and green with **no ArcGIS installed**
(213 tests; they also pass with `arcgis`/`arcpy` blocked from import). It covers the envelope/guard behavior, graceful ArcPy- and
bridge-absent degradation, the `live/policy.py` rails, `pro/metadata.py` theme
inference, both webapp generators, the cache (including the gdb-lock-file case
and the TTL), pipeline placeholder substitution, the `.pyt` and `.atbx`
generators, toolset gating, the argument validation that deliberately runs
*before* any backend import, `pro_batch`, and the portal layer against fake GIS objects (every onboarding
rule, safety rails, the read-mode guard, REST allowlist, layer edits/renderers, knowledge index,
resources and prompts). Anything needing a real ArcGIS install is in `tests/test_full_e2e.py` (8 tests, run
with `arcgispro-py3`, skipped without arcpy): the server over real stdio, pro ops with real arcpy on a
throwaway gdb, the lock a second process holds, and - with Pro open, the add-in and `ARCGIS_E2E_LIVE=1` -
the live commands and the run-inside-Pro lock fallback. The stdio test exists because the server once could
not start under `arcgispro-py3` at all (`mcp` 1.28 in the shared user site-packages, `httpx-sse` missing) and
nothing backend-free could see it. Portal live checks (real org) still live outside the repo. The e2e file also
builds a layout with every template in a throwaway project (8 tests now; 3 of them are the live group).

**Validate before importing the backend.** Ops such as `schema.add_attribute_rule`
and `unet.trace` check their arguments first and only then call `_arcpy()`. A bad
call then fails in microseconds instead of after a 25 s import — and the
validation stays unit-testable in this file.

## Documentation layout
`README.md` is the short front page (what it does, quick start with the add-in from the GitHub releases, the
ribbon, the live session, toolsets at a glance); the reference material lives in `docs/`: `TOOLS.md`, `RIBBON.md`,
`CONFIGURATION.md`, `PERFORMANCE.md`, `TROUBLESHOOTING.md`, `GEOAI.md`, `UTILITY_NETWORK.md`,
`ENTERPRISE_GEODATABASE.md`, `DEVELOPMENT.md` (moved out of a 1,049-line README, not rewritten). When a tool or a
count changes, update `docs/TOOLS.md` / `docs/PERFORMANCE.md` and the README's Tools table. The screenshots in
`docs/images/` (`arcgis-pro.png`, `ribbon.png`, `live-selection.png`, the dialog pictures) were taken with `PrintWindow` from a Pro
session on the demo data; the signed-in account (top right of Pro's title bar) and the Catalog pane are left out
on purpose; in the dialog pictures the account name and the folder paths were replaced with neutral text. The two
layout pictures (`layout-panel.jpg`, `layout-title-bar.jpg`) are real `pro_layout` output on synthetic data.
The add-in is published as GitHub releases tagged `addin-v<version>`, one `.esriAddinX` each.
Supported: ArcGIS Pro 3.6 and later (the user's decision, 2026-12-10), stated as "compatible with 3.8"; all three
ship Python 3.13 (3.6: arcgis 2.4.2 + pandas 2.3; 3.7: 2.4.3 + pandas 3.0; 3.8: 2.4.4 + pandas 3.0). Known 3.6
differences: `closeViews` has no wildcard (handled in `layout_render.swap`), arcgis 2.4.2 has no `gis.admin` for
non-admins (handled), `copy_item(folder=)` is ignored and `advanced_search` drops `filter` above 100 items (not
handled), and the locator map's per-frame layer visibility is a 3.7 feature (not seen on 3.6).

## Where the open work is
- `pro_symbology kind=categorized|graduated` build
  `lyr.symbology` renderers (UniqueValue / GraduatedColors) — implemented.
- Web app + dashboard generators (Maps SDK 5.0), mixed Feature/Tile/Vector-Tile
  publishing, and GitHub deploy are implemented (ribbon **v0.1.2**).
- `ROADMAP.md` has the rest: Enterprise auth, renderer-JSON builders, Vite output,
  client-side symbology overrides, live-bridge round-trip verification against a
  running Pro, and server-side (add-in) enforcement of the policy rails as
  defense-in-depth.
