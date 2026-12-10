# Tool reference

[← Back to the README](../README.md)

**75 tools in 14 groups, plus 24 resources + 1 resource template and 11 prompts.** Related operations share one tool
with an `action` argument — `pro_layer action=add|remove|rename|visibility|opacity`, `portal_item
action=get|update|move|delete|export|…` — so the model chooses between fewer, clearer tools. A wrong action
returns `code: "bad_action"` with the valid list; a missing argument is reported before ArcPy or arcgis is
touched. `ARCGIS_SALAH_TOOLSETS` keeps only the groups you need — see [Performance](PERFORMANCE.md).

Longer guides for three toolsets: [GeoAI and deep learning](GEOAI.md), [Utility Network](UTILITY_NETWORK.md) and
[enterprise geodatabases](ENTERPRISE_GEODATABASE.md).

## Highlights

| What | What you can ask for |
| --- | --- |
| **Portal layer** (22 tools, ArcGIS API for Python 2.4) | Anything in your org: search and manage items and folders, publish files / `.gdb` / feature classes / CSVs, share, clone between orgs, query and edit hosted layers, add fields, create filtered views, renderers and labels, web maps and scenes, Survey123 export, dashboard clone, StoryMaps, users / groups / roles, **CSV onboarding**, geocoding and analysis with credit estimates, org audit. |
| **Sign-in through ArcGIS Pro** | Nothing to configure: if Pro is signed in (Online or Enterprise), the portal tools use it. |
| **`portal_api` + `portal_python` + `portal_rest`** | *"Do X"* where no tool fits: the agent searches the **installed** arcgis library (signatures, docs, 66 deprecated symbols flagged with their replacements), inspects in read mode, then writes with your confirmation. |
| **`pro_batch`** | Several tools of any layer in **one** round trip, results passed along (`{{call1.data.published_item.id}}`), in parallel or in the background. |
| **Merged tools** | 156 tools became 72 with the same features (75 today, with `live_layer`, `live_edit` and `pro_layout`); the non-portal schema went from 21.7k to 15.3k tokens (chars/4) at the merge. Old → new names are in the table below. |
| **Playbooks, resources & prompts** | Playbooks via `pro_server action=guide` or `arcgis://guide/<topic>`; attach an item as context with `arcgis://portal/item/{item_id}`; prompts such as *plan_big_task*, *onboard_users_from_csv*, *org_audit*, *migrate_items_between_orgs*. |
| **Safety rails** | `confirm_required` previews for anything irreversible, bulk, public, admin or credit-spending; an audit log of every portal write; secrets only as env-var names, masked everywhere. |

**Playbooks, resources and prompts.** The 20 playbooks are reachable two ways: by the model itself with
`pro_server(action="guide", topic="portal-users")` (no topic lists them — works in every client), and as
MCP resources `arcgis://guide/<topic>` you can attach. The other resources are context worth attaching
without a tool call: `arcgis://live/project` (the project open in Pro), `arcgis://portal/my-content` (your 50
most recent items) and the template **`arcgis://portal/item/{item_id}`** (one item: card, sharing, every
layer's fields, or a web map's layers). In Claude Code: `@arcgis-pro-salah:arcgis://portal/item/<id>`; Claude
Code also gives the model tools to read resources. In Claude Desktop a resource reaches the chat when you
attach it. Server status, toolsets and the arcgis module map are tools (`pro_server`, `portal_api`), not
resources. Prompts (`/arcgis-pro-salah:<prompt>` in Claude Code) are saved workflows you pick; everything
they do can also be asked for in plain words.

<details>
<summary><b>Old tool names → new</b> (click)</summary>

