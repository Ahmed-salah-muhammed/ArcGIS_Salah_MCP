using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>export_layout</c> — params <c>{ layout, out_path, dpi? }</c> →
    /// <c>{ output, format, dpi, bytes }</c>. Exports a named layout of the open project. The format follows
    /// the extension of <c>out_path</c>: .pdf (default dpi 300), .png, .jpg, .tif, .svg (default dpi 200).
    /// The path is checked before the export and the file after it: <c>Layout.Export</c> returns nothing,
    /// so a path that could not be written used to come back as a success.
    /// </summary>
    public sealed class ExportLayoutCommand : ICommand
    {
        public Task<object> ExecuteAsync(JsonElement @params) =>
            QueuedTask.Run<object>(() =>
            {
                string layoutName = ParamUtil.GetString(@params, "layout")
                    ?? throw new ArgumentException("export_layout requires 'layout'.");
                string outPath = ParamUtil.GetString(@params, "out_path")
                    ?? throw new ArgumentException("export_layout requires 'out_path'.");
                if (!Path.IsPathRooted(outPath))
                    throw new ArgumentException($"out_path must be a full path (got '{outPath}').");
                string ext = Path.GetExtension(outPath).ToLowerInvariant();

                var items = Project.Current?.GetItems<LayoutProjectItem>().ToList()
                    ?? throw new InvalidOperationException("No project is open in ArcGIS Pro.");
                var item = items.FirstOrDefault(l => string.Equals(l.Name, layoutName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"Layout '{layoutName}' not found. Layouts: " +
                        (items.Count == 0 ? "(none)" : string.Join(", ", items.Select(l => l.Name))) + ".");

                Layout layout = item.GetLayout()
                    ?? throw new InvalidOperationException($"Could not open layout '{layoutName}'.");

                int dpi = ParamUtil.GetInt(@params, "dpi", ext == ".pdf" ? 300 : 200);
                if (dpi < 30 || dpi > 1200)
                    throw new ArgumentException("dpi must be between 30 and 1200.");

                ExportFormat format = ext switch
                {
                    ".pdf" => new PDFFormat { OutputFileName = outPath, Resolution = dpi },
                    ".png" => new PNGFormat { OutputFileName = outPath, Resolution = dpi },
                    ".jpg" or ".jpeg" => new JPEGFormat { OutputFileName = outPath, Resolution = dpi },
                    ".tif" or ".tiff" => new TIFFFormat { OutputFileName = outPath, Resolution = dpi },
                    ".svg" => new SVGFormat { OutputFileName = outPath, Resolution = dpi },
                    _ => throw new ArgumentException(
                        $"Cannot export to '{ext}'. Use a path ending in .pdf, .png, .jpg, .tif or .svg."),
                };

                string folder = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                if (!format.ValidateOutputFilePath())
                    throw new InvalidOperationException($"ArcGIS Pro cannot write to '{outPath}'.");

                DateTime before = DateTime.UtcNow.AddSeconds(-2);
                layout.Export(format);

                var file = new FileInfo(outPath);
                if (!file.Exists || file.Length == 0 || file.LastWriteTimeUtc < before)
                    throw new InvalidOperationException($"The export finished but '{outPath}' was not written.");

                return new Dictionary<string, object>
                {
                    ["output"] = outPath,
                    ["format"] = ext.TrimStart('.'),
                    ["dpi"] = dpi,
                    ["bytes"] = file.Length,
                };
            });
    }
}
