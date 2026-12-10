# Performance

[← Back to the README](../README.md)

Measured on a real ArcGIS Pro install (3.7, the later rows on 3.8.1):

| Operation | Cost |
| --- | --- |
| `import arcpy` | **25.1 s**, once per process — done in the background at start-up |
| `import arcgis` (ArcGIS API for Python) | 17 s after arcpy, 33-60 s cold — background too, when a portal toolset is on |
| Sign-in through Pro (`GIS("pro")`) | **1.0 s** |
| Portal search | 0.2-0.6 s |
| Index of the installed arcgis library | 13 s, once per arcgis version (was 256 s before `arcgis.learn` / `arcgis.map.dataclasses` were skipped); then a disk cache, **0.1 s** |
| `Describe` + `ListFields` + `GetCount` | ~430 ms; cached repeat **1 ms** |
| `pro_context` over an 11-layer geodatabase | 5.4 s cold, 1.2 s warm |
| Server start over stdio until `initialize` is answered | 5.4 s on an idle machine |
| `tools/list` / `pro_server action=status` | 40 ms / 12 ms |
| A `live_*` call while ArcGIS Pro is closed | 0.28 s (the port is probed first; it was 2.1 s) |
| A print layout with `pro_layout` | 2-17 s in an `.aprx`; 8-20 s inside the open ArcGIS Pro session with preview and PDF (the first one in a session waits for Pro's Python to start). A busy machine multiplies this: the same layout took 130 s at 100 % CPU |
| Tool schema, every request | 75 tools ≈ 25.6k tokens (chars/4) |

The biggest cost is the **round trip** — every tool call is a full model inference. So: `pro_context` reads a
whole project in one call, `pro_pipeline` chains GP tools, and **`pro_batch`** runs several tools of any layer in
one call (in parallel when they are independent). Long work goes `background=true` and is polled with
`pro_server(action="job")`, so nothing hits the client's ~1 minute tool timeout. `pro_server(action="status")`
always answers instantly.

**Trim the tool list** when you don't need everything:

```bat
set ARCGIS_SALAH_TOOLSETS=core,portal
```

| Setting | Tools | Tokens (chars/4) |
| --- | --- | --- |
| unset (everything) | 75 | ~25.6k |
| `core` | 15 | ~3.7k |
| `core,live` | 23 | ~5.7k |
| `core,portal_base` | 25 | ~6.9k |
| `core,portal` | 37 | ~12.1k |
| `core,live,portal` | 45 | ~14.0k |
| `core,geoai` | 20 | ~6.3k |
| `core,egdb` | 23 | ~7.7k |

Groups: `core` (always kept), `geoai`, `unet`, `schema`, `validate`, `authoring`, `egdb`, `live`, `portal` (=
`portal_base` + `portal_data` + `portal_maps` + `portal_admin` + `portal_analysis`), `webapp`.
`pro_server action=toolsets` shows what is active.
