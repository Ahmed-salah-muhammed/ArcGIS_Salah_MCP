# Development

[← Back to the README](../README.md)

## Tests

The core tests run without any ArcGIS install:

```bash
PYTHONPATH=src python -m pytest tests/test_core.py
```

205 tests covering the result envelope/guard behaviour, graceful ArcPy- and
bridge-absent degradation, the metadata inference, the schema cache, pipeline
placeholder substitution, the `.pyt` and `.atbx` generators, toolset gating, the
argument validation that deliberately runs *before* any backend import, `pro_batch`
(references, parallel, background), and the portal layer against fake GIS objects:
every CSV-onboarding rule, secrets/audit/credit rails, the `portal_python` read-mode
guard, the REST host allowlist, layer edit rules and renderers, the knowledge index,
resources and prompts; and the print layouts: every template on five page sizes in both
orientations drawn on a recording canvas (nothing off the page, nothing overlapping, nothing
under 6 pt), the scale bar numbers, the legend rules and the review notes. They also pass
with `arcgis` and `arcpy` blocked from import.

The end-to-end tests need a real ArcGIS Pro install and run with its own interpreter (without ArcPy they are skipped):

```bat
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" -m pytest tests/test_full_e2e.py -q
```

They start the server over real stdio, run the `pro_*` operations with real ArcPy on a throwaway geodatabase,
check the lock a second process holds, and build a layout in a throwaway project with each template (exported
to PDF, then replaced, with one layout left). With ArcGIS Pro open, the add-in running and `ARCGIS_E2E_LIVE=1` set, they
also exercise the live commands: they add a temporary layer to the open map, edit it and remove it again, and are
skipped when the session has unsaved edits.

## Building the add-in

Most users install the add-in from the [latest release](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases/latest).
To build it yourself you need the .NET SDK (8 or later) and an ArcGIS Pro 3.x install, whose build targets zip
the `.esriAddinX`. The Pro API comes from Esri's NuGet package `Esri.ArcGISPro.Extensions30` **3.6** (restored
from nuget.org), not from the Pro you have installed, so every machine builds the same add-in: it targets .NET 8
and ArcGIS Pro 3.6, and loads in 3.6 and every later 3.x release (an add-in never loads in a release older than
the one it was built for).

```bat
dotnet build SalahAIBridge\SalahAIBridge.csproj -c Release
```

The result is `SalahAIBridge\bin\Release\net8.0-windows\SalahAIBridge.esriAddinX`. The build then calls ArcGIS
Pro's `RegisterAddIn.exe` on it; add `-p:ArcGISFolder=none` to skip that. Close ArcGIS Pro, double-click the file
to install it, and reopen Pro. Bump `version` in `SalahAIBridge/Config.daml` and `AddinVersion` in
`BridgeServer.cs` together whenever the add-in changes; `live_ping` reports the version that is loaded. To raise
the minimum ArcGIS Pro version, change the package version and the target framework in `SalahAIBridge.csproj` and
`desktopVersion` in `Config.daml` together.

After changing any tool, regenerate `llms.txt` and `llms-full.txt`:

```bat
"C:\Program Files\ArcGIS\Pro\bin\Python\envs\arcgispro-py3\python.exe" scripts\build_llms.py
```

## Regenerating the ribbon icons

The icons are rasterized from the official Calcite/Octicons SVGs by
`SalahAIBridge/Images/make_icons.py` (dev-only; needs `matplotlib`,
`svgpath2mpl`, `Pillow`):

```bat
pip install matplotlib svgpath2mpl pillow
python SalahAIBridge\Images\make_icons.py
```

## Repository layout

```
src/arcgis_pro_salah_mcp/
  server.py          FastMCP server — every pro_/live_/portal_/webapp_ tool, the resources
                     and the prompts; pro_batch; toolset gating; thread routing
  bootstrap.py       self-healing arcgispro-py3 discovery, arcpy + arcgis warm-ups
  arcpy_thread.py    the one thread that imports and runs ArcPy
  stdio_guard.py     keeps library print() output off the MCP stdio channel
  config.py          env-driven config (portal URL, profile, JS SDK version, bridge port)
  _result.py         {"ok": ...} envelope + guard decorator
  guides/            the playbooks (pro_server action=guide, and arcgis://guide/<topic>)
  pro/               Layer 1  — ArcPy ops, one-call context, cache, pipeline/jobs,
                     schema (domains/subtypes/rules), validate (topology),
                     geoai, unet, toolbox (.pyt), modelbuilder (.atbx), egdb,
                     locks (a dataset locked by the open Pro is edited inside Pro)
  live/              Layer 1b — client/ops/policy for the live .NET bridge
  portal/            Layer 2  — ArcGIS API for Python: connections (Pro sign-in),
                     content, access (users/groups/roles/CSV onboarding), layers,
                     maps, apps, analysis, admin, knowledge (installed-API index),
                     pyexec + rest (escape hatches), safety (confirm/audit/secrets),
                     serialize, _imports (one lock for every arcgis import)
  webapp/            Layer 3  — generator.py (web app), dashboard.py (dashboard),
                     github.py (deploy), templates/ (index.html, app.js,
                     dashboard.html, dashboard.js)
SalahAIBridge/      the ArcGIS Pro .NET add-in (live bridge + Salah MCP ribbon)
tests/               test_core.py (backend-free), test_full_e2e.py (real ArcGIS Pro)
demos/               setup_sample.py (build a sample.gdb), check_github_token.py
scripts/             build_llms.py (regenerates llms.txt and llms-full.txt)
docs/                the guides linked from the README, PROTOCOL.md (the bridge's wire
                     contract), ARCHITECTURE.md (the original design)
```
