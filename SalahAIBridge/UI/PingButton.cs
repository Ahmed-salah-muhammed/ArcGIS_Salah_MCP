using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using ArcGIS.Desktop.Framework.Contracts;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_PingBtn — "can the assistant reach THIS ArcGIS Pro?". It first asks the module (a second
    /// ArcGIS Pro window has no bridge, and an HTTP check alone would be answered by the first window's),
    /// then sends a real <c>ping</c> command through the listener and shows what the assistant will see.
    /// </summary>
    internal class PingButton : Button
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

        protected override async void OnClick()
        {
            const string title = "Salah MCP — Ping";
            try
            {
                var module = Module1.Current;
                if (!module.IsRunning)
                {
                    Ui.Warn("The bridge is not running in this ArcGIS Pro window, so the assistant cannot reach it.\n\n" +
                            (module.LastError ?? "Click Start Server on the Salah MCP tab."), title);
                    return;
                }

                string url = $"http://127.0.0.1:{module.Port}/cmd";
                using var content = new StringContent("{\"command\":\"ping\",\"params\":{}}", Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(url, content);
                string body = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                {
                    string error = root.TryGetProperty("error", out var e) ? e.GetString() : body;
                    Ui.Error("The bridge answered with an error.", error, title);
                    return;
                }

                var data = root.GetProperty("data");
                string Text(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                int Count(string name) => data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0;

                if (data.TryGetProperty("busy", out var busy) && busy.ValueKind == JsonValueKind.True)
                {
                    Ui.Info($"The bridge is running on port {module.Port}, but ArcGIS Pro is busy right now " +
                            "(a long operation or an open dialog). The assistant will be answered when it is done.", title);
                    return;
                }

                string project = Text("project");
                Ui.Info(
                    $"The bridge is running on http://127.0.0.1:{module.Port}\n\n" +
                    (project == null
                        ? "No project is open."
                        : $"Project: {project}\nMaps: {Count("maps")}    Layouts: {Count("layouts")}" +
                          (Text("active_view") is { } view ? $"\nIn front: {view}" : "")) +
                    $"\n\nAdd-in {Text("addin_version")} · protocol {Text("protocol_version")}", title);
            }
            catch (TaskCanceledException)
            {
                Ui.Warn("The bridge did not answer within 12 seconds. ArcGIS Pro is probably busy; try again in a moment.", title);
            }
            catch (Exception ex)
            {
                Ui.Error("The bridge could not be reached.", ex.Message, title);
            }
        }
    }
}
