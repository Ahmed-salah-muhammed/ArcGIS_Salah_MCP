using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>ping</c> — cheap health + context read of the open session: the project
    /// name/path, its maps and layouts, and what is in front. Safe to call often.
    ///
    /// It always answers. While ArcGIS Pro is busy on its main CIM thread (a long tool, a dialog such as
    /// "trust the code source") the project cannot be read; after 8 s the reply is
    /// <c>{ busy: true, ... }</c> instead of a client-side timeout that looks like "Pro is not running".
    /// The active pane's caption is read on the UI thread: reading the panes from the MCT hung Pro once.
    /// </summary>
    public sealed class PingCommand : ICommand
    {
        private static readonly TimeSpan BusyAfter = TimeSpan.FromSeconds(8);

        public async Task<object> ExecuteAsync(JsonElement @params)
        {
            string activePane = null;
            try
            {
                activePane = await FrameworkApplication.Current.Dispatcher
                    .InvokeAsync(() => FrameworkApplication.Panes.ActivePane?.Caption)
                    .Task.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch { /* the UI thread is blocked by a dialog: answer without it */ }

            var read = QueuedTask.Run(() =>
            {
                var project = Project.Current;

                var maps = project?
                    .GetItems<MapProjectItem>()
                    .Select(m => m.Name)
                    .ToList() ?? new List<string>();

                var layouts = project?
                    .GetItems<LayoutProjectItem>()
                    .Select(l => l.Name)
                    .ToList() ?? new List<string>();

                string activeMap = MapUtil.ActiveView()?.Map?.Name;
                string activeLayout = LayoutView.Active?.Layout?.Name;

                return new Dictionary<string, object>
                {
                    ["protocol_version"] = BridgeServer.ProtocolVersion,
                    ["addin_version"] = BridgeServer.AddinVersion,
                    ["project"] = project?.Name,
                    ["project_path"] = project?.Path,
                    ["maps"] = maps,
                    ["layouts"] = layouts,
                    // the map of the active view, else whatever pane is in front (a layout, a table ...)
                    ["active_view"] = activeMap ?? activePane,
                    ["active_map"] = activeMap,
                    ["active_layout"] = activeLayout,
                    ["has_unsaved_edits"] = project?.HasEdits,
                    ["busy"] = false,
                    ["last_transport_error"] = BridgeServer.LastTransportError,
                };
            });

            if (await Task.WhenAny(read, Task.Delay(BusyAfter)) == read)
                return await read;

            return new Dictionary<string, object>
            {
                ["protocol_version"] = BridgeServer.ProtocolVersion,
                ["addin_version"] = BridgeServer.AddinVersion,
                ["busy"] = true,
                ["active_view"] = activePane,
                ["note"] = "ArcGIS Pro is running but busy: a long operation, or a dialog waiting for an answer. " +
                           "The project could not be read; try again when it is done.",
            };
        }
    }
}
