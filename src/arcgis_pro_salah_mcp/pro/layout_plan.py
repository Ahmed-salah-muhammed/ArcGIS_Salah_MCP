"""Print layout design: page sizes, type scale, colours and the four templates.

Pure Python (no arcpy), so the whole design is unit-tested without ArcGIS. A template is a function that
draws on a *canvas*: an object with ``rect``, ``line``, ``text``, ``paragraph``, ``map_frame``, ``inset``,
``legend``, ``scale_bar``, ``north_arrow``, ``picture``, ``move``, ``cover``, ``refit`` and ``dyn``.
``layout_render.ArcpyCanvas`` is the real one (arcpy.mp); the tests use a recording canvas. Every length is in
millimetres with the origin at the bottom-left corner of the page, as in ArcGIS Pro; type sizes and line
weights are in points.

Where the numbers come from:
- Esri's own layout templates that ship with ArcGIS Pro (``Resources/LayoutTemplates``, read from the .pagx
  files): "Title Bar" is a 20 mm band under a full-bleed map on A4 with the legend in a white box on the map;
  "Summary" has 12.7 mm margins and a 38.1 mm strip of ruled cells with an overview map 52 mm wide; "Minimal"
  is a full-bleed map with a title 14 mm from the corner. Avenir Next is the typeface of the first.
- Cartographic guidance (sources in ``guides/layouts.md``): margins of 10 to 12.7 mm on A4 growing to about
  25 mm on A0; title 20 to 24 pt, legend and body 8 to 9 pt, credits 6 to 7 pt and never under 6 pt on A4;
  no more than five type sizes; a legend without the word "Legend" and without a box unless it has to mask
  the map; a plain scale line with a round maximum and no decimals; a north arrow under half an inch; a
  locator map between one eighth and one sixteenth of the main map with a thin grey outline.
- Looking at the exported pages and correcting them.
"""

from __future__ import annotations

import datetime as _dt
import math
import re

# (short side, long side) in millimetres
PAGES: dict[str, tuple[float, float]] = {
    "A5": (148.0, 210.0), "A4": (210.0, 297.0), "A3": (297.0, 420.0), "A2": (420.0, 594.0),
    "A1": (594.0, 841.0), "A0": (841.0, 1189.0),
    "LETTER": (215.9, 279.4), "LEGAL": (215.9, 355.6), "TABLOID": (279.4, 431.8),
    "ANSI C": (431.8, 558.8), "ANSI D": (558.8, 863.6), "ANSI E": (863.6, 1117.6),
    "ARCH D": (609.6, 914.4), "ARCH E": (914.4, 1219.2),
    "SLIDE": (190.5, 338.67),   # 16:9 presentation slide (7.5 x 13.333 in)
}
PAGE_ALIASES = {"ANSI A": "LETTER", "ANSI B": "TABLOID", "LEDGER": "TABLOID", "11X17": "TABLOID", "16:9": "SLIDE"}

TEMPLATES = ("panel", "title_bar", "title_block", "minimal")
TEMPLATE_HELP = {
    "panel": "Map beside (landscape) or above (portrait) a panel with title, description, legend, locator map, "
             "scale and credits. The default: best for thematic and analysis maps with a legend to read.",
    "title_bar": "Full-bleed map over a dark title band; legend and scale float on the map in white cards. "
                 "Strong and simple: presentations, web and social, maps with a short legend.",
    "title_block": "Framed sheet with a strip of ruled cells at the bottom: locator map, title, scale, "
                   "coordinate system, date, author, north arrow. The engineering / utility / official-sheet look.",
    "minimal": "Full-bleed map, a title card and small floating cards. Posters and figures where the map is "
               "everything.",
}

THEMES = {
    "light": {"paper": (255, 255, 255), "ink": (31, 35, 41), "muted": (92, 99, 110), "faint": (128, 136, 147),
              "rule": (200, 205, 212), "card": (255, 255, 255), "band": (31, 41, 55),
              "on_band": (255, 255, 255), "on_band_muted": (203, 210, 220)},
    "dark": {"paper": (24, 27, 32), "ink": (238, 240, 243), "muted": (176, 183, 193), "faint": (130, 138, 149),
             "rule": (70, 77, 87), "card": (33, 37, 43), "band": (12, 14, 17),
             "on_band": (255, 255, 255), "on_band_muted": (176, 183, 193)},
}
DEFAULT_ACCENT = (11, 111, 184)

# family / style pairs as ArcGIS Pro names them. Avenir Next LT Pro is installed by ArcGIS Pro itself
# (Resources/Fonts), so it exists on every machine that can open the layout; "Demi" is the family
# "AvenirNext LT Pro Regular" with the style "Bold" (read from the font files' name tables).
FONTS = {
    "sans": {"regular": ("AvenirNext LT Pro Regular", "Regular"), "medium": ("AvenirNext LT Pro Medium", "Regular"),
             "demi": ("AvenirNext LT Pro Regular", "Bold"), "bold": ("AvenirNext LT Pro Medium", "Bold"),
             "italic": ("AvenirNext LT Pro Regular", "Italic")},
    "serif": {"regular": ("Georgia", "Regular"), "medium": ("Georgia", "Regular"), "demi": ("Georgia", "Bold"),
              "bold": ("Georgia", "Bold"), "italic": ("Georgia", "Italic")},
    # used automatically for right-to-left text (Arabic, Hebrew): Avenir has no Arabic glyphs
    "rtl": {"regular": ("Segoe UI", "Regular"), "medium": ("Segoe UI", "Semibold"), "demi": ("Segoe UI", "Semibold"),
            "bold": ("Segoe UI", "Bold"), "italic": ("Segoe UI", "Italic")},
}

# The words the layout itself writes. Arabic is chosen when the title is Arabic (or language='ar').
WORDS = {
    "en": {"sources": "Sources", "crs": "Coordinate system", "scale": "Scale", "SCALE": "SCALE",
           "CRS": "COORDINATE SYSTEM", "DATE": "DATE", "AUTHOR": "AUTHOR", "PROJECT": "PROJECT", "SHEET": "SHEET",
           "units": {}, "months": None},
    "ar": {"sources": "المصادر", "crs": "نظام الإحداثيات", "scale": "مقياس الرسم", "SCALE": "مقياس الرسم",
           "CRS": "نظام الإحداثيات", "DATE": "التاريخ", "AUTHOR": "إعداد", "PROJECT": "المشروع", "SHEET": "اللوحة",
           "units": {"km": "كم", "m": "م", "mi": "ميل", "ft": "قدم"},
           "months": ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر",
                      "نوفمبر", "ديسمبر"]},
}

# division values of a scale bar: whole numbers a reader can add up (0 - 4 - 8 km), never 2.5 or 7.5
SCALE_STEPS = (1, 2, 3, 4, 5, 10)
# above this denominator a north arrow misleads (north is not one direction across the page)
NORTH_VARIES = 15_000_000
# above this denominator a scale bar misleads on Web Mercator or an unprojected map
SCALE_VARIES = 5_000_000