| Old | New |
| --- | --- |
| `pro_ping`, `pro_get_info`, `pro_server_status`, `pro_toolsets`, `pro_job_status` | `pro_server action=ping\|info\|status\|toolsets\|job` |
| `pro_run_background`, `pro_job_submit` | `pro_batch background=true`, `pro_pipeline background=true` |
| `pro_project_info`, `pro_list_layers`, `pro_save_project` | `pro_project action=info\|layers\|save` |
| `pro_add_layer`, `pro_remove_layer`, `pro_rename_layer`, `pro_set_visibility`, `pro_set_opacity` | `pro_layer action=add\|remove\|rename\|visibility\|opacity` |
| `pro_get_features`, `pro_sql`, `pro_select_by_expression`, `pro_layer_summary`, `pro_describe_layer`, `pro_field_statistics` | `pro_query action=rows\|count\|summary\|describe\|stats` |
| `pro_add_field`, `pro_calculate_field` | `pro_field action=add\|calculate` |
| `pro_buffer`, `pro_clip`, `pro_spatial_join`, `pro_dissolve`, `pro_merge`, `pro_reproject`, `pro_repair_geometry`, `pro_extract` | `pro_analysis operation=…` |
| `pro_export_layer`, `pro_export_image`, `pro_export_pdf`, `pro_export_map_series` | `pro_export` (format from the extension) |
| `pro_apply_categorized/graduated/utility/water_utility_symbology`, `pro_symbols` | `pro_symbology kind=…` |
| 12 domain / subtype / attribute-rule tools | `pro_domain`, `pro_subtypes`, `pro_attribute_rules` (+ `pro_apply_schema`) |
| 5 topology tools | `pro_topology action=rules\|describe\|create\|validate\|export_errors` |
| 16 GeoAI tools | `pro_geoai_info`, `pro_geoai_text`, `pro_geoai_infer task=…`, `pro_geoai_train action=…` (+ `pro_dl_notebook`) |
| 16 utility-network tools | `pro_un_describe`, `pro_un_author action=…`, `pro_un_topology`, `pro_un_trace`, `pro_un_subnetwork` |
| `pro_toolbox_datatypes`, `pro_inspect_model` | `pro_toolbox_info what=datatypes\|model` |
| 35 `pro_egdb_*` tools | `pro_egdb_setup`, `_connection`, `_principals`, `_privileges`, `_dataset`, `_versions`, `_admin`, `_replica` |
| `live_list_layers`, `live_query`, `live_zoom_to`, `live_add_layer` | `live_map action=layers\|query\|zoom\|add_layer` |
| `live_add_database`, `live_add_toolbox` | `live_add_to_project` (by extension) |
| `portal_whoami`, `portal_search_items`, `portal_get_item`, `portal_publish_layer`, `portal_share_item`, `portal_create_webmap`, `portal_set_layer_symbology/labeling` | `portal_connect action=whoami`, `portal_search`, `portal_item action=get`, `portal_publish`, `portal_share`, `portal_map action=create`, `portal_layer_schema action=renderer\|labels` |
| `webapp_create_dashboard` | `webapp_create kind=dashboard` |

</details>

## Core: analysis and speed (`core`, always on)

| Tool | What it does |
| --- | --- |
| **`pro_context`** | Whole project/workspace in ONE call (maps, schemas, counts, sample rows, themes) — start here |
| `pro_find_layers` | "Which layer has population data?" without reading every schema |
| `pro_project` | info / layers / save of an `.aprx` (`"CURRENT"` = the project open in Pro) |
| `pro_layer` | add / remove / rename / visibility / opacity |
| `pro_query` | rows / count / summary / describe / stats of a dataset |
| `pro_field` | add / calculate a field |
| `pro_analysis` | buffer, clip, spatial join, dissolve, merge, reproject, repair, extract |
| `pro_symbology` | categorized, graduated, AM/FM utility glyphs, the whole water-utility look |
| **`pro_layout`** | A print layout laid out like a cartographer's, in one call: four templates, any page size, legend, locator map, scale bar and credits placed for you; built inside the open ArcGIS Pro session or in an `.aprx`; returns a preview image and notes on what still looks unfinished |
| `pro_export` | a dataset to a file, an existing layout to PDF/PNG/JPG, a map series to one PDF |
| `pro_run_gp` / `pro_execute_code` | any GP tool by name / arbitrary ArcPy |
| **`pro_pipeline`** | N GP tools in one call, outputs chained (`{{prev}}`, `{{stepN}}`); `background=true` |
| **`pro_batch`** | N tools of ANY layer in one call; `parallel`, `background`, `{{callN.data…}}` references |
| **`pro_server`** | status (answers instantly, even during a long call) / job polling / toolsets / info / ping |

