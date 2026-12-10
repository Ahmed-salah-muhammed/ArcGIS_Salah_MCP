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

namespace SalahAIBridge
{
    /// <summary>
    /// "Create Web App" and "Create Dashboard": one wizard, two generators. It asks for the web map (or
    /// layers), GENERATES the static ArcGIS Maps SDK for JavaScript app with the same Python generator the
    /// MCP tool <c>webapp_create</c> uses (stdin JSON → SALAH_RESULT), and previews it on 127.0.0.1 so the
    /// user sees the app before deploying it with "Deploy Web App".
    ///
    /// The two buttons used to be two files, one an 80 % copy of the other.
    /// </summary>
    internal static class WebAppWizard
    {
        private static readonly string[] Basemaps =
        {
            "topo-vector", "streets-vector", "satellite", "hybrid", "gray-vector", "dark-gray-vector", "osm",
        };

        // generator id -> what the user reads
        private static readonly (string id, string caption, bool app, bool dashboard)[] Widgets =
        {
            ("legend", "Legend", true, true), ("layerList", "Layer list", true, true),
            ("search", "Search", false, true), ("basemapGallery", "Basemap gallery", false, false),
            ("home", "Home button", true, true),
        };

        private sealed class Input
        {
            public string Title, WebmapId, Basemap, OutDir, CategoryField;
            public List<string> LayerItemIds = new();
            public List<string> Widgets = new();
            public List<string> ValueFields = new();
            public int Port;
        }

        private static bool _busy;

        public static async Task RunAsync(bool dashboard)
        {
            string what = dashboard ? "dashboard" : "web app";
            string title = dashboard ? "Salah MCP — Create Dashboard" : "Salah MCP — Create Web App";
            if (_busy)
            {
                Ui.Info("A web app is already being generated. Wait for it to finish.", title);
                return;
            }
            try
            {
                var (home, portalUrl) = await QueuedTask.Run(() =>
                    (Project.Current?.HomeFolderPath,
                     ArcGISPortalManager.Current?.GetActivePortal()?.PortalUri?.ToString()));

                string folderName = dashboard ? "dashboard-build" : "webapp-build";
                string defaultDir = Environment.GetEnvironmentVariable("ARCGIS_WEBAPP_OUT");
                if (string.IsNullOrWhiteSpace(defaultDir))
                    defaultDir = Path.Combine(
                        !string.IsNullOrEmpty(home) ? home : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        folderName);

                var input = ShowWizard(dashboard, title, defaultDir, portalUrl);
                if (input == null) return;

                using var cts = new CancellationTokenSource();
                var progress = new ProgressWindow(title, $"Generating the {what}…", cts.Cancel);
                ProPython.Result res;
                _busy = true;
                try
                {
                    object payload = dashboard
                        ? new
                        {
                            title = input.Title, webmap_id = input.WebmapId, layer_item_ids = input.LayerItemIds,
                            out_dir = input.OutDir, basemap = input.Basemap, widgets = input.Widgets,
                            portal_url = portalUrl, category_field = input.CategoryField, value_fields = input.ValueFields,
                        }
                        : new
                        {
                            title = input.Title, webmap_id = input.WebmapId, layer_item_ids = input.LayerItemIds,
                            out_dir = input.OutDir, basemap = input.Basemap, widgets = input.Widgets,
                            portal_url = portalUrl,
                        };
                    res = await ProPython.RunModuleAsync(
                        dashboard ? "arcgis_pro_salah_mcp.webapp.dashboard" : "arcgis_pro_salah_mcp.webapp.generator",
                        payload, progress.Report, cts.Token);
                }
                finally
                {
                    _busy = false;
                    progress.Close();
                }

                if (res.Cancelled) return;
                if (!res.Ok)
                {
                    Ui.Error($"The {what} could not be generated.",
                        res.Details == null ? res.Error : res.Error + "\n\n" + res.Details, title);
                    return;
                }

                string outDir = res.Data.ValueKind == JsonValueKind.Object &&
                                res.Data.TryGetProperty("output_dir", out var od) && od.ValueKind == JsonValueKind.String
                    ? od.GetString() : input.OutDir;
                Session.LastOutputDir = outDir;
                Session.LastAppKind = what;

                string url;
                try { url = PreviewServer.Start(outDir, input.Port); }
                catch (Exception ex)
                {
                    Ui.Error($"The {what} was generated in\n{outDir}\nbut the local preview could not start.", ex.Message, title);
                    return;
                }

                AppRequest.Set(dashboard ? "dashboard" : "web_app", JsonSerializer.Serialize(new
                {
                    title = input.Title, output_dir = outDir, preview_url = url,
                    webmap_id = input.WebmapId, layer_item_ids = input.LayerItemIds, portal_url = portalUrl,
                }));

                Ui.OpenUrl(url);
                ShowPreviewWindow(title, what, url, outDir);
            }
            catch (Exception ex)
            {
                Ui.Error($"The {what} could not be created.", ex.Message, title);
            }
        }