_RTL = re.compile("[\u0590-\u08FF\uFB1D-\uFDFF\uFE70-\uFEFF]")   # Hebrew, Arabic and their presentation forms
_HEX = re.compile(r"^#?([0-9a-fA-F]{6})$")
_RANGE = re.compile(r"^\s*(-?\d[\d,]*(?:\.\d+)?)\s*-\s*(-?\d[\d,]*(?:\.\d+)?)\s*$")


class LayoutSpecError(ValueError):
    """A layout request that cannot be drawn; ``code`` is reported by ``guard``."""
    code = "bad_layout_spec"


def is_rtl(text: str | None) -> bool:
    return bool(text and _RTL.search(text))


def parse_color(value, default=None):
    """'#RRGGBB' | 'RRGGBB' | [r, g, b] -> (r, g, b)."""
    if value in (None, ""):
        return default
    if isinstance(value, str):
        m = _HEX.match(value.strip())
        if not m:
            raise LayoutSpecError(f"accent {value!r} is not a colour; use '#RRGGBB' or [r, g, b].")
        h = m.group(1)
        return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))
    try:
        rgb = tuple(int(v) for v in value)[:3]
    except (TypeError, ValueError):
        raise LayoutSpecError(f"accent {value!r} is not a colour; use '#RRGGBB' or [r, g, b].") from None
    if len(rgb) != 3 or any(v < 0 or v > 255 for v in rgb):
        raise LayoutSpecError(f"accent {value!r} is not a colour; use '#RRGGBB' or [r, g, b].")
    return rgb


def page_size(page: str = "A4", orientation: str = "landscape") -> tuple[float, float]:
    """(width, height) in mm. ``page`` is a name from PAGES or 'WIDTHxHEIGHT' in millimetres."""
    key = str(page or "A4").strip().upper().replace("_", " ")
    key = PAGE_ALIASES.get(key, key)
    if key in PAGES:
        short, long_ = PAGES[key]
    else:
        m = re.match(r"^\s*(\d+(?:\.\d+)?)\s*[X×]\s*(\d+(?:\.\d+)?)\s*(MM)?\s*$", key)
        if not m:
            raise LayoutSpecError(f"Unknown page {page!r}. Use one of {', '.join(PAGES)} or 'WIDTHxHEIGHT' in mm.")
        a, b = float(m.group(1)), float(m.group(2))
        if min(a, b) < 50 or max(a, b) > 3000:
            raise LayoutSpecError("A custom page must be between 50 and 3000 mm on each side.")
        short, long_ = min(a, b), max(a, b)
    o = str(orientation or "landscape").lower()
    if o not in ("landscape", "portrait"):
        raise LayoutSpecError("orientation must be 'landscape', 'portrait' or 'auto'.")
    return (long_, short) if o == "landscape" else (short, long_)


def nice_number(value: float, steps=(1, 2, 2.5, 5, 10)) -> float:
    """The largest 'round' number (a step x 10^n) that is <= value."""
    if value <= 0:
        return 0.0
    exp = math.floor(math.log10(value))
    frac = value / 10 ** exp
    best = steps[0]
    for s in steps:
        if s <= frac + 1e-9:
            best = s
    return best * 10 ** exp


def nice_scale(scale: float) -> float:
    """The next 'round' map scale denominator that still shows everything (>= scale).

    1:23,480 becomes 1:25,000. Round scales are what a printed map states.
    """
    if scale <= 0:
        return scale
    exp = math.floor(math.log10(scale))
    frac = scale / 10 ** exp
    for s in (1, 1.25, 1.5, 2, 2.5, 3, 4, 5, 6, 7.5, 8, 10):
        if frac <= s + 1e-9:
            return round(s * 10 ** exp, 6)
    return round(10 ** (exp + 1), 6)


def scale_bar_plan(map_scale: float, target_mm: float, units: str = "metric") -> dict:
    """Division value and unit for a bar of two divisions that is at most ``target_mm`` wide.

    ``map_scale`` is the denominator; one page millimetre covers ``map_scale / 1000`` metres. The division is
    a whole number (1, 2, 3, 4, 5 x 10^n) so the bar reads 0 - 4 - 8 km, never 0 - 4.7 - 9.4, and the unit is
    the one that avoids decimals (500 m, not 0.5 km).
    """
    ground_m = max(target_mm, 1.0) * map_scale / 1000.0
    if units == "imperial":
        if (ground_m / 1609.344) / 2 >= 1:
            per_m, label, wkid = 1609.344, "mi", 9093
        else:
            per_m, label, wkid = 0.3048, "ft", 9002
    else:
        if (ground_m / 1000.0) / 2 >= 1:
            per_m, label, wkid = 1000.0, "km", 9036
        else:
            per_m, label, wkid = 1.0, "m", 9001
    division = nice_number((ground_m / per_m) / 2, steps=SCALE_STEPS)
    if division < 1:
        division = 1.0
    width_mm = 2 * division * per_m * 1000.0 / map_scale
    return {"division": division, "divisions": 2, "label": label, "wkid": wkid, "width_mm": width_mm}


def tidy_range_labels(labels: list[str]) -> list[str] | None:
    """ArcGIS Pro's default class labels ('4430.000000 - 5790.000000') as a person would write them.

    Returns None when the labels are not the untouched defaults (Pro writes every bound with the same number of
    decimals, six unless somebody changed it), so labels somebody wrote are kept, and when the classes cannot
    be printed apart: the labels are then left as they are. Each class starts one display unit above the end of
    the one before ('4,430 – 5,790', '5,791 – 8,300'): ranges that share an endpoint leave the reader guessing
    which class a boundary value is in.

    The number of decimals is the fewest that move no bound by more than a twentieth of the narrowest class
    (six at most). It used to follow the size of the largest value alone, so rates below about 0.05 came out as
    '0.00 – 0.00' on every class, and those labels were written into the user's layer (found in review).
    """
    pairs = []
    for label in labels:
        m = _RANGE.match(label or "")
        if not m:
            return None
        pairs.append((m.group(1), m.group(2)))
    if not pairs:
        return None
    places = {len(v.split(".")[1]) if "." in v else 0 for pair in pairs for v in pair}
    if len(places) != 1 or places.pop() < 3:
        return None
    bounds = [float(pairs[0][0].replace(",", ""))] + [float(b.replace(",", "")) for _, b in pairs]
    widths = [b - a for a, b in zip(bounds, bounds[1:])]
    if min(widths) <= 0:
        return None                               # not classes in ascending order: nothing to tidy
    for decimals in range(7):
        if max(abs(v - round(v, decimals)) for v in bounds) > 0.05 * min(widths):
            continue
        out = _range_labels(bounds, decimals)
        if out:
            return out
    return None


