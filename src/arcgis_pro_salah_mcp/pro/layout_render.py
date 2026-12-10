"""Draw a layout with arcpy.mp. The design lives in ``layout_plan``; this module is the canvas it draws on.

It runs in two places with the same code: in this server's own ArcPy on an ``.aprx`` file, and INSIDE the open
ArcGIS Pro session (``ArcGISProject("CURRENT")``) when ``pro.layout`` sends it there through the bridge. So it
imports nothing but the standard library, ``arcpy`` (passed in) and ``layout_plan``.

Facts this code depends on, all measured on ArcGIS Pro 3.8.1 (arcpy 3.8.1):
- point text reports ``elementWidth`` / ``elementHeight`` at once, and for dynamic text (``<dyn .../>``) the
  measured width is that of the RESOLVED text, so text can be wrapped and stacked by measuring it;
- a new point text is anchored bottom-left, a legend top-left, a north arrow at its centre;
- geometry objects inside the CIM are plain dicts (``frame``, ``units``, ``shape``), colours are CIM objects;
- the service-layer credits of a basemap are drawn by Pro in the map frame unless a text element holds the
  dynamic ``serviceLayerCredits`` tag, and their length is not known beforehand, so they go in paragraph text;
- class labels set through ``lyr.symbology`` came back as the defaults; through the layer's CIM they stay.

Speed inside the application is a design constraint. A profile of one layout built inside Pro (42 s) showed
where the time goes there, where every change is marshalled to the application: ``createMap`` for a locator
map 13.6 s, each ``setDefinition`` 0.7 s, each ``setAnchor`` 0.45 s, each property set 65 ms (the same calls
take milliseconds outside Pro). So:
- the locator map is a second frame on the SAME map with its data layers switched off by the frame's layer
  visibility overrides (no new map in the project);
- colours, line weights, the final box of a card, the position of left-aligned text, map frame borders and
  the whole locator frame are collected and written with ONE ``layout.setDefinition`` at the end (``finish``);
- anchors of map surrounds are set in the CIM edit they need anyway, never with ``setAnchor``;
- when a floating card would hide data the camera is moved once (``refit``); nothing is drawn twice.
"""

from __future__ import annotations

import math
import os
import re

from . import layout_plan as plan

MM_PER_PT = 0.3527777778
_TAG = re.compile(r"<dyn\b[^>]*/>")
# A hidden text element that says pro_layout made a layout: overwrite replaces only such a layout, never one the
# user made by hand that happens to have the same name (it used to replace whatever carried the title).
MARK = "Salah MCP layout"


def markup_safe(text):
    """Text that holds a dynamic-text tag is read by ArcGIS Pro as markup, so a bare '&' or '<' around the tag
    (sources="Esri & OpenStreetMap") made it print the raw ``<dyn .../>`` instead of its value. Escape what is
    outside the tags; text without a tag is left exactly as it is."""
    if not text or not _TAG.search(text):
        return text
    out, pos = [], 0
    for m in _TAG.finditer(text):
        out.append(_escape(text[pos:m.start()]))
        out.append(m.group())
        pos = m.end()
    out.append(_escape(text[pos:]))
    return "".join(out)


def _escape(part):
    return part.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def _made_here(layout) -> bool:
    """True when pro_layout made ``layout`` (it carries the hidden ``MARK`` element)."""
    try:
        return any(e.name == MARK for e in layout.listElements("TEXT_ELEMENT", MARK))
    except Exception:  # noqa: BLE001 - a layout that cannot be read is not replaced
        return False
_ANCHORS = {"tl": "TOP_LEFT_CORNER", "tc": "TOP_MID_POINT", "tr": "TOP_RIGHT_CORNER",
            "ml": "LEFT_MID_POINT", "mc": "CENTER_POINT", "mr": "RIGHT_MID_POINT",
            "bl": "BOTTOM_LEFT_CORNER", "bc": "BOTTOM_MID_POINT", "br": "BOTTOM_RIGHT_CORNER"}
_CIM_ANCHORS = {"tl": "TopLeftCorner", "tc": "TopMidPoint", "tr": "TopRightCorner",
                "ml": "LeftMidPoint", "mc": "CenterPoint", "mr": "RightMidPoint",
                "bl": "BottomLeftCorner", "bc": "BottomMidPoint", "br": "BottomRightCorner"}
_HALIGN = {"left": "Left", "center": "Center", "right": "Right"}


def _box_from_anchor(x, y, w, h, anchor):
    left = x if anchor[1] == "l" else (x - w if anchor[1] == "r" else x - w / 2)
    bottom = y if anchor[0] == "b" else (y - h if anchor[0] == "t" else y - h / 2)
    return left, bottom, w, h