        private static Input ShowWizard(bool dashboard, string title, string defaultDir, string portalUrl)
        {
            string key = dashboard ? "dashboard." : "app.";
            var panel = new StackPanel();

            panel.Children.Add(Ui.Label(
                dashboard
                    ? "Build an interactive dashboard (map, live indicators, a category breakdown) and preview it on this computer."
                    : "Generate a static web app and preview it on this computer before deploying it.",
                12, muted: true, margin: new Thickness(0, 0, 0, 14)));

            panel.Children.Add(Ui.Label(dashboard ? "Dashboard title" : "App title", margin: new Thickness(0, 0, 0, 4)));
            var titleBox = Ui.Input(Session.Recall(key + "title", dashboard ? "ArcGIS Dashboard" : "ArcGIS Web App"));
            panel.Children.Add(titleBox);

            panel.Children.Add(Ui.Label(
                dashboard ? "Web map (its first feature layer drives the indicators)" : "Web map",
                margin: new Thickness(0, 12, 0, 4)));
            var webmapBox = Ui.Input(Session.LastWebMapId ?? Session.Recall(key + "webmap", ""),
                "The item id of a web map, or the address of its item page. Publish fills it in when it creates a web map.");
            panel.Children.Add(webmapBox);

            panel.Children.Add(Ui.Label(
                dashboard ? "…or hosted layers (item ids or addresses; the first one is the main layer)"
                          : "…or hosted layers (item ids or addresses, separated by commas)",
                11, muted: true, margin: new Thickness(0, 6, 0, 4)));
            var layersBox = Ui.Input(Session.LastWebMapId == null && Session.LastLayerItemIds.Count > 0
                ? string.Join(", ", Session.LastLayerItemIds) : Session.Recall(key + "layers", ""));
            panel.Children.Add(layersBox);

            panel.Children.Add(Ui.Label("Basemap", margin: new Thickness(0, 12, 0, 4)));
            int basemapIndex = Math.Max(0, Array.IndexOf(Basemaps, Session.Recall(key + "basemap", Basemaps[0])));
            var basemapBox = Ui.Combo(Basemaps, basemapIndex);
            basemapBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(basemapBox);

            TextBox catBox = null, valBox = null;
            if (dashboard)
            {
                panel.Children.Add(Ui.Label("Category field (optional: one is chosen from the data when left empty)",
                    11, muted: true, margin: new Thickness(0, 12, 0, 4)));
                catBox = Ui.Input(Session.Recall(key + "category", ""));
                panel.Children.Add(catBox);
                panel.Children.Add(Ui.Label("Number fields for the indicators (optional, separated by commas)",
                    11, muted: true, margin: new Thickness(0, 8, 0, 4)));
                valBox = Ui.Input(Session.Recall(key + "values", ""));
                panel.Children.Add(valBox);
            }

            panel.Children.Add(Ui.Label(dashboard ? "Map tools" : "Tools", margin: new Thickness(0, 12, 0, 6)));
            var widgetBoxes = new List<CheckBox>();
            var widgetRow = new WrapPanel();
            string remembered = Session.Recall(key + "widgets", null);
            foreach (var (id, caption, app, dash) in Widgets)
            {
                bool on = remembered != null ? remembered.Split(',').Contains(id) : (dashboard ? dash : app);
                var cb = Ui.Check(caption, on);
                cb.Tag = id;
                cb.Margin = new Thickness(0, 0, 14, 4);
                widgetBoxes.Add(cb);
                widgetRow.Children.Add(cb);
            }
            panel.Children.Add(widgetRow);

            panel.Children.Add(Ui.Label("Output folder", margin: new Thickness(0, 12, 0, 4)));
            var (dirRow, dirBox) = Ui.FolderRow(Session.Recall(key + "dir", defaultDir));
            panel.Children.Add(dirRow);

            panel.Children.Add(Ui.Label("Preview port", margin: new Thickness(0, 12, 0, 4)));
            var portBox = Ui.Input(Session.Recall(key + "port", dashboard ? "5501" : "5500"),
                "The preview is served on this computer only. If the port is taken, a free one is used.");
            portBox.Width = 90;
            portBox.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(portBox);

            panel.Children.Add(Ui.Label(
                "The app reads the items from " + (string.IsNullOrEmpty(portalUrl) ? "ArcGIS Online" : portalUrl) +
                ". Items that are not shared with everyone ask each visitor to sign in.",
                11, muted: true, margin: new Thickness(0, 12, 0, 0)));

            var create = Ui.Primary("Create and preview", 170);
            var cancel = Ui.Secondary("Cancel", 90, isCancel: true);
            panel.Children.Add(Ui.Buttons(create, cancel));

            var window = Ui.Dialog(title, panel, 500, 780);

            Input result = null;
            create.Click += (_, _) =>
            {
                string appTitle = titleBox.Text?.Trim();
                if (string.IsNullOrWhiteSpace(appTitle))
                {
                    Ui.Warn("Give it a title.", title);
                    titleBox.Focus();
                    return;
                }
                string webmap = Ui.ItemId(webmapBox.Text);
                if (!string.IsNullOrWhiteSpace(webmapBox.Text) && webmap == null)
                {
                    Ui.Warn("The web map is not an item id.\n\nAn item id is the 32 letters and digits at the end of the " +
                            "item's address, for example 4b2c1f0e9d8a7b6c5d4e3f2a1b0c9d8e. You can paste the whole address.", title);
                    webmapBox.Focus();
                    return;
                }
                var layerIds = Ui.ItemIds(layersBox.Text);
                if (!string.IsNullOrWhiteSpace(layersBox.Text) && layerIds.Count == 0)
                {
                    Ui.Warn("No item id was found in the hosted layers box (an item id is 32 letters and digits).", title);
                    layersBox.Focus();
                    return;
                }
                if (webmap == null && layerIds.Count == 0)
                {
                    Ui.Warn("Give a web map or at least one hosted layer.", title);
                    webmapBox.Focus();
                    return;
                }
                if (!int.TryParse(portBox.Text?.Trim(), out int port) || port < 1024 || port > 65535)
                {
                    Ui.Warn("The preview port must be a number between 1024 and 65535.", title);
                    portBox.Focus();
                    return;
                }
                string dir = dirBox.Text?.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathRooted(dir))
                {
                    Ui.Warn("Choose the folder the app is written to (a full path).", title);
                    dirBox.Focus();
                    return;
                }
                if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any() &&
                    !File.Exists(Path.Combine(dir, "config.js")))
                {
                    if (!Ui.Confirm($"\"{dir}\" already contains other files. The app's files (index.html, config.js, " +
                                    "its script) will be written next to them, and Deploy Web App pushes the WHOLE " +
                                    "folder.\n\nUse this folder anyway?", title))
                        return;
                }