def _range_labels(bounds: list[float], decimals: int) -> list[str] | None:
    """'low – high' per class at ``decimals``, or None when two classes would print the same bounds."""
    step = 10.0 ** -decimals
    shown = [round(v, decimals) for v in bounds]
    if any(b <= a for a, b in zip(shown, shown[1:])):
        return None
    out = []
    for i in range(1, len(shown)):
        low = shown[0] if i == 1 else round(shown[i - 1] + step, decimals)
        if low > shown[i]:
            return None                           # a class narrower than one display unit
        out.append(f"{low:,.{decimals}f} – {shown[i]:,.{decimals}f}")
    return out if len(set(out)) == len(out) else None


def best_safe_rect(frame, covers, aspect: float, gap: float = 3.0):
    """The part of a map frame that stays visible beside the cards floating on it.

    ``frame`` and each cover are (x, y, w, h); ``aspect`` is the width / height of the data. A card is avoided
    either by giving up a vertical band on its side of the frame or a horizontal band; every combination is
    tried and the one that lets the data be drawn largest wins.
    """
    fx, fy, fw, fh = frame
    cx, cy = fx + fw / 2, fy + fh / 2
    best, best_score = tuple(frame), -1.0
    covers = [c for c in covers if c and c[2] > 0 and c[3] > 0]
    for mask in range(2 ** len(covers)):
        left = right = top = bottom = 0.0
        for i, (x, y, w, h) in enumerate(covers):
            if (mask >> i) & 1:
                if x + w / 2 < cx:
                    left = max(left, x + w + gap - fx)
                else:
                    right = max(right, fx + fw - x + gap)
            else:
                if y + h / 2 < cy:
                    bottom = max(bottom, y + h + gap - fy)
                else:
                    top = max(top, fy + fh - y + gap)
        sw, sh = fw - left - right, fh - top - bottom
        if sw <= 1 or sh <= 1:
            continue
        score = min(sw, sh * max(aspect, 1e-6))
        if score > best_score + 1e-9:
            best, best_score = (fx + left, fy + bottom, sw, sh), score
    return best


def tokens(page_w: float, page_h: float, theme: str = "light", accent=None, font: str = "sans") -> dict:
    """Design tokens for a page: type sizes (pt), spaces (mm), colours and fonts.

    Type grows more slowly than the page (exponent 0.8) because a larger sheet is read from further away but
    not proportionally further; space grows with exponent 0.7 (10 mm margins on A4, 12.7 on A3, 26 on A0).
    Four type sizes carry the hierarchy: title, subtitle, body / legend, and the small print.
    """
    if theme not in THEMES:
        raise LayoutSpecError(f"theme must be one of {', '.join(THEMES)}.")
    short = min(page_w, page_h)
    r = max(short / 210.0, 0.6)
    kt, ks = r ** 0.8, r ** 0.7
    fam = FONTS.get(font)
    if fam is None:
        # a font family name: used as is for every weight
        fam = {"regular": (font, "Regular"), "medium": (font, "Regular"), "demi": (font, "Bold"),
               "bold": (font, "Bold"), "italic": (font, "Italic")}
    t = dict(THEMES[theme])
    t["accent"] = parse_color(accent, DEFAULT_ACCENT)
    return {
        "kt": kt, "ks": ks, "theme": theme, "colors": t, "fonts": fam,
        "pt": {"title": 20 * kt, "title_min": 12 * kt, "subtitle": 11 * kt, "body": 8.5 * kt,
               "legend": 8.5 * kt, "small": max(6.5 * kt, 6.0), "label": max(6 * kt, 6.0), "value": 8.5 * kt},
        "mm": {"margin": 10 * ks, "gutter": 5 * ks, "pad": 3.2 * ks, "gap": 4 * ks, "north": 8 * ks,
               "hair": 0.5, "neat": 0.6},
    }


def clean_spec(spec: dict | None) -> dict:
    """Validate a layout request and fill the defaults. Raises LayoutSpecError with a plain message."""
    s = dict(spec or {})
    out: dict = {}
    template = str(s.get("template") or "panel").lower().replace("-", "_").replace(" ", "_")
    if template in ("auto", "default"):
        template = "panel"
    if template not in TEMPLATES:
        raise LayoutSpecError(f"template must be one of {', '.join(TEMPLATES)} (got {s.get('template')!r}).")
    out["template"] = template
    out["page"] = str(s.get("page") or "A4")
    orientation = str(s.get("orientation") or "auto").lower()
    if orientation not in ("auto", "landscape", "portrait"):
        raise LayoutSpecError("orientation must be 'landscape', 'portrait' or 'auto'.")
    out["orientation"] = orientation
    page_size(out["page"], "landscape")          # validates the page name
    for key in ("title", "subtitle", "description", "author", "organization", "sources", "legend_title",
                "date", "logo", "project", "sheet"):
        v = s.get(key)
        out[key] = (str(v).strip() or None) if v not in (None, "", False) else None
    if out["title"] and len(out["title"]) > 160:
        raise LayoutSpecError("title is longer than 160 characters; a map title is a short phrase. "
                              "Put the rest in subtitle or description.")
    if out["description"] and len(out["description"]) > 900:
        raise LayoutSpecError("description is longer than 900 characters; it is a caption, not a report.")
    out["theme"] = str(s.get("theme") or "light").lower()
    if out["theme"] not in THEMES:
        raise LayoutSpecError(f"theme must be one of {', '.join(THEMES)}.")
    out["accent"] = parse_color(s.get("accent"), DEFAULT_ACCENT)
    out["font"] = str(s.get("font") or "sans")
    units = str(s.get("units") or "metric").lower()
    if units not in ("metric", "imperial"):
        raise LayoutSpecError("units must be 'metric' or 'imperial'.")
    out["units"] = units
    panel = str(s.get("panel") or "auto").lower()
    if panel not in ("auto", "right", "left", "bottom"):
        raise LayoutSpecError("panel must be 'auto', 'right', 'left' or 'bottom'.")
    out["panel"] = panel
    legend = s.get("legend", True)
    out["legend"] = [str(n) for n in legend] if isinstance(legend, (list, tuple)) else bool(legend)
    out["frame"] = bool(s.get("frame", False))
    out["tidy_legend"] = bool(s.get("tidy_legend", True))
    bar = s.get("scale_bar", "auto")
    if isinstance(bar, str):
        bar = bar.lower()
        if bar not in ("auto", "line", "bar"):
            raise LayoutSpecError("scale_bar must be true, false, 'auto', 'line' or 'bar'.")
    else:
        bar = "line" if bar else False
    out["scale_bar"] = bar
    north = s.get("north_arrow", "auto")
    out["north_arrow"] = north if isinstance(north, str) else bool(north)
    inset = s.get("inset", "auto")
    if isinstance(inset, str):
        inset = "auto" if inset.lower() == "auto" else inset.lower() in ("true", "yes", "1")
    out["inset"] = inset if inset == "auto" else bool(inset)
    language = str(s.get("language") or "auto").lower()
    if language not in ("auto", "en", "ar"):
        raise LayoutSpecError("language must be 'auto', 'en' or 'ar'.")
    if language == "auto":
        language = "ar" if is_rtl(out["title"]) else "en"
    out["language"] = language
    if s.get("date") is None:                   # not given: this month. date="" leaves it out.
        today = _dt.date.today()
        months = WORDS[language]["months"]
        out["date"] = f"{months[today.month - 1]} {today.year}" if months else today.strftime("%B %Y")
    return out


