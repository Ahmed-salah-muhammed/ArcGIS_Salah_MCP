using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>list_layers</c> — params <c>{ map? }</c> → <c>{ map, layers:
    /// [{name, type, visible, path?}] }</c>. Lists the active (or named) map's layers.
    /// <c>path</c> ("Group/Layer") is given for a layer inside a group or when its name is not unique:
    /// it is what the other commands accept to tell two layers of the same name apart.
    /// </summary>
    public sealed class ListLayersCommand : ICommand
    {
        public Task<object> ExecuteAsync(JsonElement @params) =>
            QueuedTask.Run<object>(() =>
            {
                var map = MapUtil.ResolveMap(ParamUtil.GetString(@params, "map"));
                var all = map.GetLayersAsFlattenedList();
                var repeated = all.GroupBy(l => l.Name, System.StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1).Select(g => g.Key)
                    .ToHashSet(System.StringComparer.OrdinalIgnoreCase);

                var layers = all
                    .Select(l =>
                    {
                        var d = new Dictionary<string, object>
                        {
                            ["name"] = l.Name,
                            ["type"] = l.GetType().Name,   // e.g. FeatureLayer, RasterLayer, GroupLayer
                            ["visible"] = l.IsVisible,
                        };
                        if (l.Parent is Layer || repeated.Contains(l.Name))
                            d["path"] = MapUtil.PathOf(l);
                        return d;
                    })
                    .ToList();

                return new Dictionary<string, object>
                {
                    ["map"] = map.Name,
                    ["layers"] = layers,
                };
            });
    }
}
