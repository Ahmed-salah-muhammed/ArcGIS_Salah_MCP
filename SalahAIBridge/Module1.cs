using System;
using System.Net;

using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;

namespace SalahAIBridge
{
    /// <summary>
    /// Add-in module lifecycle. On load it starts <see cref="BridgeServer"/> — a
    /// loopback HTTP listener the MCP server's live_* tools POST commands to — and
    /// stops it on unload. The listener port is read from the environment
    /// (ARCGIS_BRIDGE_PORT, default 2026); loopback-only, no token — local use.
    /// </summary>
    internal class Module1 : Module
    {
        private static Module1 _this;
        private BridgeServer _server;

        /// <summary>Singleton accessor used by the Framework and the ribbon buttons.</summary>
        public static Module1 Current =>
            _this ??= (Module1)FrameworkApplication.FindModule("SalahAIBridge_Module");

        /// <summary>True while the loopback listener is accepting requests.</summary>
        public bool IsRunning => _server is { IsListening: true };

        /// <summary>The port the bridge listens on (or would).</summary>
        public int Port => ReadPort();

        /// <summary>Why the bridge is not running, in words a user can act on; null while it runs.</summary>
        public string LastError { get; private set; }

        /// <summary>Called by the Framework when the module loads (autoLoad="true").</summary>
        protected override bool Initialize()
        {
            StartBridge();
            return base.Initialize();
        }

        /// <summary>Called by the Framework when the module unloads / Pro shuts down.</summary>
        protected override void Uninitialize()
        {
            StopBridge();
            // Nothing this add-in started may outlive ArcGIS Pro: the local preview server and any
            // Python child still publishing or deploying.
            try { PreviewServer.Stop(); } catch { /* best effort on shutdown */ }
            try { ProPython.KillAll(); } catch { /* best effort on shutdown */ }
            base.Uninitialize();
        }

        /// <summary>Start the listener if it isn't already running. Safe to call twice.</summary>
        public void StartBridge()
        {
            if (IsRunning) return;

            int port = ReadPort();
            try
            {
                _server = new BridgeServer(port);
                _server.Start();
                LastError = null;
            }
            catch (Exception ex)
            {
                _server = null;
                // Never let a listener problem crash Pro startup; the reason is kept for the ribbon.
                bool taken = ex is HttpListenerException { ErrorCode: 32 or 183 or 5 }
                             || ex.Message.Contains("conflicts with an existing registration", StringComparison.OrdinalIgnoreCase);
                LastError = taken
                    ? $"Port {port} is already in use, most likely by another ArcGIS Pro window that has the bridge. " +
                      "Only one ArcGIS Pro can hold it: close the other one, or set ARCGIS_BRIDGE_PORT to another " +
                      "port (in this ArcGIS Pro's environment and in the MCP server's)."
                    : $"The bridge could not start on port {port}: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[SalahAIBridge] failed to start: {ex}");
            }
        }

        /// <summary>Stop the listener if running. Best effort; never throws.</summary>
        public void StopBridge()
        {
            try { _server?.Stop(); }
            catch { /* best effort on shutdown */ }
            finally { _server = null; }
        }

        private static int ReadPort()
        {
            var raw = Environment.GetEnvironmentVariable("ARCGIS_BRIDGE_PORT");
            return int.TryParse(raw, out var p) && p is > 0 and < 65536 ? p : 2026;
        }

        // Only allow Pro to unload us after we've released the listener.
        protected override bool CanUnload() => true;
    }
}