### Layouts

Ask for "a layout" and the assistant calls `pro_layout`; it does not write layout code by hand.

| Template | What it is | Use it for |
| --- | --- | --- |
| `panel` (default) | Map beside a panel (below it on a portrait page): title, text, legend, locator map, scale, credits | Thematic and analysis maps |
| `title_bar` | Full-bleed map over a title band; legend and scale in cards on the map | Slides, web, short legends |
| `title_block` | Framed sheet with a ruled strip: locator, title, scale, coordinate system, date, author | Engineering, utility and official sheets |
| `minimal` | Full-bleed map with a title card and small floating cards | Posters and figures |

- Pages A5 to A0, Letter, Legal, Tabloid, ANSI C to E, Arch D and E, a 16:9 slide, or any size in millimetres.
  The orientation follows the shape of the data; type and margins grow with the page.
- The map is fitted to the data at a round scale (1:25,000, not 1:23,480) and kept clear of the cards that float
  on it. The scale bar has whole round numbers and is left out where it would mislead (Web Mercator or degrees
  at a small scale). The legend has no "Legend" heading, lists only data layers, and ArcGIS Pro's raw class
  labels (`4430.000000 - 5790.000000`) are rewritten as `4,430 – 5,790`.
- `legend_labels` prints readable names instead of dataset names; an Arabic title turns the layout's own words
  Arabic. `export` writes PDF, PNG, JPG, SVG or TIFF.
- Built **inside the open ArcGIS Pro session** when the project is open there (the layout appears and opens at
  once; you save), otherwise in the `.aprx` on disk.
- The answer lists what still looks unfinished (a title that says "Map of", dataset names in the legend, no
  sources, a legend that had to be shrunk) and carries a preview image, so the assistant can correct it and call
  again with `overwrite`. Overwrite replaces only a layout `pro_layout` made, never one you made by hand.

The design numbers come from Esri's own layout templates in ArcGIS Pro and from published cartographic guidance;
the playbook `pro_server(action="guide", topic="layouts")` lists the rules and the sources.

## Schema, validation, GeoAI, Utility Network, authoring

| Group | Tools |
| --- | --- |
| `schema` | `pro_domain` (list/create/assign/delete), `pro_subtypes` (describe/set), `pro_attribute_rules` (describe/add/evaluate/enable/disable/delete), **`pro_apply_schema`** (a whole schema in one call) |
| `validate` | `pro_topology` (rules/describe/create/validate/export_errors), `pro_check_geometry`, **`pro_validate_all`** ("is my data clean?") |
| `geoai` | `pro_geoai_info` (environment/model/model_types — call first), `pro_geoai_text` (detect from a sentence), `pro_geoai_infer` (detect, classify pixels/objects, change, embeddings, similar, foundation models), `pro_geoai_train` (export chips, train, accuracy, train-and-detect), `pro_dl_notebook` |
| `unet` | `pro_un_describe` (model / trace types), `pro_un_author` (build from a spec, or one piece at a time), `pro_un_topology`, `pro_un_trace` (add_locations / all 10 trace types), `pro_un_subnetwork` |
| `authoring` | **`pro_create_python_toolbox`** (workflow → `.pyt` tool, preferred), `pro_create_model` (ModelBuilder, linear feature-class chains only), `pro_toolbox_info` |

## Toolbox authoring (`authoring` toolset)

**Turning a workflow into a tool with parameters** — use **`pro_create_python_toolbox`**. It writes a
working `.pyt` (parameters, validation, messages) and adds it to the open project. It handles any
tool, multi-input tools such as Intersect, and any intermediate type. Steps use keyword arguments;
`{{param}}` is a parameter, `{{stepN}}` an earlier output, `{{memory}}` an in-memory intermediate that
is deleted when the tool ends. Verified: a Clip -> Intersect -> Export `.pyt` ran on real data and its
output matched an independent arcpy computation (3 rows, area 9000.0). The first time Pro loads a
`.pyt` it shows a *trust the code source* dialog; until you click Trust, `live_*` calls time out.

