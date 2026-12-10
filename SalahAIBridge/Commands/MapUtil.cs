using System;
using System.Collections.Generic;
using System.Linq;

using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// Shared map/layer lookups for the command handlers. Every method here reads
    /// the application object model, so callers MUST already be on the Main CIM
    /// Thread (inside <c>QueuedTask.Run</c>).
    /// </summary>
    internal static class MapUtil
    {
        /// <summary>The named map, or the active view's map when <paramref name="mapName"/> is blank.</summary>
        public static Map ResolveMap(string mapName)
        {
            if (Project.Current == null)
                throw new InvalidOperationException("No project is open in ArcGIS Pro.");
            if (string.IsNullOrWhiteSpace(mapName))
            {
                var active = ActiveView()?.Map
                    ?? Project.Current.GetItems<MapProjectItem>().FirstOrDefault()?.GetMap();
                if (active == null)
                    throw new InvalidOperationException("No map is open in this project.");
                return active;
            }

            var item = Project.Current
                .GetItems<MapProjectItem>()
                .FirstOrDefault(m => string.Equals(m.Name, mapName, StringComparison.OrdinalIgnoreCase));
            if (item == null)
                throw new InvalidOperationException(
                    $"Map '{mapName}' not found. Maps: " +
                    string.Join(", ", Project.Current.GetItems<MapProjectItem>().Select(m => m.Name)) + ".");
            return item.GetMap();
        }

        /// <summary>
        /// The active map view, or null. Seen live: after a geoprocessing tool ran, the focus was on another
        /// pane, <c>MapView.Active</c> was null and every command failed with "No active map view" although
        /// the map was open; <see cref="ResolveMap"/> therefore falls back to the project's first map.
        /// The panes are NOT searched for another view here: this runs on the MCT, and reading
        /// FrameworkApplication.Panes from it left Pro not responding (tried in 0.1.7's development).
        /// </summary>
        public static MapView ActiveView() => MapView.Active;

        /// <summary>"Group/Sub group/Layer": how a layer is told apart from another of the same name.</summary>
        public static string PathOf(Layer layer)
        {
            var parts = new List<string> { layer.Name };
            var parent = layer.Parent as Layer;
            while (parent != null)
            {
                parts.Insert(0, parent.Name);
                parent = parent.Parent as Layer;
            }
            return string.Join("/", parts);
        }

        /// <summary>
        /// The layer called <paramref name="name"/> (or addressed by its "Group/Layer" path). Two layers of the
        /// same name are refused instead of silently taking the first: an edit or a delete would otherwise land
        /// on whichever comes first in the Contents pane.
        /// </summary>
        public static Layer FindLayer(Map map, string name)
        {
            var all = map.GetLayersAsFlattenedList();
            var hits = all.Where(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0)
                hits = all.Where(l => string.Equals(PathOf(l), name.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0)
                throw new InvalidOperationException($"Layer '{name}' not found in map '{map.Name}'.");
            if (hits.Count > 1)
                throw new InvalidOperationException(
                    $"{hits.Count} layers are named '{name}' in map '{map.Name}'. Say which one by its path: " +
                    string.Join(" | ", hits.Select(PathOf)) + ". (If the paths are the same too, rename one of the layers.)");
            return hits[0];
        }

        public static FeatureLayer FindFeatureLayer(Map map, string name)
        {
            if (FindLayer(map, name) is FeatureLayer fl)
                return fl;
            throw new InvalidOperationException($"Layer '{name}' is not a feature layer.");
        }

        /// <summary>Serialize an envelope to the {xmin,ymin,xmax,ymax,wkid} shape used in replies.</summary>
        public static Dictionary<string, object> ExtentDict(Envelope e) => new()
        {
            ["xmin"] = e.XMin,
            ["ymin"] = e.YMin,
            ["xmax"] = e.XMax,
            ["ymax"] = e.YMax,
            ["wkid"] = e.SpatialReference?.Wkid,
        };
    }
}