class ArcpyCanvas:
    """The canvas ``layout_plan`` draws on, backed by an arcpy.mp layout."""

    def __init__(self, arcpy, aprx, layout, map_, extent="auto", scale=None, live=False):
        self.arcpy, self.aprx, self.layout, self.map = arcpy, aprx, layout, map_
        self.extent, self.scale, self.live = extent, scale, live
        self.main = None
        self.main_name = "Map Frame"
        self.main_box = None
        self.fit_box = None                   # the data extent the main frame was fitted to
        self.true_scale = 1.0
        self.covers: list[tuple] = []         # page rectangles of the cards floating on the main frame
        self.facts: dict = {"legend_layers": [], "legend_items": 0}
        self._styles: dict = {}
        self._pending: dict[str, list] = {}   # element name -> CIM edits written by finish()
        self._names: set[str] = set()
        self._layers = None
        self._renderers: dict = {}

    # ------------------------------------------------------------------ small helpers
    def _pt(self, x, y):
        return self.arcpy.Point(x, y)

    def _poly(self, box):
        x, y, w, h = box
        a = self.arcpy
        return a.Polygon(a.Array([a.Point(x, y), a.Point(x, y + h), a.Point(x + w, y + h), a.Point(x + w, y),
                                  a.Point(x, y)]))

    def _new(self, cls):
        return self.arcpy.cim.CreateCIMObjectFromClassName(cls, "V3")

    def _color(self, rgba):
        c = self._new("CIMRGBColor")
        c.values = [float(rgba[0]), float(rgba[1]), float(rgba[2]), float(rgba[3] if len(rgba) > 3 else 100)]
        return c

    def _stroke(self, rgba, width):
        s = self._new("CIMSolidStroke")
        s.enable, s.color, s.width = True, self._color(rgba), float(width)
        s.capStyle, s.joinStyle, s.miterLimit = "Butt", "Miter", 10
        return s

    def _fill(self, rgba):
        f = self._new("CIMSolidFill")
        f.enable, f.color = True, self._color(rgba)
        return f

    def _unique(self, name, default="Element"):
        base = name or default
        out, i = base, 2
        while out in self._names:
            out, i = f"{base} {i}", i + 1
        self._names.add(out)
        return out

    def _defer(self, name, edit):
        self._pending.setdefault(name, []).append(edit)

    def _style_item(self, style_class, name):
        key = (style_class, name)
        if key not in self._styles:
            found = []
            try:
                found = self.aprx.listStyleItems("ArcGIS 2D", style_class, name)
            except Exception:  # noqa: BLE001 - a missing style only means the default look
                found = []
            exact = [i for i in found if i.name == name]
            self._styles[key] = (exact or found or [None])[0]
        return self._styles[key]

    def _style_text(self, ref, font, size, color):
        """Set family / style / size / colour on a CIMSymbolReference that holds a CIMTextSymbol."""
        ts = getattr(ref, "symbol", None)
        if ts is None:
            return
        ts.fontFamilyName, ts.fontStyleName = font[0], font[1]
        ts.height = float(size)
        poly = getattr(ts, "symbol", None)
        if poly is not None:
            poly.symbolLayers = [self._fill(color)]

    def dyn(self, kind):
        if kind == "crs":
            return f'<dyn type="mapFrame" name="{self.main_name}" property="sr" srProperty="name"/>'
        if kind == "scale":
            return f'<dyn type="mapFrame" name="{self.main_name}" property="scale" preStr="1:"/>'
        if kind == "credits":
            return '<dyn type="layout" property="serviceLayerCredits"/>'
        raise ValueError(kind)

    def mark(self):
        """Leave the hidden ``MARK`` element on the layout (off the page, not drawn, not exported)."""
        try:
            family, style = plan.FONTS["sans"]["regular"]
            el = self.aprx.createTextElement(self.layout, self._pt(-60.0, -60.0), "POINT", "pro_layout", 4.0,
                                             family, style, None, MARK)
            el.visible = False
        except Exception:  # noqa: BLE001 - without the mark the layout is only never replaced by overwrite
            pass

    def finish(self):
        """Write every collected CIM edit with one ``setDefinition`` of the layout."""
        if not self._pending:
            return
        cim = self.layout.getDefinition("V3")
        # A loop, not a recursive inner function: a function that refers to itself is a reference cycle, and
        # that cycle kept this canvas - and through it the open project - alive after the call. The NEXT
        # layout built in the same process then could not save the .aprx (OSError; found by the e2e test).
        stack = list(cim.elements or [])
        while stack:
            element = stack.pop()
            for edit in self._pending.get(element.name, ()):
                edit(element)
            stack.extend(getattr(element, "elements", None) or [])
        self.layout.setDefinition(cim)
        self._pending.clear()

    # ------------------------------------------------------------------ graphics
    def rect(self, box, fill=None, stroke=None, width=0.5, name=None):
        """A rectangle. The handle it returns can be given a new box with ``move`` at no cost."""
        name = self._unique(name, "Rectangle")
        self.aprx.createGraphicElement(self.layout, self._poly(box), None, name, False)
        handle = {"name": name, "box": tuple(box)}

        def edit(element):
            layers = []
            if stroke:
                layers.append(self._stroke(stroke, width))
            if fill:
                layers.append(self._fill(fill))
            element.graphic.symbol.symbol.symbolLayers = layers
            x, y, w, h = handle["box"]
            shape = dict(element.graphic.polygon or {})
            shape["rings"] = [[[x, y], [x, y + h], [x + w, y + h], [x + w, y], [x, y]]]
            shape.pop("curveRings", None)
            element.graphic.polygon = shape

        self._defer(name, edit)
        return handle

    def line(self, p1, p2, stroke, width=0.5, name=None):
        name = self._unique(name, "Line")
        a = self.arcpy
        self.aprx.createGraphicElement(self.layout, a.Polyline(a.Array([a.Point(*p1), a.Point(*p2)])), None, name, False)

        def edit(element):
            element.graphic.symbol.symbol.symbolLayers = [self._stroke(stroke, width)]

        self._defer(name, edit)
        return {"name": name}

    def move(self, handle, box):
        handle["box"] = tuple(box)

    def cover(self, box):
        """Declare that ``box`` (a card) lies over the main map frame, so the data is kept clear of it."""
        self.covers.append(tuple(box))

    def picture(self, box, path, anchor="bl", name=None):
        """A picture scaled to fit inside ``box`` with its proportions kept. Returns (element, width, height)."""
        if not path or not os.path.isfile(path):
            self.facts["logo_missing"] = path
            return None, 0.0, 0.0
        x, y, w, h = box
        name = self._unique(name, "Picture")
        el = self.aprx.createPictureElement(self.layout, self._pt(x, y), path, name, True)
        ratio = min(w / max(el.elementWidth, 0.01), h / max(el.elementHeight, 0.01))
        el.elementWidth = el.elementWidth * ratio
        px = x if anchor[1] == "l" else (x + w if anchor[1] == "r" else x + w / 2)
        py = y if anchor[0] == "b" else (y + h if anchor[0] == "t" else y + h / 2)
        el.setAnchor(_ANCHORS[anchor])
        el.elementPositionX, el.elementPositionY = px, py
        return el, el.elementWidth, el.elementHeight

    # ------------------------------------------------------------------ text
    def _wrap(self, el, text, max_width):
        """Break ``text`` into lines no wider than ``max_width`` mm by measuring it on the element."""
        out = []
        for par in text.split("\n"):
            if not par.strip():
                out.append("")
                continue
            el.text = par
            full = el.elementWidth
            if full <= max_width + 0.05:
                out.append(par)
                continue
            tags = _TAG.findall(par)
            tag_w = []
            for tag in tags:
                el.text = tag
                tag_w.append(el.elementWidth)
            marked = par
            for i, tag in enumerate(tags):
                marked = marked.replace(tag, f"\x00{i}\x00", 1)
            words = marked.split(" ")
            plain = sum(len(w) for w in words if "\x00" not in w) + max(len(words) - 1, 0)
            cw = max((full - sum(tag_w)) / max(plain, 1), 0.01)

            def width_of(word):
                if "\x00" in word:
                    idx = int(word.split("\x00")[1])
                    rest = len(word) - len(f"\x00{idx}\x00")
                    return tag_w[idx] + rest * cw
                return len(word) * cw

            def restore(word):
                for i, tag in enumerate(tags):
                    word = word.replace(f"\x00{i}\x00", tag)
                return word

            factor, lines = 0.98, [par]
            for _ in range(6):
                budget = max_width * factor
                lines, cur, cur_w = [], [], 0.0
                for word in words:
                    w = width_of(word)
                    add = w + (cw if cur else 0.0)
                    if cur and cur_w + add > budget:
                        lines.append(" ".join(cur))
                        cur, cur_w = [word], w
                    else:
                        cur.append(word)
                        cur_w += add
                if cur:
                    lines.append(" ".join(cur))
                lines = [restore(line) for line in lines]
                el.text = "\n".join(lines)
                measured = el.elementWidth
                if measured <= max_width + 0.15 or all(" " not in line for line in lines):
                    break
                factor *= max(max_width / measured, 0.7) * 0.985
            out.extend(lines)
        return "\n".join(out)

    def text(self, x, y, text, size, family, style, color, anchor="tl", align="left", max_width=None,
             max_lines=None, min_size=None, name=None, upper=False, tracking=0, leading=None):
        """Point text, wrapped to ``max_width`` and shrunk towards ``min_size`` to keep within ``max_lines``.

        Returns (element, width mm, height mm, size used).
        """
        name = self._unique(name, "Text")
        text = markup_safe(text)
        el = self.aprx.createTextElement(self.layout, self._pt(x, y), "POINT", text, float(size), family, style,
                                         None, name)
        rtl = plan.is_rtl(text)
        simple = align == "left" and not rtl and not upper and not tracking

        def symbol_edit(ts, used_size):
            ts.symbol.symbolLayers = [self._fill(color)]
            ts.horizontalAlignment = _HALIGN[align]
            if upper:
                ts.textCase = "Allcaps"
            if tracking:
                ts.letterSpacing = float(tracking)
            if leading:
                ts.lineGapType = "ExtraLeading"
                ts.lineGap = float(used_size) * (float(leading) - 1.2)
            if rtl:
                ts.textDirection = "RTL"

        if not simple:
            # alignment, direction and spacing change what is measured: they must be in place first
            cim = el.getDefinition("V3")
            symbol_edit(cim.graphic.symbol.symbol, size)
            el.setDefinition(cim)
        used = float(size)
        final = text
        if max_width and el.elementWidth > max_width + 0.05:      # most text already fits: nothing to set
            floor = float(min_size or size)
            for _ in range(12):
                final = self._wrap(el, text, max_width)
                lines = final.count("\n") + 1
                too_wide = el.elementWidth > max_width + 0.3 if lines == 1 or " " not in final else False
                if (max_lines and lines > max_lines or too_wide) and used > floor + 0.05:
                    used = max(floor, used * 0.93)
                    el.textSize = used
                    continue
                break
            if max_lines and final.count("\n") + 1 > max_lines:
                kept = final.split("\n")[:max_lines]
                kept[-1] = kept[-1].rstrip(" ,.;:") + "…"
                final = "\n".join(kept)
            if el.text != final:
                el.text = final
            if used < float(size) - 0.05 and name == "Title":
                self.facts["title_shrunk"] = True
        w, h = el.elementWidth, el.elementHeight
        if not simple:
            if leading and abs(used - float(size)) > 0.05:      # the size changed after the leading was set
                cim = el.getDefinition("V3")
                cim.graphic.symbol.symbol.lineGap = used * (float(leading) - 1.2)
                el.setDefinition(cim)
                w, h = el.elementWidth, el.elementHeight
            el.setAnchor(_ANCHORS[anchor])
            el.elementPositionX, el.elementPositionY = x, y
            return el, w, h, used
        # the fast path: colour, leading and the final position are written by finish()
        lines = final.count("\n") + 1
        if leading and lines > 1:
            h += (lines - 1) * used * (float(leading) - 1.2) * MM_PER_PT
        left, bottom, _w, _h = _box_from_anchor(x, y, w, h, anchor)

        def edit(element):
            symbol_edit(element.graphic.symbol.symbol, used)
            shape = dict(element.graphic.shape or {})
            shape["x"], shape["y"] = left, bottom
            element.graphic.shape = shape

        self._defer(name, edit)
        return el, w, h, used

    def paragraph(self, box, text, size, family, style, color, align="left", valign="top", name=None, halo=None,
                  leading=None):
        """Paragraph text wrapped by ArcGIS Pro inside ``box``: for text whose length is not known (credits)."""
        name = self._unique(name, "Paragraph")
        text = markup_safe(text)
        el = self.aprx.createTextElement(self.layout, self._poly(box), "POLYGON", text, float(size), family, style,
                                         None, name)

        def edit(element):
            ts = element.graphic.symbol.symbol
            ts.horizontalAlignment = _HALIGN[align]
            ts.verticalAlignment = {"top": "Top", "middle": "Center", "bottom": "Bottom"}[valign]
            ts.symbol.symbolLayers = [self._fill(color)]
            if plan.is_rtl(text):
                ts.textDirection = "RTL"
            if leading:
                ts.lineGapType = "ExtraLeading"
                ts.lineGap = float(size) * (float(leading) - 1.2)
            if halo:
                sym = self._new("CIMPolygonSymbol")
                sym.symbolLayers = [self._fill(halo)]
                ts.haloSymbol = sym
                ts.haloSize = max(float(size) * 0.16, 0.8)

        self._defer(name, edit)
        return el

    # ------------------------------------------------------------------ map frames
    def _operational(self):
        """The visible data layers of the map (not the basemap, not group layers)."""
        if self._layers is None:
            data, base = [], []
            for lyr in self.map.listLayers():
                try:
                    if lyr.isGroupLayer or not lyr.visible:
                        continue
                    (base if lyr.isBasemapLayer else data).append(lyr)
                except Exception:  # noqa: BLE001
                    continue
            self._layers = (data, base)
        return self._layers[0]

    def _basemap(self):
        self._operational()
        return self._layers[1]

    def data_extent(self, mf, only=None):
        """Union of the visible data layers' extents in the map's coordinate system (None if there is none)."""
        box = None
        for lyr in self._operational():
            if only and lyr.name != only:
                continue
            try:
                e = mf.getLayerExtent(lyr, False, True)
            except Exception:  # noqa: BLE001 - a layer with a broken source has no extent
                continue
            vals = (e.XMin, e.YMin, e.XMax, e.YMax)
            if any(v is None or (isinstance(v, float) and math.isnan(v)) for v in vals) or e.XMax < e.XMin:
                continue
            box = list(vals) if box is None else [min(box[0], vals[0]), min(box[1], vals[1]),
                                                  max(box[2], vals[2]), max(box[3], vals[3])]
        return box

    def _target_extent(self, mf):
        a, ext = self.arcpy, self.extent
        sr = self.map.spatialReference
        if isinstance(ext, (list, tuple)) and len(ext) == 4:
            return a.Extent(float(ext[0]), float(ext[1]), float(ext[2]), float(ext[3]), spatial_reference=sr), "given"
        if isinstance(ext, str) and ext.lower() not in ("auto", "layers", "view"):
            for bm in self.map.listBookmarks():
                if bm.name == ext:
                    mf.zoomToBookmark(bm)
                    return None, "bookmark"
            box = self.data_extent(mf, only=ext)
            if box is None:
                raise plan.LayoutSpecError(f"extent {ext!r} is not a layer or a bookmark of map '{self.map.name}'. "
                                           "Use 'layers', 'view', a layer name, a bookmark name or "
                                           "[xmin, ymin, xmax, ymax].")
            return a.Extent(*box, spatial_reference=sr), "layer"
        mode = (ext or "auto").lower() if isinstance(ext, str) else "auto"
        # "auto" is the data, in Pro as well as outside it. It used to be the open map view when built inside
        # Pro, and a view that happened to be zoomed out to the world gave a layout at 1:150,000,000.
        # extent="view" is for "as it is on my screen".
        if mode == "view":
            view = None
            try:
                view = self.aprx.activeView
            except Exception:  # noqa: BLE001 - no application: there is no active view
                view = None
            if view is not None and getattr(getattr(view, "map", None), "name", None) == self.map.name:
                try:
                    return view.camera.getExtent(), "view"
                except Exception:  # noqa: BLE001
                    pass
            if mode == "view":
                try:
                    return self.map.defaultCamera.getExtent(), "view"
                except Exception:  # noqa: BLE001
                    pass
        box = self.data_extent(mf)
        if box is None:
            return None, "default"
        return a.Extent(*box, spatial_reference=sr), "layers"

    def map_frame(self, box, border=None, border_width=0.0, name="Map Frame"):
        name = self._unique(name, "Map Frame")
        mf = self.layout.createMapFrame(self._poly(box), self.map, name)
        self.main, self.main_name, self.main_box = mf, name, tuple(box)

        def edit(element):
            gf = element.graphicFrame
            if gf is not None and gf.borderSymbol is not None:
                gf.borderSymbol.symbol.symbolLayers = [self._stroke(border, border_width)] if border and border_width else []

        self._defer(name, edit)
        sr = self.map.spatialReference
        ext, how = self._target_extent(mf)
        if ext is not None:
            if how in ("layers", "layer"):
                dx, dy = (ext.XMax - ext.XMin) * 0.03, (ext.YMax - ext.YMin) * 0.03
                if dx == 0 and dy == 0:           # a single point: any extent would do, keep the default view
                    ext = None
                else:
                    self.fit_box = (ext.XMin, ext.YMin, ext.XMax, ext.YMax)
                    ext = self.arcpy.Extent(ext.XMin - dx, ext.YMin - dy, ext.XMax + dx, ext.YMax + dy,
                                            spatial_reference=sr)
            if ext is not None:
                mf.camera.setExtent(ext)
        if self.scale:
            mf.camera.scale = float(self.scale)
            self.fit_box = None
        elif how != "bookmark":
            mf.camera.scale = plan.nice_scale(mf.camera.scale)
        self._camera = [mf.camera.X, mf.camera.Y, mf.camera.scale]
        geographic = getattr(sr, "type", "") == "Geographic"
        mercator = getattr(sr, "factoryCode", 0) in (3857, 102100, 102113, 3785)
        self._geographic, self._mercator = geographic, mercator
        self._note_scale()
        self.facts.update({"extent_from": how, "geographic": geographic, "web_mercator": mercator,
                           "crs": str(getattr(sr, "name", "")).replace("_", " "),
                           "operational_layers": len(self._operational()), "basemap": len(self._basemap())})
        return mf

    def _note_scale(self):
        """How much shorter a distance is on the ground than the nominal scale says, at the centre of the map."""
        true = 1.0
        try:
            if self._geographic:
                true = max(math.cos(math.radians(self._camera[1])), 0.05)
            elif self._mercator:
                true = max(math.cos(math.atan(math.sinh(self._camera[1] / 6378137.0))), 0.05)
        except Exception:  # noqa: BLE001
            true = 1.0
        self.true_scale = true
        self.facts["scale"] = self._camera[2]

    def refit(self, extra_covers=()):
        """Move the map clear of the cards that float on it, if one would hide part of the data.

        Only when the map was fitted to its data: a view, a bookmark or a scale somebody chose is left alone.
        ``extra_covers`` are cards that are not drawn yet (their size depends on the scale this decides).
        """
        covers = list(self.covers) + [tuple(c) for c in extra_covers if c]
        if not (self.fit_box and covers and self.main is not None and self.main_box):
            return False
        fx, fy, fw, fh = self.main_box
        cx0, cy0, scale0 = self._camera
        ext = self.main.camera.getExtent()
        mpp = (ext.XMax - ext.XMin) / fw              # map units per page millimetre
        if mpp <= 0:
            return False
        d = self.fit_box
        on_page = (fx + fw / 2 + (d[0] - cx0) / mpp, fy + fh / 2 + (d[1] - cy0) / mpp,
                   (d[2] - d[0]) / mpp, (d[3] - d[1]) / mpp)

        def overlaps(a, b, tol=1.0):
            return (a[0] < b[0] + b[2] - tol and b[0] < a[0] + a[2] - tol and
                    a[1] < b[1] + b[3] - tol and b[1] < a[1] + a[3] - tol)

        if not any(overlaps(on_page, c) for c in covers):
            return False
        dw, dh = max(d[2] - d[0], 1e-9), max(d[3] - d[1], 1e-9)
        safe = plan.best_safe_rect(self.main_box, covers, dw / dh)
        need = max(dw * 1.06 / safe[2], dh * 1.06 / safe[3])      # map units per mm to fit in the safe part
        scale = plan.nice_scale(scale0 * need / mpp)
        need = mpp * scale / scale0
        cx = (d[0] + d[2]) / 2 + ((fx + fw / 2) - (safe[0] + safe[2] / 2)) * need
        cy = (d[1] + d[3]) / 2 + ((fy + fh / 2) - (safe[1] + safe[3] / 2)) * need
        cam = self.main.camera
        cam.X, cam.Y = cx, cy
        cam.scale = scale
        self._camera = [cx, cy, scale]
        self._note_scale()
        self.facts["moved_clear_of_cards"] = True
        return True

    def inset(self, box, border=None, border_width=0.5, indicator=(230, 0, 0, 100), name="Locator Map"):
        """A locator: the same map in a second frame, zoomed out, its data layers hidden, the extent outlined.

        Written entirely by ``finish`` (border, visibility overrides, extent indicator, camera).
        """
        if self.main is None:
            return None
        name = self._unique(name, "Locator Map")
        self.layout.createMapFrame(self._poly(box), self.map, name)
        data_uris = []
        for lyr in self._operational():
            try:
                data_uris.append(lyr.URI)
            except Exception:  # noqa: BLE001
                continue
        hide = bool(self._basemap())                  # without a basemap the data is all there is to show
        fw, fh = self.main_box[2], self.main_box[3]
        k = 6.0                                       # show about six times what the main map shows

        def edit(element):
            gf = element.graphicFrame
            if gf is not None and gf.borderSymbol is not None:
                gf.borderSymbol.symbol.symbolLayers = [self._stroke(border, border_width)] if border else []
            if hide:
                element.overrideLayerVisibility = True
                overrides = []
                for uri in data_uris:
                    item = self._new("CIMLayerOverrideSet")
                    item.layerURI, item.value = uri, False
                    overrides.append(item)
                element.layerVisibilityOverrides = overrides
            ind = self._new("CIMExtentIndicator")
            ind.sourceMapFrame = self.main_name
            sym = self._new("CIMPolygonSymbol")
            sym.symbolLayers = [self._stroke(indicator, 1.1), self._fill((indicator[0], indicator[1], indicator[2], 18))]
            ref = self._new("CIMSymbolReference")
            ref.symbol = sym
            ind.symbol = ref
            ind.leaderType = "None"
            ind.collapseSize = 4
            element.extentIndicators = [ind]
            camera = getattr(getattr(element, "view", None), "camera", None)
            if camera is not None:
                camera.x, camera.y = self._camera[0], self._camera[1]
                camera.scale = self._camera[2] * max(k * fw / box[2], k * fh / box[3])

        self._defer(name, edit)
        self.facts["inset"] = "basemap" if hide else "all layers"
        return {"name": name}

    # ------------------------------------------------------------------ map surrounds
    def _renderer(self, lyr):
        key = lyr.name
        if key not in self._renderers:
            try:
                self._renderers[key] = lyr.symbology.renderer
            except Exception:  # noqa: BLE001 - rasters and service layers have no renderer object
                self._renderers[key] = None
        return self._renderers[key]

    def _class_count(self, lyr):
        r = self._renderer(lyr)
        try:
            if hasattr(r, "groups"):
                return sum(len(g.items) for g in r.groups) or 1
            if hasattr(r, "classBreaks"):
                return len(r.classBreaks) or 1
        except Exception:  # noqa: BLE001
            return 1
        return 1

    def tidy_class_labels(self, layers=None):
        """Rewrite ArcGIS Pro's default class labels ('4430.000000 - 5790.000000') as '4,430 – 5,790'.

        Labels only: the class breaks stay as they are, and labels somebody wrote are not touched.
        Written through the CIM: with ``lyr.symbology = sym`` the labels set on ``classBreaks`` came back as
        the defaults (measured on Pro 3.8.1). Returns {layer: [new labels]}.
        """
        done = {}
        for lyr in self._operational():
            if layers and lyr.name not in layers:
                continue
            r = self._renderer(lyr)
            if r is None or not hasattr(r, "classBreaks"):
                continue
            try:
                if not plan.tidy_range_labels([b.label for b in r.classBreaks]):
                    continue
                cim = lyr.getDefinition("V3")
                breaks = list(getattr(getattr(cim, "renderer", None), "breaks", None) or [])
                new = plan.tidy_range_labels([b.label for b in breaks])
                if not new:
                    continue
                for b, label in zip(breaks, new):
                    b.label = label
                lyr.setDefinition(cim)
                done[lyr.name] = new
                self._renderers.pop(lyr.name, None)
            except Exception:  # noqa: BLE001
                continue
        return done

    def legend(self, x, y, anchor="tl", options=None, title=None, layers=None, title_font=None,
               heading_font=None, label_font=None, size=8.5, color=(0, 0, 0, 100), muted=(90, 90, 90, 100),
               card=None, name="Legend"):
        """The legend at the designed type size, in the first of ``options`` (max width, max height, columns)
        it fits; only if it fits none is it made smaller. Returns (element, width, height, option index)."""
        options = list(options or [(60.0, 100.0, 1)])
        if self.main is None:
            return None, 0.0, 0.0, 0
        wanted = self._operational()
        if layers:
            names = {str(n) for n in layers}
            wanted = [lyr for lyr in wanted if lyr.name in names]
        if not wanted:
            return None, 0.0, 0.0, 0
        pad = float(card["pad"]) if card else 0.0
        ax, ay = x, y
        if card:                                  # the card is drawn outside the element's own bounds
            options = [(w - 2 * pad, h - 2 * pad, n) for w, h, n in options]
            ax += pad if anchor[1] == "l" else (-pad if anchor[1] == "r" else 0.0)
            ay += pad if anchor[0] == "b" else (-pad if anchor[0] == "t" else 0.0)
        max_width, max_height = options[0][0], options[0][1]
        name = self._unique(name, "Legend")
        leg = self.layout.createMapSurroundElement(self._pt(ax, ay), "LEGEND", self.main, None, name)
        cim = leg.getDefinition("V3")
        cim.anchor = _CIM_ANCHORS[anchor]         # so it grows away from its corner when layers are added later
        keep = {lyr.name for lyr in wanted}
        cim.items = [it for it in (cim.items or []) if it.name in keep]
        cim.autoAdd = False
        cim.fittingStrategy = "AdjustFrame"
        cim.columns = 1
        cim.autoFonts = False
        cim.showTitle = bool(title)
        cim.title = title or ""
        if title:
            self._style_text(cim.titleSymbol, title_font, size, color)
        k = size / 8.5
        cim.defaultPatchWidth, cim.defaultPatchHeight = 20 * k, 11 * k
        cim.titleGap, cim.layerNameGap, cim.headingGap = 5.5 * k, 4.5 * k, 3.5 * k
        cim.itemGap, cim.classGap, cim.groupGap = 9 * k, 3.4 * k, 9 * k
        cim.textGap, cim.patchGap, cim.horizontalItemGap = 5 * k, 5 * k, 10 * k
        counts = {lyr.name: self._class_count(lyr) for lyr in wanted}
        alone = len(cim.items) == 1 and bool(title)
        for it in cim.items:
            one = counts.get(it.name, 1) == 1
            it.showHeading = False
            it.showGroupLayerName = False
            it.autoVisibility = True              # only the classes that are in the map extent
            it.patchWidth, it.patchHeight = cim.defaultPatchWidth, cim.defaultPatchHeight
            if alone and not one:                 # the legend's title already says what this layer is
                it.showLayerName = False
            # a one-symbol layer reads "patch  Layer name"; a classified one gets its name as a heading
            self._style_text(it.layerNameSymbol, label_font if one else heading_font, size, color)
            self._style_text(it.labelSymbol, label_font, size, color)
            self._style_text(it.headingSymbol, label_font, size, muted)
            self._style_text(it.descriptionSymbol, label_font, size, muted)
        gf = cim.graphicFrame
        if gf is not None:
            if card:
                pad_pt = pad / MM_PER_PT
                gf.backgroundGapX = gf.backgroundGapY = gf.borderGapX = gf.borderGapY = pad_pt
                if gf.backgroundSymbol is not None:
                    gf.backgroundSymbol.symbol.symbolLayers = [self._fill(card["fill"])]
                if gf.borderSymbol is not None:
                    gf.borderSymbol.symbol.symbolLayers = ([self._stroke(card["stroke"], card["stroke_width"])]
                                                           if card.get("stroke") else [])
            else:
                if gf.backgroundSymbol is not None:
                    gf.backgroundSymbol.symbol.symbolLayers = []
                if gf.borderSymbol is not None:
                    gf.borderSymbol.symbol.symbolLayers = []
        leg.setDefinition(cim)
        w, h = leg.elementWidth, leg.elementHeight
        self.facts["legend_size"] = [round(w, 1), round(h, 1), round(max_width, 1), round(max_height, 1)]
        used = 0
        fits = w <= max_width + 0.2 and h <= max_height + 0.2
        if not fits:
            for i, (ow, oh, cols) in enumerate(options[1:], start=1):
                cim = leg.getDefinition("V3")
                cim.columns = int(cols)
                leg.setDefinition(cim)
                w, h = leg.elementWidth, leg.elementHeight
                if w <= ow + 0.2 and h <= oh + 0.2:
                    fits, used = True, i
                    self.facts["legend_columns"] = int(cols)
                    break
        if not fits:
            # fits nowhere at the designed size: let Pro use columns and a smaller type inside the first box
            cim = leg.getDefinition("V3")
            cim.columns = int(options[0][2])
            cim.fittingStrategy = "AdjustColumnsAndSize"
            cim.minFontSize = max(size * 0.62, 4.5)
            cim.autoFonts = True
            leg.setDefinition(cim)
            leg.elementWidth, leg.elementHeight = max_width, max_height
            w, h = max_width, max_height
            self.facts["legend_shrunk"] = True
        leg.elementPositionX, leg.elementPositionY = ax, ay
        self.facts["legend_layers"] = [lyr.name for lyr in wanted]
        self.facts["legend_items"] = sum(counts.values())
        numeric = [lyr.name for lyr in wanted
                   if hasattr(self._renderer(lyr), "classBreaks") and not (alone and title)]
        if numeric:
            self.facts["numeric_legend"] = numeric
        if card:
            self.cover(_box_from_anchor(x, y, w + 2 * pad, h + 2 * pad, anchor))
        return leg, w + 2 * pad, h + 2 * pad, used

    def scale_bar(self, x, y, anchor="bl", max_width=60.0, color=(0, 0, 0, 100), size=6.5, family=None,
                  style=None, units="metric", kind="line", unit_words=None):
        """A scale line (or a thin alternating bar) of two whole-number divisions, e.g. 0 - 4 - 8 km."""
        if self.main is None:
            return None, 0.0, 0.0
        # the last number and the unit hang past the end of the bar, so the bar gets about four fifths
        room = min(max_width * 0.8, 70.0)
        p = plan.scale_bar_plan(self._camera[2] * self.true_scale, room, units)
        metric = units == "metric"
        if kind == "bar":
            item = self._style_item("SCALE_BAR", "Alternating Scale Bar 1 Metric" if metric else "Alternating Scale Bar 1")
        else:
            item = self._style_item("SCALE_BAR", "Scale Line 1 Metric" if metric else "Scale Line 1")
        name = self._unique("Scale Bar")
        sb = self.layout.createMapSurroundElement(self._pt(x, y), "SCALE_BAR", self.main, item, name)
        font = (family or "Arial", style or "Regular")
        k = size / 6.5
        label = (unit_words or {}).get(p["label"], p["label"])

        def apply(division):
            cim = sb.getDefinition("V3")
            cim.anchor = _CIM_ANCHORS[anchor]
            cim.units = {"uwkid": p["wkid"]}
            cim.unitLabel = label
            cim.division, cim.divisions, cim.subdivisions, cim.divisionsBeforeZero = float(division), 2, 2, 0
            cim.fittingStrategy = "AdjustFrame"
            cim.labelFrequency = "Divisions"
            cim.labelPosition, cim.unitLabelPosition = "Above", "AfterLabels"
            cim.labelGap, cim.unitLabelGap = 1.6 * k, 2.2 * k
            if hasattr(cim, "computeAtCenter"):
                cim.computeAtCenter = True
            self._style_text(cim.labelSymbol, font, size, color)
            self._style_text(cim.unitLabelSymbol, plan.FONTS["rtl"]["regular"] if plan.is_rtl(label) else font,
                             size, color)
            if kind == "bar":
                cim.barHeight = 2.6 * k
                cim.markFrequency = "None"
                hollow = (255, 255, 255, 100) if sum(color[:3]) < 384 else (0, 0, 0, 0)
                for attr, fill in (("fillSymbol1", color), ("fillSymbol2", hollow)):
                    ref = getattr(cim, attr, None)
                    if ref is not None and getattr(ref, "symbol", None) is not None:
                        ref.symbol.symbolLayers = [self._stroke(color, 0.4 * k), self._fill(fill)]
            else:
                cim.markFrequency = "DivisionsAndSubdivisions"
                cim.markPosition = "Above"
                cim.divisionMarkHeight, cim.subdivisionMarkHeight = 3.4 * k, 2.0 * k
                for attr in ("lineSymbol", "divisionMarkSymbol", "subdivisionMarkSymbol", "midpointMarkSymbol"):
                    ref = getattr(cim, attr, None)
                    if ref is not None and getattr(ref, "symbol", None) is not None:
                        ref.symbol.symbolLayers = [self._stroke(color, 0.6 * k)]
            sb.setDefinition(cim)

        division = p["division"]
        apply(division)
        for _ in range(3):                         # measured, not assumed: step down until it fits
            if sb.elementWidth <= max_width + 0.3 or division <= 1:
                break
            division = plan.nice_number(division * 0.99, steps=plan.SCALE_STEPS)
            apply(division)
        sb.elementPositionX, sb.elementPositionY = x, y
        self.facts["scale_bar"] = f"0 - {division * 2:g} {p['label']}"
        return sb, sb.elementWidth, sb.elementHeight

    def north_arrow(self, x, y, anchor="bl", height=9.0, style="ArcGIS North 2", color=(0, 0, 0, 100)):
        if self.main is None:
            return None, 0.0, 0.0
        item = self._style_item("NORTH_ARROW", style) or self._style_item("NORTH_ARROW", "ArcGIS North 2")
        name = self._unique("North Arrow")
        na = self.layout.createMapSurroundElement(self._pt(x, y), "NORTH_ARROW", self.main, item, name)
        cim = na.getDefinition("V3")
        cim.anchor = _CIM_ANCHORS[anchor]
        try:
            for layer in cim.pointSymbol.symbol.symbolLayers:
                inner = getattr(layer, "symbol", None)
                if inner is not None:
                    inner.symbolLayers = [self._fill(color)]
        except Exception:  # noqa: BLE001 - a picture north arrow has no fill to recolour
            pass
        na.setDefinition(cim)
        na.elementHeight = float(height)
        na.elementPositionX, na.elementPositionY = x, y
        return na, na.elementWidth, na.elementHeight


