using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Core.Data;
using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>zoom_to</c> — params <c>{ layer, selection?, map? }</c> → <c>{ layer, map, extent }</c>.
    /// Zooms a view of the map to a layer of any type, or to that layer's current selection when
    /// <c>selection</c> is true. When no map view is active (a layout or a table is in front) the
    /// first open view of the map is used.
    /// </summary>
    public sealed class ZoomToCommand : ICommand
    {
        public async Task<object> ExecuteAsync(JsonElement @params)
        {
            string layerName = ParamUtil.GetString(@params, "layer")
                ?? throw new ArgumentException("zoom_to requires 'layer'.");
            bool selection = ParamUtil.GetBool(@params, "selection");
            string mapName = ParamUtil.GetString(@params, "map");

            // The open map views are read on the UI thread (reading the panes from the MCT hung Pro once).
            List<MapView> views = await FrameworkApplication.Current.Dispatcher.InvokeAsync(() =>
                FrameworkApplication.Panes.OfType<IMapPane>().Select(p => p.MapView).Where(v => v != null).ToList());

            return await QueuedTask.Run<object>(() =>
            {
                var map = MapUtil.ResolveMap(mapName);
                var mapView = MapView.Active?.Map == map ? MapView.Active : views.FirstOrDefault(v => v.Map == map);
                if (mapView == null)
                    throw new InvalidOperationException(
                        $"Map '{map.Name}' has no open view to zoom. Open the map in ArcGIS Pro first.");
                var layer = MapUtil.FindLayer(map, layerName);

                Envelope extent;
                if (selection)
                {
                    var fl = layer as FeatureLayer
                        ?? throw new InvalidOperationException($"Layer '{layerName}' is not a feature layer.");
                    extent = SelectionExtent(fl, layerName);
                }
                else
                {
                    extent = layer is BasicFeatureLayer bfl ? bfl.QueryExtent() : layer.QueryExtent();
                }

                if (extent == null || extent.IsEmpty || double.IsNaN(extent.XMin) || double.IsNaN(extent.YMin))
                    throw new InvalidOperationException($"Layer '{layer.Name}' has nothing to zoom to (it is empty).");

                if (!mapView.ZoomTo(extent, TimeSpan.FromSeconds(1.0)))
                    throw new InvalidOperationException($"ArcGIS Pro could not zoom the view of map '{map.Name}'.");

                return new Dictionary<string, object>
                {
                    ["layer"] = layer.Name,
                    ["map"] = map.Name,
                    ["extent"] = MapUtil.ExtentDict(extent),
                };
            });
        }

        /// <summary>Union the geometries of the layer's currently selected features.</summary>
        private static Envelope SelectionExtent(FeatureLayer fl, string layerName)
        {
            var sel = fl.GetSelection();
            if (sel == null || sel.GetCount() == 0)
                throw new InvalidOperationException($"Layer '{layerName}' has no selected features.");

            var qf = new QueryFilter { ObjectIDs = sel.GetObjectIDs() };
            Envelope env = null;
            using (var cursor = fl.Search(qf))
            {
                while (cursor.MoveNext())
                    using (var feat = cursor.Current as Feature)
                    {
                        var shape = feat?.GetShape();
                        if (shape == null || shape.IsEmpty) continue;
                        env = env == null ? shape.Extent : env.Union(shape.Extent);
                    }
            }

            return env ?? throw new InvalidOperationException("Could not compute the selection extent.");
        }
    }
}
