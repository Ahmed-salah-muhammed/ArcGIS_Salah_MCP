using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Core.Geoprocessing;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Threading.Tasks;

namespace SalahAIBridge.Commands
{
    /// <summary>
    /// <c>run_gp</c> — params <c>{ tool, args[], env{}, layers?[], map? }</c> →
    /// <c>{ tool, outputs[], messages[], via, steps[], layers? }</c>. Runs a geoprocessing tool in the open
    /// session and adds its output to the active map. <c>args</c> are the tool's parameters in order (a list is
    /// a multivalue parameter). <c>env</c> are GP environment overrides
    /// (e.g. <c>{"outputCoordinateSystem": "..."}</c>); older clients send them as <c>kwargs</c>.
    /// <c>layers</c> (0.1.9) lists the positions of <c>args</c> that name a layer of <c>map</c> (default: the
    /// active map). Each is looked up like every other command does (a shared name is refused, a path picks
    /// one) and the Layer itself is passed, so geoprocessing cannot take another layer of that name, and a
    /// layer's selection and definition query apply.
    ///
    /// The first version called <c>Geoprocessing.MakeValueArray</c> and <c>ExecuteToolAsync</c> straight
    /// from the HttpListener callback (a plain worker thread, neither the UI thread nor the MCT). In a
    /// live Pro 3.7 that failed with a NullReferenceException for EVERY tool, instantly and before the
    /// tool ran. Now the arguments are built on the MCT (<c>QueuedTask.Run</c>, as Esri's samples do) and
    /// the tool is started from the UI thread, like an add-in button; if adding outputs to the map is
    /// what fails, it is retried without that flag. Every attempt is reported in <c>steps</c>.
    /// 0.1.6 still failed the same way: its call bound to the progressor overload with a null progressor
    /// (see the comment at the attempts); fixed in 0.1.7.
    /// </summary>
    public sealed class RunGpCommand : ICommand
    {
        public async Task<object> ExecuteAsync(JsonElement @params)
        {
            string tool = ParamUtil.GetString(@params, "tool")
                ?? throw new ArgumentException("run_gp requires 'tool'.");
            object[] args = ParamUtil.GetObjectArray(@params, "args");
            var environments = ParamUtil.GetStringMap(@params, "env", "kwargs").ToList();

            var steps = new List<Dictionary<string, object>>();
            void Step(string name, bool ok, string detail = null)
            {
                var d = new Dictionary<string, object> { ["step"] = name, ["ok"] = ok };
                if (detail != null) d["detail"] = detail;
                steps.Add(d);
            }

            var layerArgs = ParamUtil.GetObjectArray(@params, "layers")
                .Select(o => Convert.ToInt32(o, CultureInfo.InvariantCulture)).Distinct().ToList();
            var resolved = new List<Dictionary<string, object>>();
            if (layerArgs.Count > 0)
            {
                string mapName = ParamUtil.GetString(@params, "map");
                // On the MCT, before anything runs: a name two layers share is refused here (nothing is changed)
                await QueuedTask.Run(() =>
                {
                    var map = MapUtil.ResolveMap(mapName);
                    foreach (int i in layerArgs)
                    {
                        if (i < 0 || i >= args.Length || args[i] is not string layerName || string.IsNullOrWhiteSpace(layerName))
                            throw new ArgumentException($"run_gp: 'layers' names argument {i}, which is not a layer name.");
                        var layer = MapUtil.FindLayer(map, layerName);
                        args[i] = layer;
                        resolved.Add(new Dictionary<string, object>
                        {
                            ["argument"] = i, ["layer"] = "/" + MapUtil.PathOf(layer), ["map"] = map.Name,
                        });
                    }
                });
                Step("layers resolved on the MCT", true, string.Join(", ", resolved.Select(r => r["layer"])));
            }

            IReadOnlyList<string> valueArray;
            try
            {
                valueArray = await QueuedTask.Run(() => Geoprocessing.MakeValueArray(args));
                Step("MakeValueArray on the MCT", true);
            }
            catch (Exception ex)
            {
                Step("MakeValueArray on the MCT", false, Describe(ex));
                throw new InvalidOperationException("run_gp could not build the tool arguments: " + Describe(ex));
            }

            // ExecuteToolAsync has two overloads (read by reflection from ArcGIS.Desktop.Core 3.7):
            //   (toolPath, values, environments = null, CancellationToken? cancelToken = null, callback = null, flags)
            //   (toolPath, values, environments, CancelableProgressor progressor, flags)
            // Add-in 0.1.6 called (tool, values, env, null, flags): five arguments bind to the SECOND one with a
            // null progressor, and execute_helper.eval_modal threw NullReferenceException for every tool (seen
            // live). The first overload is called by naming `flags`; the second gets CancelableProgressor.None.
            var env = environments.Count > 0 ? environments : null;
            const GPExecuteToolFlags toMap = GPExecuteToolFlags.AddToHistory | GPExecuteToolFlags.AddOutputsToMap;
            var attempts = new (string, Func<Task<IGPResult>>)[]
            {
                ("ExecuteToolAsync on the UI thread (outputs added to the map)",
                    () => Geoprocessing.ExecuteToolAsync(tool, valueArray, env, flags: toMap)),
                ("ExecuteToolAsync with CancelableProgressor.None (outputs added to the map)",
                    () => Geoprocessing.ExecuteToolAsync(tool, valueArray, env, CancelableProgressor.None, toMap)),
                ("ExecuteToolAsync on the UI thread (outputs not added to the map)",
                    () => Geoprocessing.ExecuteToolAsync(tool, valueArray, env, flags: GPExecuteToolFlags.AddToHistory)),
            };

            IGPResult result = null;
            string via = null;
            foreach (var (label, run) in attempts)
            {
                // Only a call that could not be STARTED is tried another way. Once the tool is running, an
                // exception is the tool's own: running it again would repeat its work (Append twice,
                // CalculateField !F! + 1 twice).
                Task<IGPResult> running;
                try
                {
                    var started = FrameworkApplication.Current.Dispatcher.InvokeAsync(run);
                    running = await started.Task;
                    if (running == null)
                        throw new InvalidOperationException("ExecuteToolAsync returned no task.");
                }
                catch (Exception ex)
                {
                    Step(label, false, Describe(ex));
                    continue;
                }
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    result = await running;
                }
                catch (Exception ex)
                {
                    Step(label, false, Describe(ex));
                    // 0.1.6's wrong overload failed at once, before any tool code ran: that is still retried.
                    if (watch.ElapsedMilliseconds < 1500 && ex is NullReferenceException)
                        continue;
                    throw new InvalidOperationException("run_gp: '" + tool + "' stopped with " + Describe(ex));
                }
                if (result == null)
                {
                    Step(label, false, "ExecuteToolAsync returned no result.");
                    continue;
                }
                Step(label, true);
                via = label;
                break;
            }

