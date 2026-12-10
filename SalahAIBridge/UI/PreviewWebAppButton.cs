using ArcGIS.Desktop.Framework.Contracts;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_PreviewAppBtn — the <b>Create Web App</b> button (the class name is historical; Config.daml
    /// is the source of truth for which class backs which caption). Step 1 of the web-app flow: generate the
    /// static app and preview it locally. Step 2 is "Deploy Web App" (<see cref="CreateWebAppButton"/>).
    /// </summary>
    internal class PreviewWebAppButton : Button
    {
        protected override async void OnClick() => await WebAppWizard.RunAsync(dashboard: false);
    }
}
