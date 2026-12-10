using ArcGIS.Desktop.Framework.Contracts;

namespace SalahAIBridge
{
    /// <summary>
    /// Salah_MCP_DashboardBtn — the <b>Create Dashboard</b> button: the same wizard as Create Web App with
    /// the dashboard generator (map, live indicators that recompute as the map moves, a category breakdown
    /// and a features-in-view list).
    /// </summary>
    internal class PreviewDashboardButton : Button
    {
        protected override async void OnClick() => await WebAppWizard.RunAsync(dashboard: true);
    }
}
