# Live Bridge Protocol

The contract between the Python MCP server (`live_*` tools) and the .NET add-in
running inside ArcGIS Pro. Keep this file authoritative — both sides implement
against it.

## Transport

- **HTTP/1.1 over loopback only:** `http://127.0.0.1:<port>`. Default port
  `2026` (override with env `ARCGIS_BRIDGE_PORT`). Never bind a routable IP.
- **One endpoint:** `POST /cmd`. (Optionally `GET /health` for a no-auth liveness
  check returning `{"ok":true,"data":"alive"}`.)
- **Content-Type:** `application/json; charset=utf-8`. Required: a body declared as anything else is refused
  (HTTP 415). The body is a JSON object of at most 8 MB (HTTP 413 beyond that).

## Authentication

None. The listener binds `127.0.0.1` only (never a routable interface), so it is
reachable solely from processes on the same machine. This is a local developer
tool — there is no token; `POST /cmd` is accepted from any loopback client.

One kind of local client is refused since add-in 0.1.8: a web page. A page open in the user's browser can also
reach `127.0.0.1`, so a request that carries an `Origin` header gets HTTP 403, and because the body must be
declared as JSON a page cannot send a command with a plain form or a `no-cors` fetch either.

## Envelope

Identical to the rest of the system, so the agent sees one contract everywhere.

Request body:
```json
{ "command": "zoom_to", "params": { "layer": "cities" } }
```

Response body:
```json
{ "ok": true,  "data": { "...": "..." } }
{ "ok": false, "error": "Layer 'cities' not found." }
```

HTTP status is `200` for both ok/err application results; non-200 only for
transport failures (400 bad request / 403 from a web page / 404 / 413 too large / 415 not JSON / 500).

## Execution rule

Every handler that touches the project, maps, layouts or views runs its work
inside `QueuedTask.Run(() => { ... })` (the Main CIM Thread). The HTTP worker
thread awaits that task, then serializes the result.

## Command catalog (v1)

| `command` | `params` | `data` returned |
| --- | --- | --- |
| `ping` | — | `{ protocol_version, addin_version, project, project_path, maps[], layouts[], active_view, active_map, active_layout, has_unsaved_edits, busy, last_transport_error }` |
| `list_layers` | `{ map? }` | `{ map, layers: [{name, type, visible, path?}] }` |
| `zoom_to` | `{ layer, selection?, map? }` | `{ layer, map, extent }` |
| `query` | `{ layer, where?, fields?, limit?, map? }` | `{ map, fields, rows[], returned }` |
| `run_gp` | `{ tool, args[], env{}, layers?[], map? }` (`kwargs` is read as `env`) | `{ tool, outputs[], messages[], via, steps[], layers? }` (outputs added to active map) |
| `add_layer` | `{ path, map? }` | `{ added, type, map }` |
| `export_layout` | `{ layout, out_path, dpi? }` | `{ output, format, dpi, bytes }` |
| `add_toolbox` | `{ path }` | `{ path, registered, already_registered, steps[] }` |
| `add_database` | `{ path }` | `{ path, registered, already_registered, steps[] }` |
| `get_request` | `{ clear? }` | `{ pending, kind, text, created_at }` (what the user queued from the ribbon) |
| `selection` | `{ action: get\|select\|clear, layer?, where?, method?, fields?, limit?, map? }` | get: `{ map, total, layers: [{layer, count, object_ids[]}], fields?, rows[]? }`; select: `{ layer, selected }`; clear: `{ cleared }` |
| `layer_info` | `{ layer, map? }` | `{ name, type, visible, transparency, geometry, definition_query, selected, renderer, count, count_shown, source, dataset, fields[], labels }` |
| `layer_set` | `{ layer, map?, definition_query?, visible?, transparency?, labels?, renderer?, name?, remove? }` | `{ changed[], layer: layer_info }` (or `{ changed: ["removed"], removed, map }`) |
| `edit_features` | `{ layer, map?, adds?, updates?, deletes?, save?, name? }` | `{ layer, added, updated, deleted, added_object_ids[], saved, has_unsaved_edits, steps[] }` |
| `edit_session` | `{ action: status\|undo\|redo\|save\|discard, map? }` | `{ action, has_unsaved_edits, editing_enabled, can_undo, can_redo, undo_stack[] }` |