                var widgets = widgetBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
                result = new Input
                {
                    Title = appTitle,
                    WebmapId = webmap,
                    LayerItemIds = layerIds,
                    Basemap = basemapBox.SelectedItem as string ?? Basemaps[0],
                    Widgets = widgets,
                    OutDir = dir,
                    Port = port,
                    CategoryField = string.IsNullOrWhiteSpace(catBox?.Text) ? null : catBox.Text.Trim(),
                    ValueFields = (valBox?.Text ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim()).Where(s => s.Length > 0).ToList(),
                };
                Session.Remember(key + "title", appTitle);
                Session.Remember(key + "webmap", webmap);
                Session.Remember(key + "layers", string.Join(", ", layerIds));
                Session.Remember(key + "basemap", result.Basemap);
                Session.Remember(key + "widgets", string.Join(",", widgets));
                Session.Remember(key + "dir", dir);
                Session.Remember(key + "port", port.ToString());
                if (dashboard)
                {
                    Session.Remember(key + "category", result.CategoryField);
                    Session.Remember(key + "values", string.Join(", ", result.ValueFields));
                }
                window.DialogResult = true;
            };

            window.ShowDialog();
            return result;
        }

        /// <summary>Modeless: the browser has just taken the focus, and a modal window behind it made Pro look frozen.</summary>
        private static void ShowPreviewWindow(string title, string what, string url, string outputDir)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Label($"The {what} was generated and is open in your browser.", 13,
                margin: new Thickness(0, 0, 0, 10)));
            panel.Children.Add(Ui.Link(url, () => Ui.OpenUrl(url), 13, new Thickness(0, 0, 0, 8)));
            panel.Children.Add(Ui.Label("Folder", 11, muted: true));
            panel.Children.Add(Ui.Copyable(outputDir));
            panel.Children.Add(Ui.Label(
                "Happy with it? \"Deploy Web App\" on the ribbon pushes this folder to GitHub. The preview runs only " +
                "while ArcGIS Pro is open.", 12, muted: true, margin: new Thickness(0, 12, 0, 0)));

            var open = Ui.Primary("Open in browser", 150);
            var folder = Ui.Secondary("Open folder", 110);
            var stop = Ui.Secondary("Stop preview", 110);
            var close = Ui.Secondary("Close", 80, isCancel: true);
            panel.Children.Add(Ui.Buttons(open, folder, stop, close));

            var window = Ui.Dialog(title.Replace("Create", "Preview of the"), panel, 560);
            open.Click += (_, _) => Ui.OpenUrl(url);
            folder.Click += (_, _) => Ui.OpenFolder(outputDir);
            stop.Click += (_, _) => { PreviewServer.Stop(); window.Close(); };
            close.Click += (_, _) => window.Close();
            window.Show();
        }
    }
}
