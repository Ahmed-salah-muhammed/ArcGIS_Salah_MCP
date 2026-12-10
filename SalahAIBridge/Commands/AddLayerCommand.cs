using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>add_layer</c> — params <c>{ path, map? }</c> → <c>{ added, map }</c>. Adds a
    /// dataset from disk (feature class, shapefile, raster, layer file, service
    /// URL …) to the active (or named) map.
    /// </summary>
    public sealed class AddLayerCommand : ICommand
    {
        public Task<object> ExecuteAsync(JsonElement @params) =>
            QueuedTask.Run<object>(() =>
            {
                string path = ParamUtil.GetString(@params, "path")
                    ?? throw new ArgumentException("add_layer requires 'path'.");

                var map = MapUtil.ResolveMap(ParamUtil.GetString(@params, "map"));

                // A path on disk is normalised first: "C:/data\\x.gdb/roads" (agents mix the two slashes) made
                // Pro answer "unsupported data type". A URL is left as it is.
                if (!path.Contains("://"))
                {
                    try { path = Path.GetFullPath(path); }
                    catch (Exception) { throw new ArgumentException($"'{path}' is not a full path or a URL."); }
                }

                Uri uri;
                try { uri = new Uri(path); }
                catch (UriFormatException)
                {
                    throw new ArgumentException($"'{path}' is not a full path or a URL.");
                }
                // A plain file that is not there: say so instead of letting the factory return nothing.
                // (A feature class inside a geodatabase is not a file, so only obvious files are checked.)
                if (uri.IsFile && Path.HasExtension(path) && !path.Contains(".gdb", StringComparison.OrdinalIgnoreCase)
                    && !path.Contains(".sde", StringComparison.OrdinalIgnoreCase) && !File.Exists(path) && !Directory.Exists(path))
                    throw new FileNotFoundException($"Nothing to add: '{path}' does not exist.");

                var layer = LayerFactory.Instance.CreateLayer(uri, map)
                    ?? throw new InvalidOperationException(
                        $"ArcGIS Pro could not make a layer from '{path}'. Check that it is a dataset Pro can read.");

                return new Dictionary<string, object>
                {
                    ["added"] = layer.Name,
                    ["type"] = layer.GetType().Name,
                    ["map"] = map.Name,
                };
            });
    }
}
