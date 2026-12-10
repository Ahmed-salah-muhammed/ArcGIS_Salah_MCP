"""``pro_layout``: a print layout laid out the way a cartographer would, in one call.

Before this module the server could only EXPORT a layout that already existed, so an agent asked for "a
layout" wrote ad-hoc arcpy.mp code and the result looked like it. The design now lives in ``layout_plan``
(pure Python, unit-tested), ``layout_render`` draws it with arcpy.mp, and this module decides WHERE it is
drawn:

* the project is open in ArcGIS Pro (``aprx_path="CURRENT"``, or the path of the open project): the layout is
  built INSIDE that session through the bridge (``layout_live``), so it uses the map as it looks right now,
  appears in the project at once and opens in a layout view. Nothing is saved; the user saves.
* any other ``.aprx``: built with this server's own ArcPy on the arcpy thread and the project is saved.

Arguments are validated before anything is imported or sent, so a bad call fails in microseconds.
"""

from __future__ import annotations

import json
import os
import tempfile
import time
from typing import Any

from .._result import err, guard, ok
from . import layout_plan as plan

# options that describe the design (they go to layout_plan.clean_spec)
SPEC_OPTIONS = {
    "organization": "who publishes the map, printed beside the author",
    "date": "printed date; default is this month, '' leaves it out",
    "legend": "true | false | [layer names] to list only those layers",
    "legend_title": "heading of the legend, e.g. the unit of a graduated layer ('People per km²'); never 'Legend'",
    "theme": "light | dark",
    "accent": "'#RRGGBB' accent colour (one colour, e.g. the organisation's)",
    "font": "sans (Avenir Next, ships with ArcGIS Pro) | serif (Georgia) | a font family name",
    "units": "metric | imperial, for the scale bar",
    "panel": "auto | right | left | bottom (template 'panel' only)",
    "scale_bar": "auto (left out where it would mislead) | true | false | 'line' | 'bar'",
    "north_arrow": "auto | true | false | a north arrow style name, e.g. 'ArcGIS North 8'",
    "inset": "auto (locator map when there is room) | true | false",
    "frame": "true draws an outer frame line (template 'title_block')",
    "logo": "path of a logo image (png / jpg)",
    "project": "project name (title block)",
    "sheet": "sheet number, e.g. '1 of 4' (title block)",
    "language": "auto | en | ar: the words the layout itself writes (Arabic is chosen for an Arabic title)",
    "tidy_legend": "true rewrites ArcGIS Pro's default class labels '4430.000000 - 5790.000000' as "
                   "'4,430 – 5,790' (labels only); false keeps them",
}
# options that describe where and how it is built
BUILD_OPTIONS = {
    "extent": "'layers' (all the visible data; the default) | 'view' (the map view as it is in ArcGIS Pro) | "
              "a layer name | a bookmark name | [xmin, ymin, xmax, ymax] in map units",
    "scale": "a fixed scale denominator, e.g. 25000; default is the next round scale that shows the extent",
    "name": "name of the layout; default is the title",
    "overwrite": "true replaces the layout of the same name if pro_layout made it (use it when correcting a "
                 "layout you just made); a layout the user made is never replaced",
    "dpi": "export resolution; default 300 for pdf / svg / tif, 200 for png / jpg",
    "open_view": "false does not open the layout view in ArcGIS Pro",
}
EXPORT_TYPES = (".pdf", ".png", ".jpg", ".jpeg", ".svg", ".tif", ".tiff")


def _bad(message: str) -> plan.LayoutSpecError:
    return plan.LayoutSpecError(message)


def _split_options(options: dict | None) -> tuple[dict, dict]:
    if options is None:
        return {}, {}
    if not isinstance(options, dict):
        raise _bad("options must be an object, e.g. {\"theme\": \"dark\", \"legend\": [\"Parcels\"]}.")
    unknown = [k for k in options if k not in SPEC_OPTIONS and k not in BUILD_OPTIONS]
    if unknown:
        raise _bad(f"Unknown option(s): {', '.join(sorted(map(str, unknown)))}. Valid options: "
                   f"{', '.join(list(SPEC_OPTIONS) + list(BUILD_OPTIONS))}.")
    return ({k: v for k, v in options.items() if k in SPEC_OPTIONS},
            {k: v for k, v in options.items() if k in BUILD_OPTIONS})


