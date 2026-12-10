# ArcGIS Pro Salah MCP

**Work in ArcGIS in plain language.** An MCP server and an ArcGIS Pro add-in that let an AI assistant run
geoprocessing, edit the map you have open, publish to ArcGIS Online or Enterprise, and build a web app or
dashboard from the result. It works with Claude, Google Antigravity and any other
[Model Context Protocol](https://modelcontextprotocol.io) client.

[![Add-in release](https://img.shields.io/github/v/release/Ahmed-salah-muhammed/ArcGIS_Salah_MCP?label=release&color=0079c1)](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases/latest)
![ArcGIS Pro 3.6 or later](https://img.shields.io/badge/ArcGIS%20Pro-3.6%2B-0079c1)
![75 tools](https://img.shields.io/badge/MCP%20tools-75-6f42c1)

**[Download the add-in](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases/latest)** ·
[Quick start](#quick-start) · [Tools](#tools) · [Documentation](#documentation)

![ArcGIS Pro with the Salah MCP tab on the ribbon; the map shows the sample cities coloured by population, labelled, with 50 km service areas around them](docs/images/arcgis-pro.png)

*The Quick start example in ArcGIS Pro: 50 km service areas around the sample cities, coloured by population and
labelled through the `live_layer` tool.*

## What you can ask for

| You say | What runs |
| --- | --- |
| "Buffer the cities by 50 km and add the result to my map." | `pro_analysis`, then `live_map` |
| "Colour the parcels by land use and label them with the owner's name." | `live_layer` |
| "Select the pipes installed before 1990 and set their status to Replace." | `live_map`, `live_edit` |
| "Add a STATUS field to this layer." (while it is open in the map) | `pro_field`, run inside ArcGIS Pro |
| "Is my data clean?" | `pro_validate_all` |
| "Make a layout of this map on A3 and export it as PDF." | `pro_layout` |
| "Publish it to ArcGIS Online and share it with the Field team group." | `portal_publish`, `portal_share` |
| "Build a dashboard from it and put it on GitHub Pages." | `webapp_create`, `webapp_github_pipeline` |
| "Onboard these 50 users from the CSV." | `portal_onboard` |

You can also skip the assistant: the **Salah MCP** tab in ArcGIS Pro has one-click buttons to publish layers,
create a web app or a dashboard, and deploy it.

## How it works

One server, four groups of tools. Each group is backed by a different Esri technology.

```mermaid
flowchart LR
    you(["You"]) --> client["MCP client<br/>Claude · Antigravity · others"]
    client -- stdio --> server["ArcGIS Pro Salah MCP<br/>FastMCP server"]
    server --> pro["pro_*<br/>ArcPy"]
    server --> live["live_*<br/>loopback HTTP"]
    server --> portal["portal_*<br/>ArcGIS API for Python"]
    server --> webapp["webapp_*<br/>static generator"]
    pro --> files[("Projects and geodatabases<br/>on disk")]
    live --> addin["SalahAIBridge add-in<br/>inside the open ArcGIS Pro"]
    portal --> org["ArcGIS Online / Enterprise"]
    webapp --> site["Web app or dashboard<br/>Maps SDK for JavaScript 5.0"]
    site -.-> pages["GitHub Pages"]
```

| Layer | Tools | What it does |
| --- | --- | --- |
| **Pro** | `pro_*` | Geoprocessing, project and layer management, geodatabase schema, topology validation, GeoAI, Utility Network, enterprise geodatabases, and authoring `.pyt` toolboxes and ModelBuilder models |
| **Live** | `live_*` | The ArcGIS Pro session you have open: read the map and your selection, style layers, edit features, run tools |
| **Portal** | `portal_*` | Your ArcGIS Online or Enterprise organization: items, publishing, sharing, hosted layers, web maps, users and groups, geocoding and analysis |
| **WebApp** | `webapp_*` | A static web app or dashboard from a web map, deployed to GitHub Pages |

**Why two ways into ArcGIS Pro.** ArcPy works on project and geodatabase files on disk and cannot attach to a
running ArcGIS Pro session. The `pro_*` tools therefore run headless, and the `live_*` tools reach the session you
have open through the **SalahAIBridge** add-in, a small HTTP listener inside Pro that only accepts connections from
your own machine.

## Quick start

### Requirements

- **ArcGIS Pro 3.6 or later** on Windows, compatible with ArcGIS Pro 3.8 (tested on 3.8.1). The add-in is
  built against the ArcGIS Pro 3.6 SDK, so add-in 0.1.8 loads in 3.6 and every later 3.x release; the releases
  before 0.1.8 need 3.8.
- An MCP client: Claude Desktop, Claude Code, Google Antigravity, or another one.
- To publish: be signed in to ArcGIS Online or your Enterprise portal in ArcGIS Pro. The portal tools use that
  sign-in, so there is nothing else to configure.

### 1. Install the server

The server must run in ArcGIS Pro's own Python, the only one that has ArcPy.

```bat
git clone https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP.git
cd ArcGIS_Salah_MCP
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" -m pip install -e ".[portal]"
```

`[portal]` adds the ArcGIS API for Python for the `portal_*` tools; leave it out if you do not need them. If pip
cannot write to `Program Files`, it installs into your user site-packages, which ArcGIS Pro's Python also reads.

### 2. Install the add-in

1. Download `SalahAIBridge-<version>.esriAddinX` from the
   **[latest release](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases/latest)**.
2. Close ArcGIS Pro.
3. Double-click the file and choose **Install Add-In**.
4. Open ArcGIS Pro. The **Salah MCP** tab is on the ribbon, and the bridge listens on `127.0.0.1:2026`.

Earlier versions are on the [releases page](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases).
To build the add-in yourself, see [Development](docs/DEVELOPMENT.md#building-the-add-in).

### 3. Connect your MCP client

Every client takes the same entry: ArcGIS Pro's Python, running the server module.

```json
{
  "mcpServers": {
    "arcgis-pro-salah": {
      "command": "C:\\Program Files\\ArcGIS\\Pro\\bin\\Python\\envs\\arcgispro-py3\\python.exe",
      "args": ["-m", "arcgis_pro_salah_mcp.server"]
    }
  }
}
```

| Client | Where it goes |
| --- | --- |
| Claude Desktop | **Settings → Developer → Edit Config** (`claude_desktop_config.json`) |
| Claude Code | `claude mcp add arcgis-pro-salah -- "C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" -m arcgis_pro_salah_mcp.server` |
| Google Antigravity | Agent panel → **MCP servers → Edit raw config** (`mcp_config.json`) |

Quit the client completely and open it again; a client keeps the server process it started. Settings such as
the portal URL or a smaller tool list go in an `env` block next to `args`: see
[Configuration](docs/CONFIGURATION.md).

### 4. Try it

Build the sample geodatabase, then ask for the whole chain in one message:

```bat
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" demos\setup_sample.py
```

> "Buffer `sample.gdb/cities` by 50 km, publish the result to my ArcGIS Online as 'City Service Areas', build a web
> map, then generate a dashboard."

The assistant runs `pro_analysis` for the buffer, publishes and creates the web map in one `pro_batch` call
(`portal_publish`, then `portal_map`), and finishes with `webapp_create`. Preview the dashboard locally:

```bat
cd webapp-build && python -m http.server 5500
```

## The Salah MCP ribbon

The add-in adds a tab to ArcGIS Pro with seven buttons, so the publish and web-app steps also work without an
assistant.

![The Salah MCP tab: Stop Server, Ping, Zoom to Layer, Publish, Create Web App, Create Dashboard, Deploy Web App](docs/images/ribbon.png)

| Button | What it does |
| --- | --- |
| **Stop / Start Server** | Shows whether the bridge for the `live_*` tools is running, and switches it. It runs from the moment ArcGIS Pro opens |
| **Ping** | Shows what the assistant can reach: the open project, its maps and layouts |
| **Zoom to Layer** | Zooms the map to the layer selected in the Contents pane |
| **Publish** | Publishes the layers you tick as feature, tile or vector tile layers, with an optional web map. Nothing you already own is replaced unless you ask |
| **Create Web App** | Generates a static web app from a web map and previews it on your computer |
| **Create Dashboard** | Generates a dashboard with indicators, a category breakdown and a features-in-view list |
| **Deploy Web App** | Pushes the generated folder to a public GitHub repository, after you confirm what is sent, and can enable GitHub Pages |

Each dialog, with screenshots, is described in [The Salah MCP ribbon](docs/RIBBON.md).

## Working in the map you have open

With the add-in running, the assistant works on the session you are looking at.

![The Contents pane and the map in ArcGIS Pro; three cities are selected and the status bar reads Selected Features: 3](docs/images/live-selection.png)

*`live_map action=select` with `population > 4000000`: three features selected in the open map.*

- **Read**: the layers of the map, rows of a layer, and what you have selected (`live_map`).
- **Style**: definition query, visibility, transparency, Arcade labels and simple, unique-value or graduated
  renderers (`live_layer`). Nothing is written to the data.
- **Edit**: add, update and delete features in one edit operation that lands on ArcGIS Pro's undo stack, inside
  your own edit session; plus undo, redo, save and discard (`live_edit`).
- **Run tools**: any geoprocessing tool inside ArcGIS Pro (`live_run_gp`).

**Layers in the Contents pane are not locked out.** The `pro_*` tools run outside ArcGIS Pro, so a layer of the open
map is locked for them (`ERROR 000464`, `ERROR 160706`). When that happens the tool is run inside ArcGIS Pro
automatically and its result says so. Without the add-in, the error explains what to do. One case stays locked even
inside Pro: a layer with unsaved edits cannot change its schema until you save or discard them.

## Layouts ready to print

Ask for a layout and you get one a cartographer could have made: the map fitted to the data at a round scale, a
legend with readable names, a locator map, a scale bar with whole numbers, sources and coordinate system in the
small print. `pro_layout` builds it inside the ArcGIS Pro session you have open (or in a project file), exports
PDF, PNG, JPG, SVG or TIFF, and returns a preview so the assistant can check its own work.

| `panel`: map beside a panel | `title_bar`: full-bleed map over a title band |
| --- | --- |
| ![A layout with the map on the left and a panel on the right: title, a short description, the legend, a locator map, a scale bar and the credits](docs/images/layout-panel.jpg) | ![A layout with the map over the whole page and a dark band at the bottom with the title; the legend and the scale bar are in white cards on the map](docs/images/layout-title-bar.jpg) |

*Built from sample data with one call each: `pro_layout(title="Land use in East Cairo, 2026", page="A3", ...)`.*

Four templates (`panel`, `title_bar`, `title_block` for engineering sheets, `minimal`), any page from A5 to A0 or
a 16:9 slide, light and dark themes, and Arabic titles. The proportions and type sizes come from Esri's own
layout templates and published cartographic guidance; see [Layouts](docs/TOOLS.md#layouts).

## Tools

75 tools in 14 groups, plus 21 built-in playbooks and 11 prompts. Related operations share one tool
with an `action` argument, so the assistant chooses between fewer, clearer tools.

| Toolset | Tools | Covers |
| --- | --- | --- |
| `core` | 15 | One-call project context, queries, fields, analysis, symbology, print layouts, export, any geoprocessing tool, pipelines and batches |
| `live` | 8 | The open ArcGIS Pro session: map, selection, layer display, edits, geoprocessing, layout export |
| `portal` | 22 | ArcGIS Online and Enterprise: content, publishing, sharing, hosted layers, web maps, apps, users and CSV onboarding, groups, roles, geocoding, analysis, administration |
| `schema` | 4 | Domains, subtypes and attribute rules |
| `validate` | 3 | Topology and geometry checks |
| `geoai` | 5 | Deep-learning inference and training, and training notebooks |
| `unet` | 5 | Utility Network authoring, topology, tracing and subnetworks |
| `authoring` | 3 | Python toolboxes (`.pyt`) and ModelBuilder models |
| `egdb` | 8 | Enterprise geodatabases on SQL Server, PostgreSQL and Oracle |
| `webapp` | 2 | Web app and dashboard generation, GitHub deployment |

Every tool is described in the [tool reference](docs/TOOLS.md). Each tool's schema is sent to the model with every
request, so keep only the groups you use:

```bat
set ARCGIS_SALAH_TOOLSETS=core,live,portal
```

That setting is 45 tools and about 14k tokens instead of 75 tools and about 26k. More in
[Performance](docs/PERFORMANCE.md).

## Safety

- **Confirmation first.** Anything irreversible, bulk, public, administrative or credit-spending returns a preview
  and waits for `confirm=true`. In the open session that covers deleting features, calculating a field, saving or
  discarding the edit session, and running a geoprocessing tool.
- **Read-only mode.** `ARCGIS_BRIDGE_READONLY=1` refuses every command that would change the open session.
- **An audit log** of every portal write, in `%LOCALAPPDATA%\arcgis_pro_salah_mcp\audit.jsonl`.
- **No secrets in the chat.** Tools take the *name* of an environment variable that holds a password or key.
  Enterprise geodatabase tools use your own license file; none ships with the code.
- **The bridge is local.** It listens on `127.0.0.1` only and has no token, so any program on your machine can call
  it while ArcGIS Pro is open. Requests from web pages are refused.

## Documentation

| Guide | What is in it |
| --- | --- |
| [Tool reference](docs/TOOLS.md) | Every toolset and tool, playbooks, resources and prompts, old tool names |
| [The Salah MCP ribbon](docs/RIBBON.md) | Each button and dialog, static and custom web apps, deploying to GitHub |
| [Configuration](docs/CONFIGURATION.md) | Sign-in to ArcGIS Online or Enterprise, every environment variable |
| [Performance](docs/PERFORMANCE.md) | Measured costs, batching, trimming the tool list |
| [Troubleshooting](docs/TROUBLESHOOTING.md) | Timeouts, locks, start-up errors, publishing and deployment |
| [GeoAI and deep learning](docs/GEOAI.md) | Detecting from text, similarity search, training, notebooks |
| [Utility Network](docs/UTILITY_NETWORK.md) | Building, enabling and tracing a utility network, step by step |
| [Enterprise geodatabases](docs/ENTERPRISE_GEODATABASE.md) | Creating, connecting, users and privileges, versioning, replication |
| [Development](docs/DEVELOPMENT.md) | Tests, building the add-in, repository layout |
| [Bridge protocol](docs/PROTOCOL.md) | The wire contract between the server and the add-in |

## Troubleshooting

| Problem | What to do |
| --- | --- |
| New tools are missing after an update | Quit the MCP client completely and open it again |
| The server does not start: `No module named 'httpx_sse'` | `"...\arcgispro-py3\python.exe" -m pip install --user httpx-sse` |
| `live_*` tools answer "bridge unreachable" | Open ArcGIS Pro with the add-in installed; **Ping** on the ribbon confirms it |
| `ERROR 000464` or `ERROR 160706` from a `pro_*` tool | The layer is open in ArcGIS Pro: run the add-in, or save or discard your unsaved edits |
| A long operation times out | Ask for it in the background (`pro_batch background=true`) and poll `pro_server action=job` |

The full list is in [Troubleshooting](docs/TROUBLESHOOTING.md).

## Development

```bat
set PYTHONPATH=src
python -m pytest tests\test_core.py
```

205 tests that need no ArcGIS install. The end-to-end tests run against a real ArcGIS Pro; see
[Development](docs/DEVELOPMENT.md).

## About

Built by **Ahmed Salah Muhammed** ([GitHub](https://github.com/Ahmed-salah-muhammed)). It is the ArcGIS Pro sibling
of [`qgis_salah_mcp`](https://github.com/Ahmed-salah-muhammed/qgis_salah_mcp): the same idea, an assistant that
operates a full GIS end to end, for Esri's stack instead of QGIS.

Released under the terms in [LICENSE](LICENSE).

ArcGIS, ArcGIS Pro and ArcPy are trademarks of Esri. This is an independent project and is not affiliated with Esri.