# ----------------------------------------------------------------------------------------------------------
# helpers shared by the templates
# ----------------------------------------------------------------------------------------------------------

def _rgba(rgb, alpha=100):
    return (rgb[0], rgb[1], rgb[2], alpha)


def _font(tok, weight, text=None):
    """(family, style) for a weight; right-to-left text gets a font that has the glyphs."""
    if is_rtl(text):
        return FONTS["rtl"][weight]
    return tok["fonts"][weight]


def _start(text, x, w):
    """Anchor x and alignment for text that starts at the reading edge of a column."""
    return (x + w, "right") if is_rtl(text) else (x, "left")


def credit_lines(spec: dict, canvas, with_scale: bool = False) -> list[str]:
    """The marginalia every printed map carries: sources, coordinate system, who and when."""
    words = WORDS[spec.get("language", "en")]
    lines = []
    if spec.get("sources"):
        lines.append(f"{words['sources']}: " + spec["sources"])
    lines.append(f"{words['crs']}: " + canvas.dyn("crs"))
    if with_scale:
        lines.append(f"{words['scale']} " + canvas.dyn("scale"))
    who = " · ".join(v for v in (spec.get("author"), spec.get("organization"), spec.get("date")) if v)
    if who:
        lines.append(who)
    return lines


def _text(canvas, tok, x, y, w, text, size, weight="regular", color="ink", anchor="tl", name=None,
          max_lines=None, min_size=None, alpha=100, align=None, upper=False, tracking=0, leading=None):
    """Draw text in a column of width ``w`` starting at the reading edge. Returns the measured height."""
    if not text:
        return 0.0
    fam, style = _font(tok, weight, text)
    sx, al = _start(text, x, w)
    if align:
        al = align
        sx = x + w if align == "right" else (x + w / 2 if align == "center" else x)
    a = anchor[0] + {"left": "l", "right": "r", "center": "c"}[al]
    col = tok["colors"][color] if isinstance(color, str) else color
    _h, _w, h, _s = canvas.text(sx, y, text, size=size, family=fam, style=style, color=_rgba(col, alpha), anchor=a,
                                align=al, max_width=w, max_lines=max_lines, min_size=min_size, name=name,
                                upper=upper, tracking=tracking, leading=leading)
    return h


def _rule(canvas, tok, x, y, w, name="Rule", color="rule", weight=None):
    canvas.line((x, y), (x + w, y), stroke=_rgba(tok["colors"][color]), width=weight or tok["mm"]["hair"], name=name)


def _service_credits(canvas, tok, map_box, corner="br", lift=0.0):
    """The basemap attribution, small and haloed in a corner of the map frame (where web maps put it).

    Its length is not known beforehand, so it is paragraph text in a box of two lines.
    """
    x, y, w, _h = map_box
    pad = 1.5 * tok["ks"]
    size = tok["pt"]["small"]
    bw, bh = w * 0.62, size * 0.3528 * 1.25 * 2.3
    fam, style = tok["fonts"]["regular"]
    bx = x + w - pad - bw if corner == "br" else x + pad
    canvas.paragraph((bx, y + pad + lift, bw, bh), canvas.dyn("credits"), size=size, family=fam, style=style,
                     color=(60, 64, 70, 100), align="right" if corner == "br" else "left", valign="bottom",
                     halo=(255, 255, 255, 75), name="Service Layer Credits")


def _scale_varies(canvas) -> bool:
    f = canvas.facts
    return bool((f.get("web_mercator") or f.get("geographic")) and f.get("scale", 0) > SCALE_VARIES)


def _scale_style(spec, canvas):
    """'line' | 'bar' | None. Left out by default where a scale bar would be wrong across the page."""
    v = spec["scale_bar"]
    if v is False:
        return None
    if v == "auto":
        if _scale_varies(canvas):
            canvas.facts["scale_bar_omitted"] = True
            return None
        return "line"
    return v


def _want_north(spec, canvas) -> bool:
    v = spec["north_arrow"]
    if v is False:
        return False
    if isinstance(v, str) and v.lower() == "auto" and canvas.facts.get("scale", 0) > NORTH_VARIES:
        canvas.facts["north_arrow_omitted"] = True
        return False
    return True


def _want_inset(spec, canvas) -> bool:
    """A locator map shows the basemap around the main map: without a basemap it has nothing to show."""
    v = spec["inset"]
    if v is True:
        return True
    return v == "auto" and canvas.facts.get("basemap", 1) > 0


def _info_estimate(tok, x, y, max_w, lines=0):
    """Where the info card will be, before it is drawn (its scale bar needs the final map scale)."""
    pad = tok["mm"]["pad"]
    h = tok["mm"]["north"] + 2 * pad
    if lines:
        h += tok["mm"]["gap"] * 0.7 + lines * tok["pt"]["small"] * 0.3528 * 1.3
    return (x, y, min(max_w, 66 * tok["ks"]), h)


def _north_style(spec) -> str:
    v = spec["north_arrow"]
    return v if isinstance(v, str) and v.lower() != "auto" else "ArcGIS North 2"


def _scale_row(canvas, tok, spec, x, y, w, color="ink", anchor="bl"):
    """North arrow and scale bar on one baseline. ``y`` is the bottom (anchor 'bl') or top ('tl') of the row.

    Returns (height, width) of the row.
    """
    mm, pt = tok["mm"], tok["pt"]
    col = _rgba(tok["colors"][color] if isinstance(color, str) else color)
    style_ = _scale_style(spec, canvas)
    north_h = mm["north"] if _want_north(spec, canvas) else 0.0
    row_h = max(north_h, 7.0 * tok["ks"]) if (style_ or north_h) else 0.0
    if not row_h:
        return 0.0, 0.0
    bottom = y if anchor == "bl" else y - row_h
    cursor = x
    if north_h:
        _hd, nw, _nh = canvas.north_arrow(cursor, bottom, anchor="bl", height=north_h, style=_north_style(spec), color=col)
        cursor += nw
    if style_:
        if north_h:
            cursor += 3.5 * tok["ks"]
        fam, style = tok["fonts"]["regular"]
        _hd, sw, _sh = canvas.scale_bar(cursor, bottom, anchor="bl", max_width=max(x + w - cursor, 15.0), color=col,
                                        size=pt["small"], family=fam, style=style, units=spec["units"], kind=style_,
                                        unit_words=WORDS[spec.get("language", "en")]["units"])
        cursor += sw
    return row_h, cursor - x