# ----------------------------------------------------------------------------------------------------------
# building a layout
# ----------------------------------------------------------------------------------------------------------

def _pick_map(aprx, map_name, live=False):
    maps = [m for m in aprx.listMaps() if getattr(m, "mapType", "MAP") == "MAP"]
    if not maps:
        raise plan.LayoutSpecError("The project has no 2D map to put on a layout.")
    if map_name:
        for m in maps:
            if m.name == map_name:
                return m
        raise plan.LayoutSpecError(f"Map {map_name!r} not found. Maps: {', '.join(m.name for m in maps)}.")
    if live:
        try:
            active = aprx.activeMap
            if active is not None and getattr(active, "mapType", "MAP") == "MAP":
                return active
        except Exception:  # noqa: BLE001
            pass
    return maps[0]


def _unique_name(aprx, wanted, overwrite):
    """(name to create the layout under, the existing layout it will replace or None, the name conflict or None).

    ``overwrite`` replaces only a layout pro_layout made (``_made_here``). A layout of that name the user made
    is kept, and the new one gets the next free name, as without ``overwrite``; the conflict
    ``{"wanted", "kept"}`` goes into the facts so the answer says so.

    A layout is never replaced by deleting it first. ArcGIS Pro 3.8.1 CRASHED, every time (reproduced four
    times with a step log), when a layout whose view was open was deleted and a map frame was then created on
    a new layout: the last line of the log was always ``createMapFrame``. Closing the view first with
    ``closeViews`` did not help, and redrawing the open layout in place was safe but took 128 s. What works
    (five replacements in a row, about 5 s each) is ``swap``: the new layout is built under a temporary name
    while the old one is still there, and only then takes its place.
    """
    existing = {lay.name: lay for lay in aprx.listLayouts()}
    if wanted not in existing:
        return wanted, None, None
    if overwrite and _made_here(existing[wanted]):
        temp, i = f"{wanted} (new)", 2
        while temp in existing:
            temp, i = f"{wanted} (new {i})", i + 1
        return temp, existing[wanted], None
    i = 2
    while f"{wanted} {i}" in existing:
        i += 1
    return f"{wanted} {i}", None, {"wanted": wanted, "kept": bool(overwrite)}


