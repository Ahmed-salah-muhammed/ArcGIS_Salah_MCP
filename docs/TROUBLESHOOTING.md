# Troubleshooting

[← Back to the README](../README.md)

## Installing and the ribbon

- **"No module named 'arcgis_pro_salah_mcp'"** when a ribbon button runs → install
  the package into `arcgispro-py3` ([Quick start, step 1](../README.md#1-install-the-server)).
- **Ribbon button shows old behavior / Add-In Manager shows the wrong version** →
  close Pro, install the `.esriAddinX` again, confirm the version in **Project ▸ Add-In
  Manager** (or ask for `live_ping`, which returns `addin_version`). Pro reads it from `…\Documents\ArcGIS\AddIns\ArcGISPro\{guid}\`.
- **The add-in does not load** → add-in 0.1.8 needs ArcGIS Pro 3.6 or later; the releases before 0.1.8 need 3.8.
  ArcGIS Pro leaves an add-in off the ribbon when it is older than the add-in's `desktopVersion`.
- **`ModuleNotFoundError` for `mcp.server.fastmcp`** → `mcp` 2 removed FastMCP. Reinstall the server
  (`pip install -e .`), which now pins `mcp<2`, or run `pip install "mcp>=1.28,<2"` in `arcgispro-py3`.
- **The Start/Stop button says the bridge is stopped** → its tooltip says why. Usually a second ArcGIS Pro
  window: only one can hold port 2026, so the second has no bridge. Close the other one or set
  `ARCGIS_BRIDGE_PORT` (for ArcGIS Pro and for the MCP server).
- **Publish: "A layer named … is already in your content"** → nothing was replaced. Tick **Replace items of the
  same name that I already own** to replace it, or rename the layer. Tile and vector tile layers cannot be
  overwritten in place, so with the box ticked the old hosted layer is deleted and published again; caching
  finishes on the portal after the item appears.
- **Deploy: "this is not a generated web app"** → the repository is public, so only a folder with `index.html`
  and `config.js` is pushed. Choose the folder Create Web App or Create Dashboard wrote.
- **Deploy: HTTP 403 "Resource not accessible by personal access token"** → token
  permissions; see [Deploy to GitHub](RIBBON.md#deploy-to-github) and run
  `demos/check_github_token.py --try-create`.

## Timeouts, locks and start-up errors

These came out of a real session (an agent driving the server from Claude Desktop) and are now handled:

| Symptom | Cause (measured) | What to do now |
| --- | --- | --- |
| A call ran past about a minute, came back as a timeout, and the calls after it hung | The MCP client stops waiting after roughly a minute, while the server ran every tool **on its event loop**, so one long call froze it | Tools no longer block the server: `pro_server action=status` answers instantly and says what is running. For long work (creating a geodatabase, maintenance, replicas, many versions, exports) use **`pro_batch background=true`** (or `pro_pipeline background=true`) and poll **`pro_server action=job`**. The first ArcPy call after the server starts waits for the ~25 s arcpy import (measured ~47 s with a PostgreSQL connection). |
| `arcpy.ListVersions` → `ERROR 87395`, `ArcSDESQLExecute` → `ERROR 87413`, while the connection itself works | With **PostgreSQL**, ArcPy only works on the thread that imported it; the server imported it on a warm-up thread and ran tools on another (SQL Server was unaffected) | Every ArcPy tool now runs on one dedicated thread that also does the import - the Python counterpart of Pro's Main CIM Thread. |
| `ArcGISProject("CURRENT")` fails | The server's Python runs outside ArcGIS Pro | `"CURRENT"` is now resolved to the project open in Pro through the live bridge (`pro_execute_code` and every tool that takes a project path). Edits saved to it from outside are overwritten when Pro saves - change the open session with `live_*` tools. |
| `live_run_gp` → `NullReferenceException` for every tool | The add-in's call bound to the `ExecuteToolAsync` overload that takes a progressor, with a null progressor | Fixed in add-in **0.1.7** (verified live on Pro 3.8.1); each attempt is reported in `steps` and bridge errors include the failing stack frame (`where`). |
| `ERROR 000464: Cannot get exclusive schema lock` / `ERROR 160706: Cannot acquire a lock` from a `pro_*` tool | The dataset is a layer in the open ArcGIS Pro map, and `pro_*` tools run outside Pro | With add-in 0.1.7 running the tool is run inside Pro automatically (`ran_in` in the result). Otherwise the error has code `locked`: open Pro with the add-in, or remove the layer from the map. Unsaved edits on the layer: save or discard them first. |
| The server does not start: `ModuleNotFoundError: No module named 'httpx_sse'` | `mcp` was installed or upgraded in the user site-packages that `arcgispro-py3` shares, without its dependency | `"...\arcgispro-py3\python.exe" -m pip install --user httpx-sse` (`pip check` lists what else is missing). |
| A layout looks plain or the legend shows names like `roads_clip` | The layout tool lays the page out; the wording is yours | Read the `notes` in the answer of `pro_layout`: give a title that says what, where and when, `legend_labels` for readable names, `sources`, and call again with `options.overwrite=true`. |
| `pro_layout` is slow inside ArcGIS Pro | Every change is passed to the application; the first layout of a session also starts Pro's Python | 8-20 s is normal on an idle machine. A loaded machine (100 % CPU) took 130 s for the same layout: close what you do not need, or build in a project that is not open (`aprx_path` of a saved copy). |
| New tools are missing after an update | The MCP client keeps the server process it started; `pip install -e` only takes effect in a new process | Fully quit and reopen the MCP client (Claude Desktop: quit from the tray). |