def _legend(canvas, tok, spec, x, y, anchor, options, card=None):
    """Draw the legend. ``options`` is a list of (max width, max height, columns), tried in order at the
    designed type size; the first that fits is used, and only if none fits is the type made smaller.

    Returns (width, height, index of the option used).
    """
    pt = tok["pt"]
    title = spec.get("legend_title")
    layers = list(spec["legend"]) if isinstance(spec["legend"], (list, tuple)) else None
    _hd, w, h, idx = canvas.legend(
        x, y, anchor=anchor, options=options, title=title, layers=layers,
        title_font=_font(tok, "demi", title), heading_font=tok["fonts"]["medium"], label_font=tok["fonts"]["regular"],
        size=pt["legend"], color=_rgba(tok["colors"]["ink"]), muted=_rgba(tok["colors"]["muted"]), card=card,
        name="Legend")
    return w, h, idx


def _card(tok, alpha=94):
    c = tok["colors"]
    return {"fill": _rgba(c["card"], alpha), "stroke": None, "stroke_width": 0.0, "pad": tok["mm"]["pad"]}


def _info_card(canvas, tok, spec, x, y, max_w, with_credits=True):
    """A card at the bottom-left of the map: north arrow, scale bar and (optionally) the credits."""
    mm, pt = tok["mm"], tok["pt"]
    pad = mm["pad"]
    has_tools = _scale_style(spec, canvas) or _want_north(spec, canvas)
    if not has_tools and not with_credits:
        return 0.0, 0.0
    card = canvas.rect((x, y, max_w, 10), fill=_card(tok)["fill"], stroke=_card(tok)["stroke"],
                       width=mm["hair"], name="Info card")
    inner_w = max_w - 2 * pad
    cy = y + pad
    used_w = 0.0
    if with_credits:
        lines = credit_lines(spec, canvas)
        fam, style = tok["fonts"]["regular"]
        _h, tw, th, _s = canvas.text(x + pad, cy, "\n".join(lines), size=pt["small"], family=fam, style=style,
                                     color=_rgba(tok["colors"]["muted"]), anchor="bl", align="left", max_width=inner_w,
                                     name="Credits", leading=1.3)
        cy += th
        used_w = max(used_w, tw)
    if has_tools:
        if with_credits:
            cy += mm["gap"] * 0.7
        row, row_w = _scale_row(canvas, tok, spec, x + pad, cy, inner_w)
        cy += row
        used_w = max(used_w, row_w)
    w = min(max_w, max(used_w, 24 * tok["ks"]) + 2 * pad)
    box = (x, y, w, cy - y + pad)
    canvas.move(card, box)
    canvas.cover(box)
    return w, box[3]


def _logo(canvas, spec, box, anchor="bl"):
    """The organisation's logo inside ``box``, keeping its proportions. Returns (width, height) used."""
    if not spec.get("logo"):
        return 0.0, 0.0
    _h, w, h = canvas.picture(box, spec["logo"], anchor=anchor, name="Logo")
    return w, h


# ----------------------------------------------------------------------------------------------------------
# templates
# ----------------------------------------------------------------------------------------------------------