**`pro_create_model`** writes an editable **ModelBuilder** model into a `.atbx`, but only **linear
chains of feature-class tools** are verified to run. It refuses (`code="unsupported_model"`) what
did not: multi-input tools (Intersect/Union/Merge...) fed from a reference, and folder/file/layer
intermediates such as an Export -> Train -> Detect deep-learning chain. `allow_unverified=True`
overrides it if you hold a Pro-authored model of the same chain to match. Canvas Groups cannot be
generated. `pro_toolbox_info what=model` reads any `.atbx` back (Esri's own included);
`pro_toolbox_info what=datatypes` lists valid parameter datatypes.

## Live (`live_*`): the open ArcGIS Pro session

`live_ping`, `live_map` (layers / query / zoom / add_layer / **selection / select / clear_selection**),
**`live_layer`** (a layer's info, or how it is shown in the open map: definition query, visibility,
transparency, Arcade labels, simple / unique / graduated renderer, rename, remove), **`live_edit`** (add /
update / delete features in one undoable Pro edit operation, add_field, calculate, and the edit session:
status / undo / redo / save / discard), `live_run_gp` (confirm; add-in 0.1.7+),
`live_export_layout`, `live_get_request` (what you queued from the ribbon), **`live_add_to_project`** (a `.sde`
/ `.gdb` into the open project's Databases — add-in 0.1.5+; an `.atbx` / `.tbx` / `.pyt` into its Toolboxes —
add-in 0.1.4+, verified on Pro 3.7). `live_edit` add_field / calculate act on exactly the layer named, in
`map_name`: a name two layers share is refused (name one by its path, `/Group/Layer`); a map other than the
active one needs add-in 0.1.9. The selection, `live_layer` and `live_edit` need add-in **0.1.7**; all of
them were run against a live ArcGIS Pro 3.8.1, and again with add-in 0.1.8.

**A layer in the Contents pane is no longer a problem for `pro_*` tools.** They run outside Pro, so a layer of
the open map is locked for them (`ERROR 000464` / `160706`). With the add-in running, a tool that hits that
lock is run inside Pro automatically and its result says `ran_in`; without it the error has code `locked` and
says what to do. A layer with unsaved edits cannot change its schema even in Pro: save or discard first.

## Portal (`portal_*`): ArcGIS Online and Enterprise

Signs in through ArcGIS Pro by itself (see [Authentication](CONFIGURATION.md#sign-in-to-arcgis-online--enterprise)). Built on the
installed arcgis **2.4.3**, every signature read with `inspect`, no deprecated calls (`Folder.add` instead of
`content.add`, `item.sharing` instead of `item.share`, `folders.create` instead of `create_folder`).

| Group | Tools | What you can ask for |
| --- | --- | --- |
| `portal_base` | `portal_connect` (connect/whoami/list/disconnect), `portal_search`, `portal_item` (get, data, update, move, copy, protect, delete, dependencies, download, **export** → downloaded, reassign, usage), `portal_folders`, **`portal_publish`**, `portal_share`, `portal_clone` | *"Publish this CSV / shapefile / gdb / feature class"*, *"export my layer to a file geodatabase"*, *"share these with the QA group"*, *"copy these items into the other org"* |
| `portal_data` | `portal_layer_query` (describe, paged query, count, stats), `portal_layer_edit` (edit with dry-run diff, calculate, append/upsert, truncate), `portal_layer_schema` (add/delete field, capabilities, **renderer from the data**, labels, raw definition, **filtered read-only view**, overwrite) | *"Add a STATUS field and set it to 'new' where it is empty"*, *"make a read-only view of POP > 50 with only NAME and POP"* |
| `portal_maps` | `portal_map` (create from items/URLs with the org basemap, auto popups and a renderer; describe; add/remove layers; popup; renderer; filter; basemap; web scene), `portal_apps` (Survey123 info/export, dashboard clone-and-remap, StoryMap, dependency graph) | *"A web map of that view coloured by population"*, *"export my survey's data to CSV"* |
| `portal_admin` | `portal_users` (search/get/create/update_access/disable/enable/delete/transfer), **`portal_onboard`** (CSV template → validate → run → report), `portal_groups`, `portal_roles` (roles, presets like *GIS Specialist*, user types, privileges), `portal_admin` (org summary, credits, usage, audit CSV, licenses, history, Enterprise servers/services/logs, notebooks, this server's audit log) | *"Onboard these 50 users from the CSV"*, *"who never logged in?"* |
| `portal_analysis` | `portal_geocode` (single / reverse / suggest free; **batch** with a credit estimate), `portal_analysis` (hosted spatial analysis: list, describe, estimate, run; any GP service) | *"Geocode this address table"* — it tells you the credits first |
| knowledge + escape hatches | `portal_api` (search / doc / members of the INSTALLED library, deprecations + replacements, version, module map), `portal_python` (read mode by default; write mode needs confirm and is audited; sessions), `portal_rest` (raw REST on the portal's own hosts) | Anything no tool covers |

**CSV onboarding** follows the rules of the `bulk_add_users.py` script it was ported from: every row validated
first (one bad row blocks the run); role names and user types resolved to IDs; user type set **before** the role;
nobody created directly as Administrator (created as User, then promoted, flagged in the preview); each account
re-read after the write; preset roles created only when the CSV uses them; ArcGIS Online without a password sends
an email invitation; the report CSV never contains passwords; UTF-8 with BOM so Arabic names survive Excel.

**Confirm first:** deleting items/folders/groups/users/roles, sharing publicly, bulk edits (deletes, calculate,
append, truncate), schema deletes, user/role/admin changes, onboarding runs, clones, notebook runs, service
start/stop, credit-spending geocoding/analysis, `portal_python` write mode and non-read REST POSTs all return
`code: "confirm_required"` with a preview first. Low-risk additive writes (upload, add field, folder, private
group, view, web map) run directly. Every write lands in the audit log
(`%LOCALAPPDATA%\arcgis_pro_salah_mcp\audit.jsonl`).

**What was verified live** (a real ArcGIS Online organization, a non-admin Publisher account signed in
through Pro; throwaway
`mcp_test_*` items in its own content, kept private, deleted afterwards and checked gone): sign-in through Pro,
search, folders, roles, user types (403 → aliases), get user, `portal_api` search/doc, `portal_python` read +
write refused, `portal_rest`, org summary, single geocode (free), batch geocode refused without confirm,
parallel batch; then publish a CSV → describe → query → stats → add field → dry-run edit → updates + adds →
delete refused, then confirmed → calculate → unique renderer → labels → **filtered view** (7 of 12 rows, 2
visible fields) → web map from the view with class breaks → add/remove layer, popup, basemap by alias →
dependency graph → update / protect / delete refused / unprotect → **export to File Geodatabase and download** →
private group share/unshare → public sharing refused → clone preview → analysis credit estimate → batch with a
reference → onboarding template and validation of the sample CSV. **Not run live** (no admin rights / would
spend credits): creating users and roles, admin reports, Enterprise server tools, paid geocoding and analysis —
those are covered by mocked unit tests.

**Two arcgis 2.4.3 bugs found and worked around:** `create_view(view_layers=[0])` (typed `list[int]`) crashes
reading `.properties` from the int, and `create_view(visible_fields=…, query=…)` reads the new view's layers
before they exist — both after the view item was created. The tool creates the view plain, waits for its layer,
then applies the filter and visible fields itself; if anything fails it returns the ids of what was created.

## WebApp (`webapp_*`)

`webapp_create` (`kind=app` — map + widgets; `kind=dashboard` — live indicators, category breakdown and a
features-in-view list), `webapp_github_pipeline` (deploy to GitHub + Pages; a repository that already exists
answers `repo_exists` with the files that would be replaced, and is written to only with `overwrite=true`).
