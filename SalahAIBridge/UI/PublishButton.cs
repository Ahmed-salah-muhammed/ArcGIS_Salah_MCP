using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_PublishBtn — pick feature layers of the ACTIVE map and publish them to the signed-in ArcGIS
    /// Online / Enterprise portal as hosted feature, tile or vector tile layers, into a folder, with
    /// data-derived metadata and an optional web map. No agent required.
    ///
    /// The Pro .NET SDK has no managed publish API, so the work runs in Pro's Python (<see cref="ProPython"/>):
    /// arcpy sharing (getWebLayerSharingDraft → StageService → UploadServiceDefinition) with the item
    /// summary / description / tags from each layer's geometry, feature count and fields; the optional web
    /// map is written with the ArcGIS API for Python (GIS("pro")). Prerequisites: signed in, project saved.
    ///
    /// What changed after a review of what could go wrong for a user:
    /// the layer is taken from the map the user is looking at (the first layer of that name in ANY map of the
    /// project used to be published); an item of the same name is only replaced when the user ticks the box
    /// for it (a re-publish as Vector Tile used to delete every item of that title, whatever its type); the
    /// item ids come back, are shown as links and prefill Create Web App; the publish can be cancelled; and
    /// names outside the machine's code page (Arabic) no longer break the first progress line.
    /// </summary>
    internal class PublishButton : ArcGIS.Desktop.Framework.Contracts.Button
    {
        private const string Title = "Salah MCP — Publish";
        private static bool _busy;

        private sealed class LayerRow
        {
            public string Name, Display;
            public int Occurrence;                 // which of the layers of this name in the map (0-based)
        }

        private sealed class Ctx
        {
            public string User, PortalUrl, ProjectPath, MapName;
            public bool HasEdits;
            public List<LayerRow> Layers = new();
        }

        private sealed class LayerSpec
        {
            public string Name, Type = "FEATURE";  // FEATURE | TILE | VECTOR_TILE
            public int Occurrence;
        }

        private sealed class Choice
        {
            public List<LayerSpec> Layers = new();
            public string Folder;
            public bool MakeWebMap, Overwrite;
        }

        protected override async void OnClick()
        {
            if (_busy)
            {
                Ui.Info("A publish is already running. Wait for it to finish, or cancel it in its window.", Title);
                return;
            }
            try
            {
                var ctx = await QueuedTask.Run(() =>
                {
                    var portal = ArcGISPortalManager.Current?.GetActivePortal();
                    var map = MapView.Active?.Map;
                    var rows = new List<LayerRow>();
                    if (map != null)
                    {
                        var layers = map.GetLayersAsFlattenedList().OfType<FeatureLayer>().ToList();
                        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var layer in layers)
                        {
                            seen.TryGetValue(layer.Name, out int n);
                            seen[layer.Name] = n + 1;
                            int same = layers.Count(l => l.Name == layer.Name);
                            // two layers of one name: their group path, and their order in the Contents pane
                            rows.Add(new LayerRow
                            {
                                Name = layer.Name,
                                Occurrence = n,
                                Display = same > 1
                                    ? $"{Commands.MapUtil.PathOf(layer)}  ({n + 1} of {same} with this name)"
                                    : layer.Name,
                            });
                        }
                    }
                    return new Ctx
                    {
                        User = portal?.GetSignOnUsername(),
                        PortalUrl = portal?.PortalUri?.ToString(),
                        ProjectPath = Project.Current?.Path,
                        MapName = map?.Name,
                        HasEdits = Project.Current?.HasEdits ?? false,
                        Layers = rows,
                    };
                });

                if (string.IsNullOrEmpty(ctx.User))
                {
                    Ui.Warn("Sign in to ArcGIS Online or your portal first (top right of ArcGIS Pro).", Title);
                    return;
                }
                if (ctx.MapName == null)
                {
                    Ui.Warn("Click the map you want to publish from first: no map view is active.", Title);
                    return;
                }
                if (ctx.Layers.Count == 0)
                {
                    Ui.Warn($"The map \"{ctx.MapName}\" has no feature layers to publish.", Title);
                    return;
                }
                if (string.IsNullOrEmpty(ctx.ProjectPath) || !File.Exists(ctx.ProjectPath))
                {
                    Ui.Warn("Save the project first (Project > Save): the layers are published from the saved project.", Title);
                    return;
                }

                var choice = ShowPublishDialog(ctx);
                if (choice == null) return;

                if (ctx.HasEdits && !Ui.Confirm(
                        "There are unsaved edits. Only saved data is published: the edits you have not saved will " +
                        "not be in the published layers.\n\nPublish anyway?", Title))
                    return;

                // The script reads the .aprx from disk, so what is not saved is not published.
                bool saved;
                try { saved = await Project.Current.SaveAsync(); }
                catch { saved = false; }
                if (!saved)
                {
                    Ui.Warn("The project could not be saved, so the latest changes would not be published. " +
                            "Save it yourself (Project > Save) and publish again.", Title);
                    return;
                }

                using var cts = new CancellationTokenSource();
                var progress = new ProgressWindow(Title + " (you can keep working)", "Starting…", cts.Cancel);
                ProPython.Result res;
                _busy = true;
                try
                {
                    string script = Path.Combine(Path.GetTempPath(), "salah_mcp_publish.py");
                    File.WriteAllText(script, PublishScript, new System.Text.UTF8Encoding(false));
                    res = await ProPython.RunScriptAsync(script, new
                    {
                        aprx = ctx.ProjectPath,
                        map = ctx.MapName,
                        folder = choice.Folder,
                        make_webmap = choice.MakeWebMap,
                        overwrite = choice.Overwrite,
                        layers = choice.Layers.Select(l => new { name = l.Name, type = l.Type, occurrence = l.Occurrence }),
                    }, progress.Report, cts.Token);
                }
                finally
                {
                    _busy = false;
                    progress.Close();
                }

                if (res.Cancelled)
                {
                    Ui.Info("The publish was cancelled. A layer that was already uploading may still appear in your content.", Title);
                    return;
                }
                if (!res.Ok)
                {
                    Ui.Error("The layers could not be published.",
                        res.Details == null ? res.Error : res.Error + "\n\n" + res.Details, Title);
                    return;
                }

                ShowResults(ctx, choice, res.Data, progress.WasHidden);
            }
            catch (Exception ex)
            {
                Ui.Error("Publishing failed.", ex.Message, Title);
            }
        }

        // ---------------------------------------------------------------------
        //  The dialog
        // ---------------------------------------------------------------------
        private static Choice ShowPublishDialog(Ctx ctx)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Label($"Publish layers of the map \"{ctx.MapName}\" to {ctx.PortalUrl}  as {ctx.User}",
                12, muted: true, margin: new Thickness(0, 0, 0, 12)));

            panel.Children.Add(Ui.Label("Folder (created if it does not exist)", margin: new Thickness(0, 0, 0, 4)));
            var folderBox = Ui.Input(Session.Recall("publish.folder", "Salah MCP"));
            panel.Children.Add(folderBox);

            var selectAll = Ui.Check("Select all");
            selectAll.Foreground = Ui.Muted;
            selectAll.Margin = new Thickness(0, 12, 0, 6);
            var setAll = Ui.Combo(new[] { "Set every type to…", "Feature", "Tile", "Vector Tile" }, 0, 150);
            setAll.ToolTip = "Feature: an editable hosted feature layer.\n" +
                             "Tile: pre-drawn raster tiles (fast, not editable; caching may cost credits on ArcGIS Online).\n" +
                             "Vector Tile: vector tiles styled in the browser (sharp at any zoom).";
            var header = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(setAll, Dock.Right);
            header.Children.Add(setAll);
            header.Children.Add(selectAll);
            panel.Children.Add(header);

            // Each row = [checkbox: layer name] ............... [type]. The type per row is what makes
            // publishing layers as different types in one go possible.
            var rows = new List<(CheckBox cb, ComboBox combo, LayerRow layer)>();
            var list = new StackPanel();
            foreach (var layer in ctx.Layers)
            {
                var cb = Ui.Check(layer.Display, tooltip: layer.Display);
                var combo = Ui.Combo(new[] { "Feature", "Tile", "Vector Tile" }, 0, 110);
                var row = new DockPanel { Margin = new Thickness(2, 3, 2, 3) };
                DockPanel.SetDock(combo, Dock.Right);
                row.Children.Add(combo);
                row.Children.Add(cb);              // fills the width left of the type
                rows.Add((cb, combo, layer));
                list.Children.Add(row);
            }
            selectAll.Checked += (_, _) => rows.ForEach(r => r.cb.IsChecked = true);
            selectAll.Unchecked += (_, _) => rows.ForEach(r => r.cb.IsChecked = false);
            setAll.SelectionChanged += (_, _) =>
            {
                if (setAll.SelectedIndex <= 0) return;
                string type = (string)setAll.SelectedItem;
                rows.ForEach(r => r.combo.SelectedItem = type);
                setAll.SelectedIndex = 0;
            };

            panel.Children.Add(new Border
            {
                Background = Ui.InputBg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(8), MaxHeight = 240,
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
            });

            var makeMap = Ui.Check("Create a web map of these layers in the folder", Session.Recall("publish.webmap", "") == "1");
            makeMap.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(makeMap);

            var overwrite = Ui.Check("Replace items of the same name that I already own", false,
                "Off: a layer whose name already exists in your content is not published, and the result says so.\n" +
                "On: the existing hosted layer of that name is overwritten (Feature) or deleted and published again " +
                "(Tile, Vector Tile). Edits made online to the old layer are lost.");
            overwrite.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(overwrite);

            panel.Children.Add(Ui.Label(
                "The project is saved first. The items are published private: share them from the portal.",
                11, muted: true, margin: new Thickness(0, 12, 0, 0)));

            var start = Ui.Primary("Publish", 120);
            var cancel = Ui.Secondary("Cancel", 90, isCancel: true);
            panel.Children.Add(Ui.Buttons(start, cancel));

            var window = Ui.Dialog("Salah MCP — Publish layers", panel, 480);

            static string Code(string display) =>
                display == "Tile" ? "TILE" : display == "Vector Tile" ? "VECTOR_TILE" : "FEATURE";

            Choice choice = null;
            start.Click += (_, _) =>
            {
                var picked = rows.Where(r => r.cb.IsChecked == true)
                    .Select(r => new LayerSpec
                    {
                        Name = r.layer.Name,
                        Occurrence = r.layer.Occurrence,
                        Type = Code((string)r.combo.SelectedItem ?? "Feature"),
                    })
                    .ToList();
                if (picked.Count == 0)
                {
                    Ui.Warn("Tick at least one layer to publish.", Title);
                    return;
                }
                string folder = string.IsNullOrWhiteSpace(folderBox.Text) ? "Salah MCP" : folderBox.Text.Trim();
                if (folder.IndexOfAny(new[] { '/', '\\', '<', '>' }) >= 0)
                {
                    Ui.Warn("A folder name cannot contain / \\ < or >.", Title);
                    folderBox.Focus();
                    return;
                }
                if (overwrite.IsChecked == true && !Ui.Confirm(
                        "Items of the same name that you already own will be replaced, and edits made online to " +
                        "them are lost.\n\nReplace them?", Title))
                    return;
                choice = new Choice
                {
                    Layers = picked,
                    Folder = folder,
                    MakeWebMap = makeMap.IsChecked == true,
                    Overwrite = overwrite.IsChecked == true,
                };
                Session.Remember("publish.folder", folder);
                Session.Remember("publish.webmap", choice.MakeWebMap ? "1" : "0");
                window.DialogResult = true;
            };
            window.ShowDialog();
            return choice;
        }

        // ---------------------------------------------------------------------
        //  The result: what was published, with links, and what to do next
        // ---------------------------------------------------------------------
        private static void ShowResults(Ctx ctx, Choice choice, JsonElement data, bool wasHidden)
        {
            var results = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("results", out var r) &&
                          r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().ToList() : new List<JsonElement>();
            string Str(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            int ok = results.Count(e => e.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True);
            string portal = (ctx.PortalUrl ?? "https://www.arcgis.com/").TrimEnd('/');

            var panel = new StackPanel();
            panel.Children.Add(Ui.Label($"{ok} of {results.Count} published into the folder \"{choice.Folder}\"", 13,
                bold: true, margin: new Thickness(0, 0, 0, 10)));

            string webMapId = null;
            var layerIds = new List<string>();
            foreach (var e in results)
            {
                bool good = e.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
                string name = Str(e, "layer") ?? "(layer)";
                string id = Str(e, "item_id");
                bool isMap = Str(e, "kind") == "webmap";

                var line = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                var head = new TextBlock { FontFamily = Ui.Font, FontSize = 13, TextWrapping = TextWrapping.Wrap };
                head.Inlines.Add(new System.Windows.Documents.Run(good ? "✓  " : "✗  ") { Foreground = good ? Ui.Good : Ui.Bad });
                head.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = Ui.Text });
                line.Children.Add(head);
                string detail = good ? MetaToString(e) : Str(e, "error");
                if (!string.IsNullOrWhiteSpace(detail))
                    line.Children.Add(Ui.Label(detail, 11.5, muted: true, margin: new Thickness(22, 1, 0, 0)));
                if (good && id != null)
                {
                    string url = $"{portal}/home/item.html?id={id}";
                    line.Children.Add(Ui.Link("Open the item", () => Ui.OpenUrl(url), 11.5, new Thickness(22, 1, 0, 0)));
                    if (isMap) webMapId = id;
                    else if (Str(e, "published_as") != "TILE") layerIds.Add(id);
                }
                panel.Children.Add(line);
            }

            if (webMapId != null) Session.LastWebMapId = webMapId;
            if (layerIds.Count > 0) Session.LastLayerItemIds = layerIds;
            if (webMapId != null || layerIds.Count > 0)
                panel.Children.Add(Ui.Label(
                    (webMapId != null ? "The web map" : "These layers") +
                    " will be filled in for you in Create Web App and Create Dashboard.",
                    12, muted: true, margin: new Thickness(0, 6, 0, 0)));

            AppRequest.Set("publish", JsonSerializer.Serialize(new
            {
                portal = ctx.PortalUrl, folder = choice.Folder, map = ctx.MapName, webmap_id = webMapId,
                layer_item_ids = layerIds, results,
            }));

            var close = Ui.Primary("Close", 90);
            panel.Children.Add(Ui.Buttons(close));
            var window = Ui.Dialog(Title, panel, 520, 640);
            close.Click += (_, _) => window.Close();
            if (wasHidden)
                Ui.Notify("Salah MCP — Publish finished", $"{ok} of {results.Count} published into \"{choice.Folder}\".");
            window.ShowDialog();
        }

        private static string MetaToString(JsonElement e)
        {
            if (!e.TryGetProperty("meta", out var m) || m.ValueKind != JsonValueKind.Object) return null;
            var parts = new List<string>();
            if (m.TryGetProperty("published_as", out var pa) && pa.ValueKind == JsonValueKind.String)
                parts.Add(pa.GetString() switch { "TILE" => "Tile layer", "VECTOR_TILE" => "Vector tile layer", _ => "Feature layer" });
            if (m.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.String) parts.Add(g.GetString());
            if (m.TryGetProperty("features", out var f) && f.ValueKind == JsonValueKind.Number) parts.Add($"{f.GetInt64():N0} features");
            if (m.TryGetProperty("fields", out var fl) && fl.ValueKind == JsonValueKind.Number) parts.Add($"{fl.GetInt32()} fields");
            if (m.TryGetProperty("crs", out var c) && c.ValueKind == JsonValueKind.String) parts.Add(c.GetString());
            if (m.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String) parts.Add(t.GetString());
            if (m.TryGetProperty("layers", out var ly) && ly.ValueKind == JsonValueKind.Number) parts.Add($"{ly.GetInt32()} layers");
            return string.Join(" · ", parts);
        }

        // arcpy sharing + (optional) ArcGIS API web map. Reads its request as JSON on stdin, prints
        // SALAH_PROGRESS:<text> while it works and ONE SALAH_RESULT:<json> line at the end.
        private const string PublishScript =