def _check_build(build: dict, legend_labels: Any, export: Any) -> None:
    if legend_labels is not None and (not isinstance(legend_labels, dict) or
                                      not all(isinstance(k, str) and isinstance(v, str) for k, v in legend_labels.items())):
        raise _bad("legend_labels must map a layer name to the name to print, e.g. {\"roads_clip\": \"Roads\"}.")
    if export is not None:
        if not isinstance(export, str) or os.path.splitext(export)[1].lower() not in EXPORT_TYPES:
            raise _bad(f"export must be a file path ending in one of {', '.join(EXPORT_TYPES)}.")
        if not os.path.isabs(export):
            raise _bad("export must be a full path, e.g. C:\\maps\\land_use.pdf.")
    scale = build.get("scale")
    if scale is not None and (isinstance(scale, bool) or not isinstance(scale, (int, float)) or scale <= 0):
        raise _bad("scale must be a positive number: the denominator, e.g. 25000 for 1:25,000.")
    dpi = build.get("dpi")
    if dpi is not None and (isinstance(dpi, bool) or not isinstance(dpi, (int, float)) or not 30 <= dpi <= 1200):
        raise _bad("dpi must be between 30 and 1200.")
    extent = build.get("extent")
    if extent is not None and not isinstance(extent, str):
        if not (isinstance(extent, (list, tuple)) and len(extent) == 4 and
                all(isinstance(v, (int, float)) and not isinstance(v, bool) for v in extent)):
            raise _bad("extent must be 'layers', 'view', a layer name, a bookmark name or [xmin, ymin, xmax, ymax].")
        if extent[2] <= extent[0] or extent[3] <= extent[1]:
            raise _bad("extent [xmin, ymin, xmax, ymax] must have xmax > xmin and ymax > ymin.")


def _same_path(a: str | None, b: str | None) -> bool:
    if not a or not b:
        return False
    return os.path.normcase(os.path.abspath(a)) == os.path.normcase(os.path.abspath(b))


def _preview_path() -> str:
    folder = os.path.join(tempfile.gettempdir(), "arcgis_pro_salah_mcp")
    os.makedirs(folder, exist_ok=True)
    now = time.time()
    for name in os.listdir(folder):               # keep the folder small: previews older than a day go
        path = os.path.join(folder, name)
        try:
            if name.startswith("layout_preview_") and now - os.path.getmtime(path) > 86400:
                os.remove(path)
        except OSError:
            pass
    return os.path.join(folder, f"layout_preview_{int(now * 1000)}.jpg")


def _open_project() -> str | None:
    """Path of the project open in ArcGIS Pro; None when the bridge does not answer or no project is open.

    Raises when ArcGIS Pro answers but is busy: building a layout then would only wait and time out.
    """
    from .register import bridge_listening

    if not bridge_listening():
        return None
    from ..live import client

    reply = client.post("ping")
    data = (reply.get("data") or {}) if reply.get("ok") else {}
    if data.get("busy"):
        raise ProBusy("ArcGIS Pro is busy (a long operation, or a dialog waiting for an answer). "
                      "Finish it in ArcGIS Pro, then ask for the layout again.")
    return data.get("project_path") or None


class ProBusy(RuntimeError):
    code = "pro_busy"


def _build_live(payload: dict) -> dict:
    """Build inside the open ArcGIS Pro session (see ``layout_live``)."""
    from ..live import client, policy

    blocked = policy.check("run_gp", confirm=True)     # read-only mode still refuses: this changes the project
    if blocked:
        return blocked
    folder = tempfile.mkdtemp(prefix="salah_layout_")
    request, result = os.path.join(folder, "request.json"), os.path.join(folder, "result.json")
    with open(request, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, ensure_ascii=True)
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    code = (
        "def run():\n"
        "    import sys, importlib\n"
        "    try:\n"
        "        import arcgis_pro_salah_mcp.pro.layout_live as live\n"
        "    except ImportError:\n"
        f"        sys.path.append({root!r})\n"
        "        import arcgis_pro_salah_mcp.pro.layout_live as live\n"
        "    import arcgis_pro_salah_mcp.pro.layout_plan as plan\n"
        "    import arcgis_pro_salah_mcp.pro.layout_render as render\n"
        "    for module in (plan, render, live):\n"
        "        importlib.reload(module)\n"
        f"    return live.run({request!r})\n"
    )
    reply = client.post("run_gp", {"tool": "management.CalculateValue", "args": ["run()", code, "String"],
                                   "kwargs": {}}, timeout=600)
    try:
        if os.path.isfile(result):
            with open(result, encoding="utf-8") as fh:
                out = json.load(fh)
            if out.get("ok"):
                return ok(out.get("data"))
            return err(str(out.get("error") or "The layout could not be built."), code=out.get("code") or "layout_failed",
                       trace=out.get("trace"))
        if not reply.get("ok"):
            return err(f"ArcGIS Pro could not run the layout builder: {reply.get('error')}", code="layout_failed",
                       hint="If ArcGIS Pro is showing a dialog, answer it and run this again.")
        return err("ArcGIS Pro ran the layout builder but it left no result.", code="layout_failed",
                   bridge=reply.get("data"))
    finally:
        for path in (request, result):
            try:
                os.remove(path)
            except OSError:
                pass
        try:
            os.rmdir(folder)
        except OSError:
            pass