def swap(aprx, layout, old, wanted, live=False):
    """Let ``layout`` take the place of ``old``: open it (inside Pro), delete ``old``, take its name."""
    reopen = False
    if live:
        try:
            layout.openView()                     # the new view is the active one before the old one goes
            try:
                aprx.closeViews("LAYOUTS", wanted)    # ArcGIS Pro 3.7+: only the old layout's view
            except TypeError:                         # Pro 3.6: closeViews has no wildcard. Close every layout
                aprx.closeViews("LAYOUTS")            # view so the old one is never deleted while open (the crash
                reopen = True                         # above), then open the new one again
        except Exception:  # noqa: BLE001 - no application: there are no views
            pass
    aprx.deleteItem(old)
    layout.name = wanted
    if reopen:
        try:
            layout.openView()
        except Exception:  # noqa: BLE001
            pass


def _data_aspect(arcpy, map_, canvas):
    """Width / height of what the map will show, without creating a map frame (None when unknown).

    The datasets' own extents are used, so a layer with a definition query is not trusted to this.
    """
    sr = map_.spatialReference
    box = None
    for lyr in canvas._operational():
        try:
            if lyr.supports("DEFINITIONQUERY") and lyr.definitionQuery:
                return None
            ext = arcpy.Describe(lyr).extent
            if getattr(ext.spatialReference, "factoryCode", None) != getattr(sr, "factoryCode", None):
                ext = ext.projectAs(sr)
            vals = (ext.XMin, ext.YMin, ext.XMax, ext.YMax)
            if any(v is None or (isinstance(v, float) and math.isnan(v)) for v in vals):
                return None
        except Exception:  # noqa: BLE001 - a service layer, a broken source: measure with a frame instead
            return None
        box = list(vals) if box is None else [min(box[0], vals[0]), min(box[1], vals[1]),
                                              max(box[2], vals[2]), max(box[3], vals[3])]
    return box


