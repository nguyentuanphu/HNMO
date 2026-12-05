// <copyright file="HostOverviewPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Dashboard;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>
/// The host's overview on the Dashboard: status, addresses, licence, version, backup and problems (no player data).
/// It was the page /host (#506 Phase 2, i045).
/// </summary>
public partial class HostOverviewPanel : ComponentBase, IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    private HostOverview? _overview;
    private HostLatestVersion? _latest;
    private bool _checking;

    private HostOverviewService? _service;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <summary>Gets a value indicating whether the overview can be shown (the host services are there).</summary>
    private bool Available => this._service is not null;

    private static bool HubOff => DeveloperHubAddress.LatestRelease.Length == 0;

    /// <inheritdoc />
    public void Dispose()
    {
        this._closing.Cancel();
        this._closing.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        // A panel without the host's services (e.g. a test of the Dashboard) shows no host overview.
        if (this.Services.GetService(typeof(HostOverviewService)) is not HostOverviewService service
            || this.Services.GetService(typeof(IServerProvider)) is not IServerProvider serverProvider
            || this.Services.GetService(typeof(IPersistenceContextProvider)) is not IPersistenceContextProvider contextProvider)
        {
            return;
        }

        this._service = service;
        var adminPath = string.Empty;
        try
        {
            var website = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(contextProvider, typeof(WebsitePlugIn), this._closing.Token).ConfigureAwait(true);
            adminPath = website?.AdminPath ?? WebsiteConfiguration.DefaultAdminPath;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or OperationCanceledException)
        {
            // The path is only a convenience here; the rest of the page doesn't depend on it.
        }

        this._overview = await service.LoadAsync([.. serverProvider.Servers], adminPath, this._closing.Token).ConfigureAwait(true);
        this._latest = await service.GetLatestAsync(false, this._closing.Token).ConfigureAwait(true);
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static RenderFragment StateBadge(bool? up) => builder =>
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", up switch { true => "badge text-bg-success", false => "badge text-bg-danger", _ => "badge text-bg-secondary" });
        builder.AddContent(2, up switch { true => L("running", "đang chạy"), false => L("not answering", "không trả lời"), _ => L("off", "tắt") });
        builder.CloseElement();
    };

    private static string UptimeText(TimeSpan uptime) => uptime.TotalDays >= 1
        ? L($"{(int)uptime.TotalDays} d {uptime.Hours} h", $"{(int)uptime.TotalDays} ngày {uptime.Hours} giờ")
        : L($"{(int)uptime.TotalHours} h {uptime.Minutes} min", $"{(int)uptime.TotalHours} giờ {uptime.Minutes} phút");

    private async Task CheckNowAsync()
    {
        this._checking = true;
        try
        {
            this._latest = await this._service!.GetLatestAsync(true, this._closing.Token).ConfigureAwait(true);
        }
        finally
        {
            this._checking = false;
        }
    }
}