            if (result == null)
                throw new InvalidOperationException("run_gp could not run '" + tool + "': " +
                    string.Join(" | ", steps.Where(s => !(bool)s["ok"]).Select(s => s["step"] + ": " + s["detail"])));

            if (result.IsFailed)
            {
                var errors = string.Join("; ",
                    (result.Messages ?? Enumerable.Empty<IGPMessage>())
                        .Where(m => m.Type == GPMessageType.Error)
                        .Select(m => m.Text));
                throw new InvalidOperationException(
                    $"GP tool '{tool}' failed: {(string.IsNullOrWhiteSpace(errors) ? "see Pro history" : errors)}");
            }

            var reply = new Dictionary<string, object>
            {
                ["tool"] = tool,
                ["outputs"] = result.Values?.ToList() ?? new List<string>(),
                // warnings are worth reading even when the tool succeeded (the last few lines are enough)
                ["messages"] = (result.Messages ?? Enumerable.Empty<IGPMessage>())
                    .Where(m => m.Type == GPMessageType.Warning || m.Type == GPMessageType.Error)
                    .Select(m => m.Text).Take(10).ToList(),
                ["via"] = via,
                ["steps"] = steps,
            };
            if (resolved.Count > 0) reply["layers"] = resolved;
            return reply;
        }

        private static string Describe(Exception ex)
        {
            while (ex is AggregateException agg && agg.InnerException != null) ex = agg.InnerException;
            var line = (ex.StackTrace ?? "").Split(new[] { '\n' }).FirstOrDefault(l => l.Contains(" at "));
            return ex.GetType().Name + ": " + ex.Message + (line == null ? "" : " @" + line.Trim());
        }
    }
}