def _auto_orientation(arcpy, layout, map_, canvas, page):
    """Landscape unless the data is clearly taller than wide."""
    box = None
    fitted_to_data = canvas.extent in (None, "auto", "layers")
    if fitted_to_data:
        box = _data_aspect(arcpy, map_, canvas)
    if box is None:
        W, H = plan.page_size(page, "landscape")
        probe = layout.createMapFrame(canvas._poly((0, 0, W, H)), map_, "probe")
        try:
            box = canvas.data_extent(probe) if fitted_to_data else None
            if box is None:
                try:
                    ext, _how = canvas._target_extent(probe)
                    if ext is not None:
                        box = [ext.XMin, ext.YMin, ext.XMax, ext.YMax]
                except plan.LayoutSpecError:
                    raise
                except Exception:  # noqa: BLE001
                    box = None
        finally:
            layout.deleteElement(probe)
    if not box:
        return "landscape"
    w, h = box[2] - box[0], box[3] - box[1]
    if getattr(map_.spatialReference, "type", "") == "Geographic":
        w *= max(math.cos(math.radians((box[1] + box[3]) / 2)), 0.1)
    return "portrait" if h > 0 and w / h < 0.8 else "landscape"


def export(layout, out_path, dpi=None):
    """Export to PDF / PNG / JPG / SVG / TIFF by extension. Returns {path, format, dpi}."""
    ext = os.path.splitext(out_path)[1].lower()
    folder = os.path.dirname(os.path.abspath(out_path))
    os.makedirs(folder, exist_ok=True)
    if ext == ".pdf":
        dpi = int(dpi or 300)
        layout.exportToPDF(out_path, resolution=dpi)
    elif ext == ".png":
        dpi = int(dpi or 200)
        layout.exportToPNG(out_path, resolution=dpi)
    elif ext in (".jpg", ".jpeg"):
        dpi = int(dpi or 200)
        layout.exportToJPEG(out_path, resolution=dpi)
    elif ext == ".svg":
        dpi = int(dpi or 300)
        layout.exportToSVG(out_path, resolution=dpi)
    elif ext in (".tif", ".tiff"):
        dpi = int(dpi or 300)
        layout.exportToTIFF(out_path, resolution=dpi)
    else:
        raise plan.LayoutSpecError(f"Cannot export to '{ext or out_path}'. Use .pdf, .png, .jpg, .svg or .tif.")
    return {"path": out_path, "format": ext.lstrip("."), "dpi": dpi}