def compose_panel(canvas, spec, tok, W, H):
    """Map + panel. The panel sits right (or left) on a landscape page and below the map on a portrait one."""
    mm, pt, c = tok["mm"], tok["pt"], tok["colors"]
    m, g = mm["margin"], mm["gutter"]
    side = spec["panel"]
    if side == "auto":
        side = "right" if W >= H * 1.15 else "bottom"
    if c["paper"] != (255, 255, 255):
        canvas.rect((0, 0, W, H), fill=_rgba(c["paper"]), name="Page background")
    bar_h = 1.3 * tok["ks"]

    if side in ("right", "left"):
        pw = min(max(0.26 * (W - 2 * m), 58 * tok["ks"]), 0.34 * (W - 2 * m))
        mw = W - 2 * m - g - pw
        px = m + mw + g if side == "right" else m
        mx = m if side == "right" else m + pw + g
        map_box = (mx, m, mw, H - 2 * m)
        canvas.map_frame(map_box, border=_rgba(c["ink"]), border_width=mm["neat"], name="Map Frame")
        _service_credits(canvas, tok, map_box)
        top, bottom = H - m, m

        # ---- top of the panel, reading down
        canvas.rect((px, top - bar_h, pw, bar_h), fill=_rgba(c["accent"]), name="Accent bar")
        y = top - bar_h - mm["gap"] * 1.1
        y -= _text(canvas, tok, px, y, pw, spec["title"], pt["title"], "demi", name="Title", max_lines=4,
                   min_size=pt["title_min"], leading=1.08)
        if spec["subtitle"]:
            y -= mm["gap"] * 0.55
            y -= _text(canvas, tok, px, y, pw, spec["subtitle"], pt["subtitle"], "regular", "muted", name="Subtitle",
                       max_lines=4)
        if spec["description"]:
            y -= mm["gap"]
            _rule(canvas, tok, px, y, pw, "Rule 1")
            y -= mm["gap"]
            y -= _text(canvas, tok, px, y, pw, spec["description"], pt["body"], "regular", "ink", name="Description",
                       max_lines=14, leading=1.32)

        # ---- bottom of the panel, reading up
        b = bottom
        ch = _text(canvas, tok, px, b, pw, "\n".join(credit_lines(spec, canvas)), pt["small"], "regular", "muted",
                   anchor="bl", name="Credits", leading=1.3)
        b += ch
        if spec.get("logo"):
            b += mm["gap"] * 0.8
            _lw, lh = _logo(canvas, spec, (px, b, pw * 0.6, 11 * tok["ks"]))
            b += lh
        b += mm["gap"] * 0.9
        _rule(canvas, tok, px, b, pw, "Rule 3")
        b += mm["gap"] * 0.9
        row, _rw = _scale_row(canvas, tok, spec, px, b, pw)
        if row:
            b += row + mm["gap"]

        # ---- the legend and the locator map share what is left in between. The legend is the part the
        #      reader needs, so when both do not fit at full size the locator (unless asked for) gives way.
        ih = min(pw * 0.62, (H - 2 * m) * 0.24)
        used = 0.0
        if spec["legend"]:
            y -= mm["gap"]
            _rule(canvas, tok, px, y, pw, "Rule 2")
            y -= mm["gap"]
            keep_for_inset = ih + mm["gap"] if spec["inset"] is True else 0.0
            avail = y - b - keep_for_inset
            if avail > 12 * tok["ks"]:
                _lw, used, _i = _legend(canvas, tok, spec, px, y, "tl", [(pw, avail, 1)])
        if _want_inset(spec, canvas):
            room = (y - used) - b - mm["gap"] * 1.5
            if spec["inset"] is True or room >= ih * 0.72:
                ih = ih if spec["inset"] is True else min(ih, room)
                canvas.inset((px, b, pw, ih), border=_rgba(c["faint"]), border_width=mm["hair"],
                             indicator=_rgba(c["accent"]), name="Locator Map")
            else:
                canvas.facts["inset_dropped"] = True
        return {"panel": side, "map_box": map_box}

    # ---- portrait: the panel is a strip under the map, in three columns
    ph = min(max(0.25 * (H - 2 * m), 62 * tok["ks"]), 0.32 * (H - 2 * m))
    map_box = (m, m + ph + g, W - 2 * m, H - 2 * m - ph - g)
    canvas.map_frame(map_box, border=_rgba(c["ink"]), border_width=mm["neat"], name="Map Frame")
    _service_credits(canvas, tok, map_box)
    full = W - 2 * m
    top = m + ph
    canvas.rect((m, top - bar_h, full, bar_h), fill=_rgba(c["accent"]), name="Accent bar")
    top -= bar_h + mm["gap"]
    col_gap = g * 1.2
    w1 = (full - 2 * col_gap) * 0.42
    w2 = (full - 2 * col_gap) * 0.30
    w3 = full - 2 * col_gap - w1 - w2
    x1, x2, x3 = m, m + w1 + col_gap, m + w1 + col_gap + w2 + col_gap

    y = top
    y -= _text(canvas, tok, x1, y, w1, spec["title"], pt["title"], "demi", name="Title", max_lines=3,
               min_size=pt["title_min"], leading=1.08)
    if spec["subtitle"]:
        y -= mm["gap"] * 0.55
        y -= _text(canvas, tok, x1, y, w1, spec["subtitle"], pt["subtitle"], "regular", "muted", name="Subtitle",
                   max_lines=3)
    ch = _text(canvas, tok, x1, m, w1, "\n".join(credit_lines(spec, canvas)), pt["small"], "regular", "muted",
               anchor="bl", name="Credits", leading=1.3)
    floor = m + ch
    if spec.get("logo"):
        _lw, lh = _logo(canvas, spec, (x1, floor + mm["gap"] * 0.8, w1 * 0.5, 10 * tok["ks"]))
        floor += lh + mm["gap"] * 0.8
    if spec["description"] and y - floor > 14 * tok["ks"]:
        y -= mm["gap"]
        room = y - floor - mm["gap"]
        max_lines = max(int(room / (pt["body"] * 1.32 * 0.3528)), 1)
        _text(canvas, tok, x1, y, w1, spec["description"], pt["body"], "regular", "ink", name="Description",
              max_lines=max_lines, leading=1.32)
    b = m
    row, _rw = _scale_row(canvas, tok, spec, x3, b, w3)
    if row:
        b += row + mm["gap"]
    wide = False
    if spec["legend"]:
        # one column beside the locator map; if that is too tall, two columns in its place
        options = [(w2, top - m, 1)]
        if spec["inset"] is not True:
            options.append((w2 + col_gap + w3, top - b, 2))
        lw, _lh, _i = _legend(canvas, tok, spec, x2, top, "tl", options)
        wide = lw > w2 + 0.5
    if _want_inset(spec, canvas) and not wide and top - b > 18 * tok["ks"]:
        canvas.inset((x3, b, w3, top - b), border=_rgba(c["faint"]), border_width=mm["hair"],
                     indicator=_rgba(c["accent"]), name="Locator Map")
    elif _want_inset(spec, canvas) and wide:
        canvas.facts["inset_dropped"] = True
    return {"panel": "bottom", "map_box": map_box}


def compose_title_bar(canvas, spec, tok, W, H):
    """Esri's 'Title Bar': a full-bleed map over a band that carries the title and the credits."""
    mm, pt, c = tok["mm"], tok["pt"], tok["colors"]
    bh = 20 * tok["ks"] if not spec["subtitle"] else 23 * tok["ks"]
    map_box = (0, bh, W, H - bh)
    canvas.map_frame(map_box, border=None, border_width=0, name="Map Frame")
    canvas.rect((0, 0, W, bh), fill=_rgba(c["band"]), name="Title band")
    accent_h = 1.1 * tok["ks"]
    canvas.rect((0, bh - accent_h, W, accent_h), fill=_rgba(c["accent"]), name="Accent bar")
    pad = 8 * tok["ks"]
    usable = bh - accent_h
    credits_w = W * 0.34
    right = W - pad
    if spec.get("logo"):
        lw, _lh = _logo(canvas, spec, (W - pad - 32 * tok["ks"], usable * 0.2, 32 * tok["ks"], usable * 0.6), anchor="mr")
        right -= lw + (5 * tok["ks"] if lw else 0)
    title_w = right - credits_w - 8 * tok["ks"] - pad
    size = pt["title"] * 1.1
    if spec["subtitle"]:
        sub_h = pt["subtitle"] * 0.3528 * 1.25
        block = size * 0.3528 * 1.05 + mm["gap"] * 0.3 + sub_h
        ty = usable / 2 + block / 2
        th = _text(canvas, tok, pad, ty, title_w, spec["title"], size, "demi", "on_band", name="Title", max_lines=1,
                   min_size=pt["title_min"])
        _text(canvas, tok, pad, ty - th - mm["gap"] * 0.3, title_w, spec["subtitle"], pt["subtitle"], "regular",
              "on_band_muted", name="Subtitle", max_lines=1, min_size=pt["small"])
    elif spec["title"]:
        fam, style = _font(tok, "demi", spec["title"])
        sx, al = _start(spec["title"], pad, title_w)
        canvas.text(sx, usable / 2, spec["title"], size=size, family=fam, style=style, color=_rgba(c["on_band"]),
                    anchor="m" + al[0], align=al, max_width=title_w, max_lines=1, min_size=pt["title_min"], name="Title")
    lines = credit_lines(spec, canvas, with_scale=True)
    lines.append(canvas.dyn("credits"))
    fam, style = tok["fonts"]["regular"]
    canvas.paragraph((right - credits_w, 1.2 * tok["ks"], credits_w, usable - 2.4 * tok["ks"]), "\n".join(lines),
                     size=pt["small"], family=fam, style=style, color=_rgba(c["on_band_muted"]), align="right",
                     valign="middle", name="Credits", leading=1.3)
    inset_ = 6 * tok["ks"]
    if spec["legend"]:
        _legend(canvas, tok, spec, W - inset_, bh + inset_, "br",
                [(W * 0.3, (H - bh) * 0.6, 1), (W * 0.46, (H - bh) * 0.5, 2)], card=_card(tok))
    canvas.refit([_info_estimate(tok, inset_, bh + inset_, 78 * tok["ks"])])
    _info_card(canvas, tok, spec, inset_, bh + inset_, 78 * tok["ks"], with_credits=False)
    return {"map_box": map_box}