"""
import json, os, re, shutil, sys, tempfile, time

def emit(msg):
    print("SALAH_PROGRESS:" + msg, flush=True)

def finish(results, **extra):
    data = {"results": results}
    data.update(extra)
    print("SALAH_RESULT:" + json.dumps({"ok": True, "data": data}), flush=True)

def fail(message):
    print("SALAH_RESULT:" + json.dumps({"ok": False, "error": message}), flush=True)
    sys.exit(0)

try:
    request = json.loads(sys.stdin.read().lstrip(chr(0xFEFF)) or "{}")
except Exception as exc:
    fail("bad request: %s" % exc)

aprx_path = request.get("aprx")
map_name = request.get("map")
folder = request.get("folder") or "Salah MCP"
make_webmap = bool(request.get("make_webmap"))
overwrite = bool(request.get("overwrite"))
layer_specs = []
for spec in request.get("layers") or []:
    kind = str(spec.get("type") or "FEATURE").upper()
    if kind not in ("FEATURE", "TILE", "VECTOR_TILE"):
        kind = "FEATURE"
    layer_specs.append((spec.get("name"), kind, int(spec.get("occurrence") or 0)))

emit("Starting ArcGIS Pro's Python...")
import arcpy

# Smart, data-derived metadata lives in the installed package so it stays testable (pro/metadata.py).
# Fall back to a plain description if the package is not importable in this interpreter.
try:
    from arcgis_pro_salah_mcp.pro import metadata as _meta
except Exception:
    _meta = None

ITEM_ID = re.compile(r"\b[0-9a-f]{32}\b")
# what a re-publish may remove: hosted layers and their packages, never a web map, an app or a document
REPLACEABLE = {"Feature Service", "Vector Tile Service", "Map Service", "Service Definition",
               "Vector Tile Package", "Tile Package"}

def _op_layer(service, title, url, stype, item_id=None):
    base = {"id": service, "title": title, "visibility": True}
    if item_id:
        base["itemId"] = item_id
    u = url.rstrip("/")
    if stype == "TILE":
        base.update(layerType="ArcGISTiledMapServiceLayer", url=u)
    elif stype == "VECTOR_TILE":
        base.update(layerType="VectorTileLayer", styleUrl=u + "/resources/styles/root.json")
    else:
        base.update(layerType="ArcGISFeatureLayer", url=u + "/0")
    return base

def _describe(name, shape, all_fields, count, sr):
    if _meta is not None:
        md = _meta.build_item_metadata(name, shape, all_fields, count, sr)
        return md["summary"], md["description"], md["tags"], md["theme_label"]
    data_fields = [f for f in all_fields if f.lower() not in
                   ("objectid", "fid", "shape", "shape_length", "shape_area", "globalid")]
    flist = ", ".join(data_fields[:25]) + ("..." if len(data_fields) > 25 else "")
    summary = "%s layer - %d features - %d fields" % (shape, count, len(data_fields))
    description = ("%s feature layer with %d features and %d attribute fields (CRS: %s). "
                   "Fields: %s. Published from ArcGIS Pro by Salah MCP." %
                   (shape, count, len(data_fields), sr, flist))
    tags = ["Salah MCP", shape] + [w for w in name.replace("_", " ").split() if len(w) > 2]
    return summary, description, tags, None

# The ArcGIS API connection to the portal ArcGIS Pro is signed in to: opened only when it is needed
# (importing arcgis takes many seconds), then shared.
_GIS = None
def _gis():
    global _GIS
    if _GIS is None:
        emit("Connecting to the portal...")
        from arcgis.gis import GIS
        _GIS = GIS("pro")
    return _GIS

def _mine(service, types=None):
    gis = _gis()
    me = gis.users.me.username
    hits = gis.content.search('title:"%s" AND owner:%s' % (service, me), max_items=25)
    return [it for it in hits if it.title == service and (types is None or it.type in types)]

def _delete_existing(service):
    # Tile and vector tile drafts cannot overwrite, so the old hosted layer of that name is removed first.
    # Only hosted layers and their packages: an item of another type that happens to share the title stays.
    removed = []
    for it in _mine(service, REPLACEABLE):
        try:
            it.protect(False)
        except Exception:
            pass
        try:
            if it.delete():
                removed.append(it.type)
        except Exception:
            pass
    return removed

def _exists_hint(error, name):
    # ERROR 001398 "Service name ... already exists": the user did not ask to replace it, so it was left alone.
    low = str(error).lower()
    if "already exist" in low or "001398" in low:
        return ("A layer named '%s' is already in your content, so it was not published. Tick \"Replace items of "
                "the same name that I already own\" to replace it, or rename the layer." % name)
    return str(error).strip()

results = []
published = []

try:
    aprx = arcpy.mp.ArcGISProject(aprx_path)
except Exception as e:
    fail("The project could not be opened: %s" % e)

maps = [m for m in aprx.listMaps() if m.name == map_name] if map_name else aprx.listMaps()
if not maps:
    fail("The map '%s' is not in the saved project. Save the project and publish again." % map_name)
the_map = maps[0]

tmp = tempfile.mkdtemp(prefix="salah_mcp_publish_")
try:
    total = len(layer_specs)
    for i, (name, layer_type, occurrence) in enumerate(layer_specs, 1):
        try:
            emit("[%d/%d] Reading '%s'..." % (i, total, name))
            same = [l for l in the_map.listLayers() if l.name == name and getattr(l, "isFeatureLayer", False)]
            if not same:
                results.append({"layer": name, "ok": False,
                                "error": "This layer is not in the saved map '%s'." % the_map.name})
                continue
            lyr = same[min(occurrence, len(same) - 1)]

            # --- data-derived metadata (what the layer is) ---
            meta = {"published_as": layer_type}
            summary = "Published by Salah MCP"
            description = "Published from ArcGIS Pro by Salah MCP."
            tags = ["Salah MCP"]
            theme_label = None
            try:
                src = lyr.dataSource
                desc = arcpy.Describe(src)
                shape = getattr(desc, "shapeType", "Feature")
                sr = getattr(getattr(desc, "spatialReference", None), "name", "Unknown")
                count = int(arcpy.management.GetCount(src)[0])
                fields = arcpy.ListFields(src)
                all_fields = [f.name for f in fields]
                data_fields = [f.name for f in fields if f.type not in ("Geometry", "OID")]
                summary, description, tags, theme_label = _describe(name, shape, all_fields, count, sr)
                meta.update({"geometry": shape, "features": count, "fields": len(data_fields), "crs": sr,
                             "theme": theme_label})
            except Exception as me:
                meta["metadata_error"] = str(me)

            service = "".join(c if (c.isalnum() or c == "_") else "_" for c in name).strip("_") or "layer_%d" % i
            emit("[%d/%d] Preparing '%s' as %s..." % (i, total, name, layer_type.replace("_", " ").lower()))
            try:
                draft = the_map.getWebLayerSharingDraft("HOSTING_SERVER", layer_type, service, [lyr])
            except TypeError:
                # Some service types build from the whole map (no per-layer list).
                draft = the_map.getWebLayerSharingDraft("HOSTING_SERVER", layer_type, service)
            for attr, val in (("portalFolder", folder), ("summary", summary),
                              ("tags", ", ".join(dict.fromkeys(tags))), ("description", description)):
                try:
                    setattr(draft, attr, val)
                except Exception:
                    pass
            # overwriteExistingService is valid ONLY for Feature drafts. The attribute exists on the other
            # draft types too (so hasattr cannot tell them apart), but Publish rejects it for Tile / Vector
            # Tile with "check input parameters: 'overwriteExistingService'". Those are replaced by removing
            # the old hosted layer first, and only when the user asked for it.
            if layer_type == "FEATURE":
                try:
                    draft.overwriteExistingService = overwrite
                except Exception:
                    pass
            elif overwrite:
                removed = _delete_existing(service)
                if removed:
                    meta["replaced"] = removed

            item_id = None
            if hasattr(draft, "exportToSDDraft"):
                sddraft = os.path.join(tmp, service + ".sddraft")
                sd = os.path.join(tmp, service + ".sd")
                draft.exportToSDDraft(sddraft)
                arcpy.server.StageService(sddraft, sd)
                emit("[%d/%d] Uploading '%s' to the portal..." % (i, total, name))
                uploaded = arcpy.server.UploadServiceDefinition(sd, "My Hosted Services")
                try:
                    outputs = [str(uploaded.getOutput(k)) for k in range(uploaded.outputCount)]
                    # the hosted layer's item id is reported after the two service URLs
                    ids = [m for o in outputs[2:] for m in ITEM_ID.findall(o)]
                    item_id = ids[0] if ids else None
                except Exception:
                    item_id = None
            else:
                # Vector tile drafts have no exportToSDDraft: they publish in one step.
                emit("[%d/%d] Publishing '%s' as a vector tile layer..." % (i, total, name))
                import arcpy.sharing
                arcpy.sharing.Publish(draft)
            published.append({"name": name, "service": service, "theme": theme_label, "type": layer_type,
                              "item_id": item_id, "index": len(results)})
            results.append({"layer": name, "ok": True, "meta": meta, "item_id": item_id,
                            "published_as": layer_type, "service": service})
        except Exception as e:
            results.append({"layer": name, "ok": False, "error": _exists_hint(e, name)})

    if make_webmap and published:
        try:
            emit("Creating the web map...")
            gis = _gis()
            op_layers = []
            for p in published:
                item = None
                for _ in range(6):
                    if p.get("item_id"):
                        try:
                            item = gis.content.get(p["item_id"])
                        except Exception:
                            item = None
                    if item is None:
                        hits = _mine(p["service"])
                        want = {"FEATURE": "Feature Service", "TILE": "Map Service", "VECTOR_TILE": "Vector Tile Service"}[p["type"]]
                        item = next((it for it in hits if it.type == want), None) or next(iter(hits), None)
                    if item is not None and item.url:
                        break
                    time.sleep(2)
                if item is not None and item.url:
                    op_layers.append(_op_layer(p["service"], p["name"], item.url, p["type"], item.id))
                    results[p["index"]]["item_id"] = item.id
            if op_layers:
                webmap_json = {
                    "operationalLayers": op_layers,
                    "baseMap": {"title": "Topographic", "baseMapLayers": [
                        {"id": "basemap", "layerType": "ArcGISTiledMapServiceLayer",
                         "url": "https://services.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer"}]},
                    "spatialReference": {"wkid": 102100, "latestWkid": 3857},
                    "version": "2.27",
                }
                layer_infos = [{"name": p["name"], "theme_label": p.get("theme")} for p in published]
                wm_title = folder + " Web Map"
                if _meta is not None:
                    wm_desc = _meta.build_webmap_description(layer_infos, wm_title)
                else:
                    wm_desc = ("Web map of " + ", ".join(p["name"] for p in published) +
                               ". Created from ArcGIS Pro by Salah MCP.")
                snippet = ("Web map of " + ", ".join(p["name"] for p in published))[:250]
                try:
                    # the current API (ContentManager.add and create_folder are deprecated in arcgis 2.4)
                    from arcgis.gis import ItemProperties
                    target = gis.content.folders.get(folder) or gis.content.folders.create(folder, exist_ok=True)
                    props = ItemProperties(title=wm_title, item_type="Web Map", tags=["Salah MCP"],
                                           snippet=snippet, description=wm_desc)
                    new_item = target.add(props, text=json.dumps(webmap_json)).result()
                except Exception:
                    try:
                        gis.content.create_folder(folder)
                    except Exception:
                        pass
                    new_item = gis.content.add({"title": wm_title, "type": "Web Map", "text": json.dumps(webmap_json),
                                                "tags": "Salah MCP", "snippet": snippet, "description": wm_desc},
                                               folder=folder)
                results.append({"layer": wm_title, "kind": "webmap", "ok": True, "item_id": new_item.id,
                                "meta": {"layers": len(op_layers)}})
            else:
                results.append({"layer": "Web map", "kind": "webmap", "ok": False,
                                "error": "The published layers were not ready in the portal yet. Create the web "
                                         "map from them in a minute."})
        except Exception as e:
            results.append({"layer": "Web map", "kind": "webmap", "ok": False, "error": "web map: " + str(e)})
finally:
    shutil.rmtree(tmp, ignore_errors=True)      # the staged copies of the data do not pile up in %TEMP%

finish(results, folder=folder)
""";
    }
}