def build(arcpy, aprx, spec, map_name=None, extent="auto", scale=None, name=None, overwrite=False,
          legend_labels=None, live=False):
    """Create the layout in ``aprx`` and return (layout, facts). ``spec`` must come from ``plan.clean_spec``."""
    map_ = _pick_map(aprx, map_name, live)
    renamed = {}
    if legend_labels:
        for lyr in map_.listLayers():
            new = legend_labels.get(lyr.name)
            if new and str(new).strip() and str(new) != lyr.name:
                renamed[lyr.name] = str(new).strip()
                lyr.name = str(new).strip()
    if isinstance(spec.get("legend"), (list, tuple)):
        spec = dict(spec, legend=[renamed.get(n, n) for n in spec["legend"]])
    if isinstance(extent, str) and extent in renamed:
        extent = renamed[extent]
    wanted = name or spec.get("title") or f"{map_.name} layout"
    wanted = re.sub(r"[\\/:*?\"<>|]", " ", str(wanted)).strip()[:80] or "Layout"
    layout_name, replaced, conflict = _unique_name(aprx, wanted, overwrite)
    orientation = spec["orientation"]
    W, H = plan.page_size(spec["page"], "landscape" if orientation == "auto" else orientation)
    layout = aprx.createLayout(W, H, "MILLIMETER", layout_name)
    canvas = ArcpyCanvas(arcpy, aprx, layout, map_, extent=extent, scale=scale, live=live)
    tidied = {}
    if spec.get("tidy_legend") and spec.get("legend"):
        tidied = canvas.tidy_class_labels(spec["legend"] if isinstance(spec["legend"], list) else None)
    if orientation == "auto":
        orientation = _auto_orientation(arcpy, layout, map_, canvas, spec["page"])
        W, H = plan.page_size(spec["page"], orientation)
        if abs(layout.pageWidth - W) > 0.01 or abs(layout.pageHeight - H) > 0.01:
            layout.changePageSize(W, H, False)
    info = plan.compose(canvas, spec, W, H)
    canvas.mark()
    canvas.finish()
    if replaced is not None:
        swap(aprx, layout, replaced, wanted, live)
    facts = dict(canvas.facts)
    facts["view_open"] = bool(replaced is not None and live)
    if conflict:
        facts["name_conflict"] = conflict
    facts.update(info)
    facts.update({"layout": layout.name, "map": map_.name, "orientation": orientation, "renamed_layers": renamed,
                  "tidied_class_labels": tidied, "elements": sorted(canvas._names),
                  "replaced": replaced is not None})
    return layout, facts