def compose_minimal(canvas, spec, tok, W, H):
    """Esri's 'Minimal': the map is the page; everything else floats on it in quiet cards."""
    mm, pt, c = tok["mm"], tok["pt"], tok["colors"]
    map_box = (0, 0, W, H)
    canvas.map_frame(map_box, border=None, border_width=0, name="Map Frame")
    inset_ = 8 * tok["ks"]
    pad = mm["pad"] * 1.25
    bar_w = 1.4 * tok["ks"]
    if spec["title"]:
        max_w = W * 0.46
        card = canvas.rect((inset_, H - inset_ - 10, max_w, 10), fill=_card(tok, 92)["fill"], name="Title card")
        bar = canvas.rect((inset_, H - inset_ - 10, bar_w, 10), fill=_rgba(c["accent"]), name="Accent bar")
        rtl = is_rtl(spec["title"])
        inner = max_w - bar_w - 2 * pad
        x = inset_ + bar_w + pad
        y = H - inset_ - pad
        fam, style = _font(tok, "demi", spec["title"])
        _h, tw, th, _s = canvas.text(x + (inner if rtl else 0), y, spec["title"], size=pt["title"] * 1.15, family=fam,
                                     style=style, color=_rgba(c["ink"]), anchor="tr" if rtl else "tl",
                                     align="right" if rtl else "left", max_width=inner, max_lines=3,
                                     min_size=pt["title_min"], name="Title", leading=1.08)
        used, yy = tw, y - th
        if spec["subtitle"]:
            fam, style = _font(tok, "regular", spec["subtitle"])
            yy -= mm["gap"] * 0.5
            _h, sw, sh, _s = canvas.text(x + (inner if rtl else 0), yy, spec["subtitle"], size=pt["subtitle"],
                                         family=fam, style=style, color=_rgba(c["muted"]),
                                         anchor="tr" if rtl else "tl", align="right" if rtl else "left",
                                         max_width=inner, max_lines=3, name="Subtitle")
            used, yy = max(used, sw), yy - sh
        h = (H - inset_) - (yy - pad)
        w = max_w if rtl else bar_w + used + 2 * pad
        box = (inset_, H - inset_ - h, w, h)
        canvas.move(card, box)
        canvas.move(bar, (inset_, H - inset_ - h, bar_w, h))
        canvas.cover(box)
    _service_credits(canvas, tok, map_box)
    if spec["legend"]:
        lift = pt["small"] * 0.3528 * 1.25 * 2.3 + 3 * tok["ks"]
        _legend(canvas, tok, spec, W - inset_, max(inset_, lift), "br",
                [(W * 0.3, H * 0.55, 1), (W * 0.46, H * 0.45, 2)], card=_card(tok))
    info_w = min(92 * tok["ks"], W * 0.4)
    canvas.refit([_info_estimate(tok, inset_, inset_, info_w, lines=3)])
    _info_card(canvas, tok, spec, inset_, inset_, info_w)
    return {"map_box": map_box}


def compose_title_block(canvas, spec, tok, W, H):
    """Esri's 'Summary' as an engineering sheet: a neatline and a strip of ruled cells under the map."""
    mm, pt, c = tok["mm"], tok["pt"], tok["colors"]
    m = max(mm["margin"] * 1.1, 10.0)
    line = 0.75
    ink = _rgba(c["ink"])
    sh = min(max(0.17 * (H - 2 * m), 34 * tok["ks"]), 0.24 * (H - 2 * m))
    full = W - 2 * m
    map_box = (m, m + sh, full, H - 2 * m - sh)
    canvas.map_frame(map_box, border=ink, border_width=line, name="Map Frame")
    # the legend floats on the map in a card (a sheet has no panel for it); the map is then moved clear of it
    if spec["legend"]:
        gap = 4 * tok["ks"]
        _legend(canvas, tok, spec, m + full - gap, m + sh + gap, "br",
                [(full * 0.28, map_box[3] * 0.62, 1), (full * 0.45, map_box[3] * 0.5, 2)], card=_card(tok))
    canvas.refit()

    want_inset = _want_inset(spec, canvas)
    want_tools = bool(_scale_style(spec, canvas) or _want_north(spec, canvas))
    w_inset = min(sh * 1.37, full * 0.2) if want_inset else 0.0
    w_tools = min(max(50 * tok["ks"], full * 0.17), full * 0.24) if want_tools else 0.0
    w_info = min(max(40 * tok["ks"], full * 0.15), full * 0.22)
    w_title = full - w_inset - w_tools - w_info
    x_title = m + w_inset
    x_info = x_title + w_title
    x_tools = x_info + w_info
    pad = mm["pad"]

    if want_inset:
        canvas.inset((m, m, w_inset, sh), border=ink, border_width=line, indicator=_rgba(c["accent"]),
                     name="Locator Map")
    # the frame of the strip and its cell lines
    canvas.rect((m, m, full, sh), stroke=ink, width=line, name="Title block")
    for i, x in enumerate([x_title, x_info, x_tools]):
        if (x == x_title and not want_inset) or (x == x_tools and not want_tools):
            continue
        canvas.line((x, m), (x, m + sh), stroke=ink, width=line, name=f"Cell line {i + 1}")

    # ---- title cell: title + subtitle on top, sources and service credits in a ruled footer
    foot_h = max(sh * 0.36, pt["small"] * 0.3528 * 1.25 * 3.3 + pad)
    canvas.line((x_title, m + foot_h), (x_info, m + foot_h), stroke=ink, width=mm["hair"], name="Title rule")
    tx, tw = x_title + pad * 1.4, w_title - pad * 2.8
    if spec.get("logo"):
        lw, _lh = _logo(canvas, spec, (x_info - pad - 30 * tok["ks"], m + foot_h + pad, 30 * tok["ks"],
                                       sh - foot_h - 2 * pad), anchor="mr")
        tw -= lw + (pad if lw else 0)
    ty = m + sh - pad * 1.2
    th = _text(canvas, tok, tx, ty, tw, spec["title"], pt["title"] * 0.95, "demi", name="Title", max_lines=2,
               min_size=pt["title_min"], leading=1.06)
    if spec["subtitle"]:
        _text(canvas, tok, tx, ty - th - mm["gap"] * 0.4, tw, spec["subtitle"], pt["subtitle"] * 0.95, "regular",
              "muted", name="Subtitle", max_lines=1, min_size=pt["small"])
    words = WORDS[spec.get("language", "en")]
    lines = []
    if spec.get("sources"):
        lines.append(f"{words['sources']}: " + spec["sources"])
    lines.append(canvas.dyn("credits"))
    fam, style = _font(tok, "regular", lines[0])
    canvas.paragraph((tx, m + pad * 0.4, w_title - pad * 2.8, foot_h - pad * 0.8), "\n".join(lines), size=pt["small"],
                     family=fam, style=style, color=_rgba(c["muted"]),
                     align="right" if is_rtl(lines[0]) else "left", valign="middle", name="Credits", leading=1.25)

    # ---- info cell: labelled rows, the look of a drawing title block
    rows = [("SCALE", canvas.dyn("scale")), ("CRS", canvas.dyn("crs")), ("DATE", spec.get("date")),
            ("AUTHOR", spec.get("author") or spec.get("organization")), ("PROJECT", spec.get("project")),
            ("SHEET", spec.get("sheet"))]
    rows = [(k, v) for k, v in rows if v][:4]
    rh = sh / len(rows)
    for i, (label, value) in enumerate(rows):
        top = m + sh - i * rh
        if i:
            canvas.line((x_info, top), (x_info + w_info, top), stroke=ink, width=mm["hair"], name=f"Info rule {i}")
        word = words[label]
        lh = _text(canvas, tok, x_info + pad, top - pad * 0.45, w_info - 2 * pad, word, pt["label"], "medium",
                   "faint", name=f"{label.title()} label", max_lines=1)
        _text(canvas, tok, x_info + pad, top - pad * 0.45 - lh - 0.1 * tok["ks"], w_info - 2 * pad, str(value),
              pt["value"] * 0.95, "medium", "ink", name=label.title(), max_lines=1, min_size=pt["small"] * 0.85,
              align="right" if is_rtl(word) else None)

    # ---- tools cell: north arrow over the scale bar
    if want_tools:
        fam, style = tok["fonts"]["regular"]
        style_ = _scale_style(spec, canvas)
        if style_:
            canvas.scale_bar(x_tools + w_tools / 2, m + pad * 1.1, anchor="bc", max_width=w_tools - 2 * pad * 1.4,
                             color=ink, size=pt["small"], family=fam, style=style, units=spec["units"], kind=style_,
                             unit_words=WORDS[spec.get("language", "en")]["units"])
        if _want_north(spec, canvas):
            low = m + (pad * 1.1 + 8 * tok["ks"] if style_ else 0.0)
            room = m + sh - low
            canvas.north_arrow(x_tools + w_tools / 2, low + room / 2, anchor="mc",
                               height=max(min(room - 2 * pad, 11 * tok["ks"]), 6.0), style=_north_style(spec),
                               color=ink)

    if spec["frame"]:
        off = 2.4 * tok["ks"]
        canvas.rect((m - off, m - off, full + 2 * off, H - 2 * m + 2 * off), stroke=ink, width=1.4, name="Outer frame")
    return {"map_box": map_box}


