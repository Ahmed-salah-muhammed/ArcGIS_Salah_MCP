using System;

using ArcGIS.Desktop.Framework.Contracts;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_StartServerBtn — stop / start the live bridge listener (the real
    /// <see cref="Module1"/> / <see cref="BridgeServer"/>). Loopback-only, no token.
    ///
    /// The bridge starts by itself when ArcGIS Pro opens, so this button is a toggle that shows the REAL
    /// state: it used to say "Start Server" from the first second, and the first click then stopped the
    /// bridge. <c>loadOnClick="false"</c> in Config.daml is what lets <see cref="OnUpdate"/> run before the
    /// first click.
    /// </summary>
    internal class StartServerButton : Button
    {
        protected override void OnUpdate()
        {
            var module = Module1.Current;
            bool running = module?.IsRunning == true;
            Caption = running ? "Stop Server" : "Start Server";
            IsChecked = running;
            TooltipHeading = running ? "The bridge is running" : "The bridge is stopped";
            Tooltip = running
                ? $"Listening on http://127.0.0.1:{module.Port} for the MCP server's live_* tools. Click to stop it."
                : (module?.LastError ?? "The assistant cannot reach this ArcGIS Pro session. Click to start the bridge.");
        }

        protected override void OnClick()
        {
            try
            {
                var module = Module1.Current;
                if (module.IsRunning)
                {
                    module.StopBridge();
                }
                else
                {
                    module.StartBridge();
                    if (!module.IsRunning)
                        Ui.Error("The bridge did not start.", module.LastError, "Salah MCP");
                }
                OnUpdate();
            }
            catch (Exception ex)
            {
                Ui.Error("The bridge could not be switched.", ex.Message, "Salah MCP");
            }
        }
    }
}