def run(arcpy, aprx, payload: dict, live: bool = False) -> dict:
    """Build, export and report: everything ``pro.layout`` asks for, wherever ArcPy is running.

    ``payload`` is the JSON-safe request written by ``pro.layout.create_layout``. Returns the ``data`` of the
    tool's answer. A failed export does not undo the layout: it is reported in ``export_error``.
    """
    spec = plan.clean_spec(payload.get("spec"))
    layout, facts = build(arcpy, aprx, spec, map_name=payload.get("map_name"), extent=payload.get("extent") or "auto",
                          scale=payload.get("scale"), name=payload.get("name"),
                          overwrite=bool(payload.get("overwrite")), legend_labels=payload.get("legend_labels") or {},
                          live=live)
    W, H = facts["page"]
    out: dict = {
        "layout": facts["layout"], "map": facts["map"], "template": facts["template"],
        "page": f"{spec['page'].upper()} {facts['orientation']} ({W:g} x {H:g} mm)",
        "scale": f"1:{facts.get('scale', 0):,.0f}", "coordinate_system": facts.get("crs"),
        "scale_bar": facts.get("scale_bar"), "extent_from": facts.get("extent_from"),
    }
    changed = {k: facts[k] for k in ("renamed_layers", "tidied_class_labels") if facts.get(k)}
    if changed:
        out["changed_in_map"] = changed
    if facts.get("moved_clear_of_cards"):
        out["map_moved_clear_of_cards"] = True
    if facts.get("replaced"):
        out["replaced_existing_layout"] = True
    if payload.get("export"):
        try:
            out["exported"] = export(layout, payload["export"], payload.get("dpi"))
        except Exception as exc:  # noqa: BLE001 - the layout exists; say why the file does not
            out["export_error"] = f"{type(exc).__name__}: {exc}"
    if payload.get("preview"):
        try:
            dpi = int(max(36, min(150, round(1280 / (max(W, H) / 25.4)))))
            layout.exportToJPEG(payload["preview"], resolution=dpi, jpeg_quality=85)
            out["preview"] = payload["preview"]
        except Exception as exc:  # noqa: BLE001
            out["preview_error"] = f"{type(exc).__name__}: {exc}"
    if facts.get("view_open"):                    # replacing a layout opened the new one already
        out["opened"] = True
    elif live and payload.get("open_view", True):
        try:
            layout.openView()                     # every call opens ANOTHER pane: once is enough
            out["opened"] = True
        except Exception:  # noqa: BLE001 - only possible inside the application
            out["opened"] = False
    out["notes"] = plan.review(spec, facts)
    return out