COMPOSERS = {"panel": compose_panel, "title_bar": compose_title_bar, "minimal": compose_minimal,
             "title_block": compose_title_block}


def compose(canvas, spec: dict, page_w: float, page_h: float) -> dict:
    """Draw ``spec`` (already through ``clean_spec``) on ``canvas``. Returns the facts about the result."""
    tok = tokens(page_w, page_h, spec["theme"], spec["accent"], spec["font"])
    info = COMPOSERS[spec["template"]](canvas, spec, tok, page_w, page_h)
    info.update({"template": spec["template"], "page": [round(page_w, 2), round(page_h, 2)]})
    return info


def review(spec: dict, facts: dict) -> list[str]:
    """Plain-language notes on what would still make the map look unfinished. ``facts`` comes from the canvas."""
    notes = []
    title = spec.get("title")
    if not title:
        notes.append("No title: say what the map shows, where and when, e.g. 'Population density, Cairo, 2024'.")
    else:
        if re.match(r"^\s*(a\s+)?(map|layout|untitled)\b", title, re.I) or re.search(r"\bmap of\b", title, re.I):
            notes.append("The title says 'map': name the subject, the place and the date instead.")
        if len(title.split()) > 10:
            notes.append("The title is longer than ten words: keep the theme and the place, move the rest to subtitle.")
    raw = [n for n in facts.get("legend_layers", []) if "_" in n or re.fullmatch(r"[a-z0-9_.]+", n)]
    if raw:
        notes.append("The legend shows dataset names (" + ", ".join(raw[:4]) + "): pass "
                     "legend_labels={name: label} to print readable ones.")
    if facts.get("legend_items", 0) > 14:
        notes.append(f"The legend has {facts['legend_items']} entries; more than about 12 is hard to read. "
                     "List only the layers that matter in legend=[...].")
    if facts.get("legend_shrunk"):
        notes.append("The legend did not fit at the designed type size and was scaled down: use a larger page, "
                     "fewer legend layers, or template='panel'.")
    if facts.get("numeric_legend") and not spec.get("legend_title"):
        notes.append("The legend has numeric classes (" + ", ".join(facts["numeric_legend"][:3]) + "): say the "
                     "unit, in legend_title or in legend_labels (e.g. 'People per km²').")
    if facts.get("scale_bar_omitted"):
        notes.append("No scale bar was drawn: at this scale in " + str(facts.get("crs", "this coordinate system")) +
                     " distance is not the same across the page. Use a projected coordinate system, or pass "
                     "scale_bar='line' to draw one anyway.")
    elif facts.get("geographic"):
        notes.append("The map uses a geographic coordinate system (degrees): the scale bar is true only at the "
                     "centre of the map. A projected coordinate system (UTM for a city or region) is right for print.")
    elif facts.get("web_mercator") and facts.get("scale", 0) > 500_000:
        notes.append("The map is in Web Mercator: the scale bar is true only at the centre of the map and areas "
                     "grow towards the poles. A local projected coordinate system is right for print.")
    if facts.get("inset_dropped"):
        notes.append("The locator map was left out to give the legend room at a readable size; pass inset=true "
                     "to force it, or shorten the legend.")
    if facts.get("north_arrow_omitted"):
        notes.append("No north arrow was drawn: at this scale north is not one direction across the page.")
    if not spec.get("sources"):
        notes.append("No data sources given: a printed map credits its data (sources='...').")
    if facts.get("title_shrunk"):
        notes.append("The title was too long for its place and was set smaller: shorten it.")
    if facts.get("operational_layers", 1) == 0:
        notes.append("The map has no visible data layers, only a basemap.")
    conflict = facts.get("name_conflict")
    if conflict:
        wanted, made = conflict.get("wanted"), facts.get("layout")
        if conflict.get("kept"):
            notes.append(f"A layout named '{wanted}' is already in the project and pro_layout did not make it, so "
                         f"overwrite left it alone: this one is '{made}'. Rename or delete that layout in ArcGIS "
                         "Pro first if this one should take its name.")
        else:
            notes.append(f"A layout named '{wanted}' is already in the project, so this one is '{made}'. "
                         "options.overwrite=true replaces the layout of that name instead, if pro_layout made it.")
    return notes