### Notes per command
- **`ping`** — cheap health/context read; safe to call often. It always answers: when the main CIM thread is
  busy for more than 8 s (a long tool, a dialog such as "trust the code source") the reply is
  `{ busy: true, protocol_version, addin_version, note }` instead of a client timeout. `active_view` is the
  active map's name, else the caption of the pane in front; `active_layout` is set when a layout view is in
  front. `last_transport_error` is the last failure of the listener itself (not of a command), with its time.
- **A layer is named by its name or by its path** (`Group/Layer`, as `list_layers` gives it for a layer in a
  group or a repeated name). Two layers of the same name are refused with their paths; a command never acts on
  "the first layer called that" (an edit or a delete would land on whichever is higher in the Contents pane).
  A path that starts with `/` is matched exactly, from the top of the Contents pane (0.1.9): `/roads` is the
  top-level layer and nothing inside a group. Without it, a top-level layer that shares its name with one in a
  group could not be addressed at all, because its path is its name; the refusal now lists the paths that way.
- **`run_gp`** — builds the arguments with `Geoprocessing.MakeValueArray` inside `QueuedTask.Run` and starts
  `Geoprocessing.ExecuteToolAsync(tool, values, env, flags: ...)` on the UI dispatcher. Until add-in 0.1.7 the
  call bound to the overload that takes a `CancelableProgressor`, with null, and threw NullReferenceException
  for every tool. Fallbacks: `CancelableProgressor.None`, then without adding outputs to the map. Returns
  `{ tool, outputs[], messages[], via, steps[] }` (`messages` are the tool's warnings). `tool` is
  `toolbox.Tool` (`management.AddField`); a layer name of the active map is a valid input. An element of `args`
  that is a JSON array is a multivalue parameter (0.1.8; it used to arrive as the text `["A","B"]`). `env` are
  geoprocessing environments, not named parameters. A call that could not be STARTED is tried the next way;
  once the tool is running its failure is final, so a tool is never run twice. Verified live.
  `layers` (0.1.9) lists the positions in `args` that name a layer of `map` (default: the active map). Each is
  looked up like every other command does it (a shared name is refused before anything runs, a path picks one)
  and the Layer itself goes to `MakeValueArray`: geoprocessing given a NAME takes the first layer of that name
  in the active map, so `live_edit` add_field / calculate could change a layer nobody chose. The reply's
  `layers` says which layer and map were used. The Python client sends `layers` only to 0.1.9+ (`ping`'s
  `addin_version`); with an older add-in it makes the same refusal itself.
- **`selection`** (0.1.7) — `get` reads `Map.GetSelection()`; with `layer` it also returns that layer's
  selected rows (only the `fields` asked for). `select` is `FeatureLayer.Select(where, method)` with `method`
  new | add | remove | and. `clear` clears one layer or the whole map. It changes no data.
- **`layer_info` / `layer_set`** (0.1.7) — `layer_set` changes how the layer is shown in the open map, never
  its data: `definition_query` (`""` clears), `visible`, `transparency` 0-100, `labels`
  `{ visible?, expression? }` (Arcade, written to the layer's first label class), `renderer`
  `{ type: simple|unique|graduated, field?, color?: [r,g,b], to_color?, classes?, size? }`, `name`, or
  `remove: true` (out of the map; the data stays). `count_shown` applies the definition query.
- **`edit_features`** (0.1.7) — one `EditOperation` (on Pro's undo stack, inside the user's edit session):
  `adds: [{ attributes?, geometry? }]`, `updates: [{ object_id, attributes?, geometry? }]`,
  `deletes: [object ids]`. `geometry` is `{ x, y, wkid? }` (4326 by default) or Esri geometry JSON, projected
  to the layer's spatial reference; dates are ISO strings; unknown or read-only fields are refused before
  anything is changed. Works on feature layers and standalone tables. Unsaved unless `save: true`, which
  saves the whole edit session. Editing is switched on first if the project has it off.
- **`edit_session`** (0.1.7) — `status`, `undo` / `redo` (the map's operation manager), `save` / `discard`
  (`Project.SaveEditsAsync` / `DiscardEditsAsync`: EVERY unsaved edit, the user's included).
- **No active view** — commands that take `map?` use the active map view's map, or the project's first map
  when no map view is active (after a geoprocessing tool the focus can be on another pane).
- **Errors** from any handler are `{ ok:false, error, type, where }`; `where` is the first stack frame.
- **`zoom_to`** — zooms a view of the map to the layer's extent (any layer type), or to the layer's selection
  when `selection: true`. With no active map view, the first open view of that map is used (the open views are
  read on the UI thread). An empty layer is an error, not a zoom to nowhere.
- **`export_layout`** — resolves the layout by name and exports it in the format of `out_path`'s extension:
  `.pdf` (300 dpi unless given), `.png`, `.jpg`, `.tif`, `.svg` (200 dpi). `out_path` must be a full path; its
  folder is created; the path is validated before and the file checked after (`Layout.Export` returns nothing).
- **`add_layer`** — a path on disk is normalised first (`C:/data\x.gdb/roads` made Pro answer "unsupported
  data type"); a URL is left as it is. A missing file and a layer Pro could not create are errors.
- **`edit_features` / `edit_session`** — `saved` is what `Project.SaveEditsAsync` answered, and a failed save or
  discard is an error (0.1.8; the reply used to say saved whatever Pro answered).
- **`add_toolbox`** (add-in 0.1.4+) — registers an existing `.atbx`/`.tbx`/`.pyt` in the open project's
  Toolboxes with the public `ItemFactory.Create` + `Project.AddItem`, verified against
  `Project.GetItems<GeoprocessingProjectItem>()`; attempts are returned in `steps`.
- **`add_database`** (add-in 0.1.5+) — adds an existing `.sde` connection file (or a `.gdb`) to the open
  project's Databases with the same public `ItemFactory.Create` + `Project.AddItem` route, verified against
  `Project.GetItems<GDBProjectItem>()`. `pro_egdb_connection action=create` calls it after writing the file.
- **`get_request`** — what the user last did from the ribbon, for the agent to carry on from (written since
  0.1.8; before that nothing ever set it). `kind` is `publish` | `web_app` | `dashboard` | `deploy`; `text` is a
  JSON document: the published item ids and folder, the generated folder and preview address, or the repository
  and live address. Pass `{"clear": true}` to consume it.

## Client-side safety policy

Because these commands act on a *live* session a human is using, the Python
client (`live/policy.py`) enforces two guard rails **before** sending a request,
so a refused command never reaches the add-in:

- **Read-only mode** — set env `ARCGIS_BRIDGE_READONLY` (truthy: `1/true/yes/on`)
  to refuse every mutating command (`run_gp`, `add_layer`, `export_layout`, `add_toolbox`, `add_database`,
  `layer_set`, `edit_features`, and `edit_session` except `status`).
  Reads and navigation (`ping`, `list_layers`, `query`, `zoom_to`, `selection`, `layer_info`) stay allowed.
  Refusal envelope: `{"ok": false, "error": "...", "code": "readonly"}`.
- **Destructive confirmation** — `run_gp` can overwrite/delete data, so it
  requires an explicit `confirm=true`; so do `deletes` in `edit_features`, `save: true`, and `edit_session`
  `save` / `discard` (they act on the user's own unsaved edits too). Without it:
  `{"ok": false, "error": "...", "code": "confirm_required"}`.

These are agent-facing safeguards, not transport security; the loopback bind is
the trust boundary. (Server-side enforcement in the add-in is a planned
defense-in-depth follow-up.)

## Error model

| Situation | Response |
| --- | --- |
| Malformed JSON, a body that is not an object, a missing or non-text `command` | HTTP 400, `{"ok":false,"error":"bad request: ..."}` |
| A request with an `Origin` header (a web page) | HTTP 403 |
| A body larger than 8 MB / not declared as JSON | HTTP 413 / 415 |
| Unknown command | HTTP 200, `{"ok":false,"error":"unknown command 'x' (SalahAIBridge <version> knows: ...)"}` |
| Handler threw | HTTP 200, `{"ok":false,"error":"<message>","type":"<ExceptionType>"}` |
| No open project / no map | HTTP 200, `{"ok":false,"error":"No project is open in ArcGIS Pro."}` / `"No map is open in this project."` |
| Two layers of the name given | HTTP 200, `{"ok":false,"error":"2 layers are named 'x' ... Say which one by its path: ..."}` |

## Python client (`live/client.py`) responsibilities

- Read `ARCGIS_BRIDGE_PORT` from config (default 2026).
- `post(command, params) -> dict`: send the request, parse JSON, and return the
  envelope as-is (so `live_*` tools just forward it).
- Surface connection errors as `{"ok": false, "error": "bridge unreachable: ..."}`
  so the agent gets a clean message when ArcGIS Pro / the add-in isn't running.

## Versioning

Add a `protocol_version` to the `ping` `data`. Bump it on breaking changes;
the client can warn on mismatch.
