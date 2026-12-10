using System;
using System.Linq;

using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_ZoomToActiveLayerBtn — zooms the active map to the layer selected in the Contents pane,
    /// or, when none is selected, to the first visible layer. Read-only. Any layer type that has an extent
    /// works (it used to ignore the selection and refuse everything but feature layers).
    /// </summary>
    internal class ZoomToActiveLayerButton : Button
    {
        protected override async void OnClick()
        {
            try
            {
                var mapView = MapView.Active;
                if (mapView == null)
                {
                    Ui.Info("Click a map first: there is no active map view to zoom.", "Salah MCP — Zoom to Layer");
                    return;
                }

                string problem = await QueuedTask.Run(() =>
                {
                    var layer = mapView.GetSelectedLayers().FirstOrDefault()
                        ?? mapView.Map.GetLayersAsFlattenedList().FirstOrDefault(l => l.IsVisible && l is not GroupLayer);
                    if (layer == null)
                        return "The map has no visible layer to zoom to.";
                    var extent = layer.QueryExtent();
                    if (extent == null || extent.IsEmpty || double.IsNaN(extent.XMin))
                        return $"\"{layer.Name}\" is empty: there is nothing to zoom to.";
                    return mapView.ZoomTo(layer, false, TimeSpan.FromSeconds(0.8))
                        ? null
                        : $"ArcGIS Pro could not zoom to \"{layer.Name}\".";
                });

                if (problem != null)
                    Ui.Info(problem, "Salah MCP — Zoom to Layer");
            }
            catch (Exception ex)
            {
                Ui.Error("Could not zoom.", ex.Message, "Salah MCP — Zoom to Layer");
            }
        }
    }
}