def _build_headless(aprx_path: str, payload: dict) -> dict:
    """Build in an ``.aprx`` that is not open in ArcGIS Pro, with this server's own ArcPy, and save it."""
    import gc

    import arcpy  # type: ignore

    from . import layout_render

    if not os.path.isfile(aprx_path):
        return err(f"Project not found: {aprx_path}", code="not_found")
    # ArcPy keeps an .aprx locked for as long as ANY object of an earlier ArcGISProject on it is alive, and
    # this process is long-lived: whatever an earlier call left uncollected would make save() fail here.
    gc.collect()
    aprx = arcpy.mp.ArcGISProject(aprx_path)
    try:
        data = layout_render.run(arcpy, aprx, payload, live=False)
        try:
            try:
                aprx.save()
            except OSError:
                gc.collect()                      # an earlier handle on the same file: free it and try once more
                aprx.save()
            data["saved"] = True
        except Exception as exc:  # noqa: BLE001 - a project open elsewhere, or a read-only file
            data["saved"] = False
            data["save_error"] = (f"{type(exc).__name__}: {exc}. The layout was exported but is not in the "
                                  "project: the .aprx is read-only, open in ArcGIS Pro, or still held by another call.")
        return ok(data)
    finally:
        del aprx
        gc.collect()


@guard
def layout_options() -> dict:
    """What ``create_layout`` accepts: templates, page sizes and every option."""
    return ok({
        "templates": plan.TEMPLATE_HELP,
        "pages": list(plan.PAGES) + ["WIDTHxHEIGHT in mm, e.g. 300x200"],
        "orientation": ["auto (from the shape of the data)", "landscape", "portrait"],
        "options": {**SPEC_OPTIONS, **BUILD_OPTIONS},
        "export": list(EXPORT_TYPES),
        "title": "Say what, where and when: 'Population density in East Cairo, 2026'. Not 'Map of ...', "
                 "ten words at most; detail goes in subtitle.",
        "playbook": "pro_server(action='guide', topic='layouts')",
    })


@guard
def create_layout(aprx_path: str = "CURRENT", title: str | None = None, template: str = "panel", page: str = "A4",
                  orientation: str = "auto", map_name: str | None = None, subtitle: str | None = None,
                  description: str | None = None, sources: str | None = None, author: str | None = None,
                  legend_labels: dict | None = None, export: str | None = None, options: dict | None = None,
                  preview: bool = True) -> dict:
    """Create a print layout from a map of a project. See the module docstring for where it is built."""
    spec_options, build = _split_options(options)
    spec_in = dict(spec_options, template=template, page=page, orientation=orientation, title=title,
                   subtitle=subtitle, description=description, sources=sources, author=author)
    plan.clean_spec(spec_in)                         # raises with a plain message; nothing is imported yet
    _check_build(build, legend_labels, export)
    if not aprx_path or not isinstance(aprx_path, str):
        raise _bad("aprx_path must be 'CURRENT' (the project open in ArcGIS Pro) or the path of an .aprx.")

    payload = {"spec": spec_in, "map_name": map_name, "extent": build.get("extent", "auto"),
               "scale": build.get("scale"), "name": build.get("name"), "overwrite": bool(build.get("overwrite", False)),
               "legend_labels": legend_labels or {}, "export": export, "dpi": build.get("dpi"),
               "preview": _preview_path() if preview else None, "open_view": bool(build.get("open_view", True))}

    current = aprx_path.strip().upper() == "CURRENT"
    open_project = _open_project()
    if current and not open_project:
        return err("'CURRENT' is the project open in ArcGIS Pro, but no project could be reached there.",
                   code="no_open_project",
                   hint="Open a project in ArcGIS Pro with the Salah MCP add-in running (the layout is then built in "
                        "the session you are looking at), or pass the path of an .aprx that is not open in ArcGIS Pro.")
    if current or _same_path(open_project, aprx_path):
        result = _build_live(payload)
        if result.get("ok"):
            result["data"]["where"] = "the open ArcGIS Pro session (not saved: save the project to keep it)"
        return result

    from .. import arcpy_thread

    result = arcpy_thread.run(_build_headless, aprx_path, payload)
    if result.get("ok"):
        result["data"]["where"] = aprx_path
    return result
