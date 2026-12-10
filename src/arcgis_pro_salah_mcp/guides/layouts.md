# Layouts: a map that is ready to print or hand over

Use `pro_layout`. Do not write arcpy.mp layout code with `pro_execute_code`: the tool already knows the page
geometry, the type sizes and the traps, and it returns a preview image so you can check the result.

## One call

```
pro_layout(title="Land use in East Cairo, 2026",
           subtitle="Dominant use by district",
           legend_labels={"districts": "Land use", "roads_clip": "Roads"},
           sources="CAPMAS 2026, OpenStreetMap", author="GIS Unit",
           export="C:/maps/land_use.pdf")
```

- `aprx_path="CURRENT"` (the default) builds it INSIDE the open ArcGIS Pro session: the map is drawn as it
  looks now, the layout appears in the project and opens in a layout view. Nothing is saved; the user saves.
- Any other `.aprx` path is built with ArcPy outside Pro and that project is saved.
- The answer carries `notes` (what still looks unfinished) and a preview image. Look at the image, fix the
  notes, and call again with `options={"overwrite": true}`. Overwrite replaces only a layout pro_layout made;
  a layout of that name the user made stays, the new one gets the next free name, and a note says so.

## Which template

| template | What it is | Use it for |
|---|---|---|
| `panel` (default) | Map beside a panel (below it on a portrait page): title, text, legend, locator map, scale, credits | Thematic and analysis maps, anything with a legend to read |
| `title_bar` | Full-bleed map over a dark title band; legend and scale in white cards on the map | Slides, web and social, short legends. `page="slide"` is 16:9 |
| `title_block` | Framed sheet with a ruled strip: locator, title, scale, coordinate system, date, author, north arrow | Engineering, utility, cadastral and official sheets; `options.project`, `options.sheet`, `options.frame` |
| `minimal` | Full-bleed map, a title card, small floating cards | Posters and figures where the map is everything |

Page: A5 to A0, Letter, Legal, Tabloid, ANSI C to E, Arch D / E, Slide, or `"300x200"` in mm. `orientation="auto"`
follows the shape of the data. Type and margins grow with the page.

## What only you can supply

The tool lays the page out; these make it a finished map and it cannot guess them:

1. **Title**: what, where, when. "Population density in East Cairo, 2026". Never "Map of ...", never a file
   name, ten words at most. Detail goes in `subtitle`.
2. **Readable legend names**: `legend_labels={"cities_buf": "Area within 50 km"}`. A legend that prints
   `roads_clip` is the first thing that makes a map look unfinished. The layers are renamed in the map.
3. **The unit of a numeric legend**: `options.legend_title="People per km²"`, or put it in the label.
4. **Which layers the legend lists**: `options.legend=["Land use"]` to leave out the obvious (roads, a
   boundary). More than about 12 entries is hard to read.
5. **Sources, author, date**: `sources`, `author`, `options.organization`, `options.date`.
6. **Language**: an Arabic title turns the layout's own words (sources, coordinate system, units) Arabic.

## What the tool does for you

- Fits the map to all the visible data and rounds the scale (1:23,480 becomes 1:25,000). When the user
  wants it "as it is on my screen", pass `options.extent="view"`; a layer name, a bookmark name or
  `[xmin, ymin, xmax, ymax]` also work.
- Keeps the data clear of the cards that float on the map (it moves and rescales the map if a card would hide
  part of it).
- Scale bar: a plain line with a round maximum and no decimals (0 - 4 - 8 km), true at the centre of the map.
  It is left out where it would be wrong (Web Mercator or unprojected at a small scale) and the notes say so.
- North arrow: small and plain; left out at continental scales. Locator map: a quiet overview with the extent
  outlined; it gives way when the legend needs the room (`options.inset=true` forces it).
- Legend: no "Legend" heading, no box unless it sits on the map, one type size, basemap layers left out,
  only the classes that are in the map extent, and ArcGIS Pro's raw class labels
  (`4430.000000 - 5790.000000`) rewritten as `4,430 – 5,790`.
- Credits in small grey type: sources, coordinate system, author, date, and the basemap's attribution.
- One typeface (Avenir Next, installed with ArcGIS Pro), four type sizes, one accent colour
  (`options.accent="#RRGGBB"`), `options.theme="dark"`.

## Before the layout: the map itself

A layout cannot rescue a poor map. In the map (use `pro_symbology`, `live_layer`):

- Give the data a projected coordinate system (UTM for a city or region). In degrees or Web Mercator the
  scale bar is only approximately true and areas are distorted.
- Quiet basemap (light grey canvas) under thematic data; switch off its labels if they fight the data.
- Three to seven classes for graduated colours, one hue from light to dark; not red against green.
- Turn off layers that are not part of the message: every visible layer is drawn and may enter the legend.

## Afterwards

- More formats or another resolution of the same layout: `pro_export` (headless) or `live_export_layout`
  (the open session).
- The layout is an ordinary ArcGIS Pro layout: every element is named (Title, Legend, Scale Bar, Locator Map,
  Credits ...) and can be moved or restyled by hand in Pro.

## Where the rules come from

Measured from Esri's own layout templates in ArcGIS Pro (`Resources/LayoutTemplates`: Title Bar, Summary,
Minimal) and from published guidance: Esri's layout documentation and tutorial ("Add maps to a layout"),
Penn State GEOG 486, the Ordnance Survey cartographic design guide, the Alaska DGGS "Cartographic design
guidelines" report (RI 2021-2), the State of Oregon cartography best practices, ISO 5457 (sheet margins and
title blocks) and Axis Maps' cartography guide. In short: the map is the largest thing on the page and the
title the second; 10 to 12.7 mm margins on A4; a title of 20 to 24 pt, body and legend 8 to 9 pt, credits 6 to
7 pt and nothing under 6 pt; no more than two typefaces; no box around every element; a legend without the
word "Legend"; a simple scale line with round numbers; a north arrow under half an inch; a locator map
between one eighth and one sixteenth of the main map.
