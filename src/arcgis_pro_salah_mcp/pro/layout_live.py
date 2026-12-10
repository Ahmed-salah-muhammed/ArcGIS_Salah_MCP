"""Entry point that runs INSIDE the open ArcGIS Pro session.

``pro.layout`` cannot reach the open project from its own ArcPy (ArcPy outside Pro cannot attach to a running
session), so it writes a request file and asks the bridge to run the built-in geoprocessing tool
``management.CalculateValue`` with a code block that calls ``run`` below. A built-in tool is used because a
Python toolbox would make Pro ask the user to trust the code source the first time. Inside Pro,
``ArcGISProject("CURRENT")`` is the open project, so the layout appears in it at once.

Nothing is imported here but the standard library, arcpy and the two layout modules.
"""

from __future__ import annotations

import json
import os
import traceback


def run(request_path: str) -> str:
    """Build the layout described by the JSON file and write the result next to it. Returns 'ok' or 'error'."""
    result_path = os.path.join(os.path.dirname(request_path), "result.json")
    try:
        with open(request_path, encoding="utf-8") as fh:
            payload = json.load(fh)
        import arcpy  # the application's own ArcPy

        from . import layout_render

        aprx = arcpy.mp.ArcGISProject("CURRENT")
        if payload.get("profile"):                    # where the time goes inside the application
            import cProfile
            import io
            import pstats

            profiler = cProfile.Profile()
            data = profiler.runcall(layout_render.run, arcpy, aprx, payload, True)
            text = io.StringIO()
            pstats.Stats(profiler, stream=text).sort_stats("cumulative").print_stats(45)
            data["profile"] = text.getvalue()[-6000:]
        else:
            data = layout_render.run(arcpy, aprx, payload, live=True)
        out = {"ok": True, "data": data}
    except Exception as exc:  # noqa: BLE001 - everything goes back to the caller as a result
        out = {"ok": False, "error": f"{type(exc).__name__}: {exc}", "code": getattr(exc, "code", None) or "layout_failed",
               "trace": traceback.format_exc()[-1500:]}
    with open(result_path, "w", encoding="utf-8") as fh:
        json.dump(out, fh, ensure_ascii=True, default=str)
    return "ok" if out["ok"] else "error"
