// <copyright file="HostOverviewPanel.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Dashboard;

using System.Globalization;
using System.Threading;
using HNMO.GameLogic;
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
    private const string FirstDrawName = "host-overview";

    private readonly CancellationTokenSource _closing = new();
    private bool _disposed;
    private HostOverview? _overview;
    private HostLatestVersion? _latest;
    private DomainTunnelCheckReportSnapshot? _domainCheckResult;
    private bool _checking;
    private IDisposable? _firstDraw;
    private bool _checkingDomain;

    private HostOverviewService? _service;

    [Inject]
    private IServiceProvider Services { get; set; } = null!;

    /// <summary>Gets a value indicating whether the overview can be shown (the host services are there).</summary>
    private bool Available => this._service is not null;

    private static bool HubOff => DeveloperHubAddress.LatestRelease.Length == 0;

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        HubFeatureGate.Default.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
        this._firstDraw?.Dispose();
        this._closing.Cancel();
        this._closing.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        // A panel without the host's services (e.g. a test of the Dashboard) shows no host overview.
        if (this._disposed
            || this.Services.GetService(typeof(HostOverviewService)) is not HostOverviewService service
            || this.Services.GetService(typeof(IServerProvider)) is not IServerProvider serverProvider
            || this.Services.GetService(typeof(IPersistenceContextProvider)) is not IPersistenceContextProvider contextProvider)
        {
            return;
        }

        CancellationToken token;
        try
        {
            token = this._closing.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        this._service = service;
        HubFeatureGate.Default.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        this._firstDraw = FirstDraw.Keep(this.Services, FirstDrawName, () => this._overview is { } o && this._latest is { } n ? new OverviewDraw(o, n) : null);
        if (FirstDraw.Take<OverviewDraw>(this.Services, FirstDrawName) is { } restored)
        {
            this._overview = restored.Overview;
            this._latest = restored.Latest;
            return;
        }

        var adminPath = string.Empty;
        try
        {
            var website = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(contextProvider, typeof(WebsitePlugIn), token).ConfigureAwait(true);
            adminPath = website?.AdminPath ?? WebsiteConfiguration.DefaultAdminPath;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or OperationCanceledException)
        {
            // The path is only a convenience here; the rest of the page doesn't depend on it.
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var isHostComputer = this.Services.GetService(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor)) is Microsoft.AspNetCore.Http.IHttpContextAccessor accessor
                && accessor.HttpContext is { } http
                && HostComputerRequest.IsFromHostComputer(http);
            this._overview = await service.LoadAsync([.. serverProvider.Servers], adminPath, token, isHostComputer).ConfigureAwait(true);
            this._latest = await service.GetLatestAsync(false, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Component was disposed during navigation away from the Dashboard.
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (!this._disposed)
        {
            _ = this.InvokeAsync(this.StateHasChanged);
        }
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

    private static string LocalizeStorageToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return token;
        }

        var parts = token.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = parts[i] switch
            {
                "Inventory" => L("Inventory", "Túi đồ"),
                "Vault" => L("Vault", "Rương đồ"),
                "AccountVault" => L("AccountVault", "Rương đồ"),
                "PersonalShop" => L("PersonalShop", "Cửa hàng cá nhân"),
                "OverflowRecovery" => L("OverflowRecovery", "Kho khôi phục"),
                "MerchantStore" => L("MerchantStore", "Cửa hàng NPC"),
                "SkippedFromNpcGrid" => L("SkippedFromNpcGrid", "Bỏ qua khỏi lưới NPC"),
                _ => parts[i],
            };
        }

        return string.Join("+", parts);
    }

    private async Task CheckNowAsync()
    {
        if (this._disposed)
        {
            return;
        }

        CancellationToken token;
        try
        {
            token = this._closing.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        this._checking = true;
        try
        {
            this._latest = await this._service!.GetLatestAsync(true, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Component was disposed while checking for updates.
        }
        finally
        {
            this._checking = false;
        }
    }

    /// <summary>What the first draw of the panel loaded, for the live page (<see cref="FirstDraw"/>).</summary>
    private sealed record OverviewDraw(HostOverview Overview, HostLatestVersion Latest);

    private async Task CheckDomainNowAsync()
    {
        if (this._disposed || this._checkingDomain
            || this.Services.GetService(typeof(IDomainTunnelService)) is not IDomainTunnelService tunnelService)
        {
            return;
        }

        this._checkingDomain = true;
        try
        {
            this._domainCheckResult = await tunnelService
                .CheckAsync(this._overview?.DomainTunnel?.PublicDomainUrl, this._closing.Token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (this._closing.IsCancellationRequested)
        {
        }
        finally
        {
            this._checkingDomain = false;
        }
    }
}
