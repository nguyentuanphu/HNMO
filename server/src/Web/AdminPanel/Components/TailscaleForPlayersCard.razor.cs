// <copyright file="TailscaleForPlayersCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The switch which shows the Tailscale address of the server to players; the window of the server launcher has the same one.
/// </summary>
public partial class TailscaleForPlayersCard : ComponentBase, IDisposable
{
    private readonly PageLanguage _language = new();

    private bool _shown;
    private bool _isAllowed;
    private bool _hasTailscale;
    private bool _busy;
    private bool _failed;
    private bool _disposed;
    private int _revertVersion;
    private IHubFeatureGate? _subscribedGate;

    /// <summary>Gets or sets how Tailscale is found on this computer (tests).</summary>
    [Parameter]
    public Func<bool>? FindTailscale { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = null!;

    [Inject]
    private ILogger<TailscaleForPlayersCard> Logger { get; set; } = null!;

    /// <summary>Gets a value indicating whether there is anything to switch. What is on can always be turned off.</summary>
    private bool CanChange => this._shown || (this._isAllowed && this._hasTailscale);

    private string StateClass => this switch
    {
        { _failed: true } => "text-danger",
        { _isAllowed: false } or { _hasTailscale: false } => "text-body-secondary",
        { _shown: true } => "text-success",
        _ => "text-body-secondary",
    };

    private string StateText => this switch
    {
        { _failed: true } => L("This wasn't saved: the settings file can't be written now. Try again.", "Chưa lưu được: tệp cài đặt đang không ghi được. Hãy thử lại."),
        { _isAllowed: false } => L("This function is switched off for this server.", "Chức năng này đang tắt với server này."),
        { _hasTailscale: false } => L("Tailscale isn't running on this computer. Start it first.", "Tailscale không chạy trên máy này. Hãy mở Tailscale trước."),
        { _shown: true } => L("On: the players' launcher shows the Tailscale code.", "Đang bật: launcher của người chơi hiện mã Tailscale."),
        _ => L("Off: players don't get the Tailscale address.", "Đang tắt: người chơi không nhận được địa chỉ Tailscale."),
    };

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed = true;
        if (this._subscribedGate is not null)
        {
            this._subscribedGate.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
            this._subscribedGate = null;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this._subscribedGate = this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;
        this._subscribedGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        this._isAllowed = IsTailscalePlayAllowed();
        this._hasTailscale = (this.FindTailscale ?? IsTailscaleRunning)();
        try
        {
            this._shown = this.SettingsService.Load().ShowTailscaleToPlayers;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
        {
            this.Logger.LogWarning(ex, "The host settings could not be read.");
        }
    }

    private static bool IsTailscalePlayAllowed() =>
        HostFeatureSource.IsAllowed(HostFeatureKeys.Tailscale) && HostFeatureSource.IsAllowed(HostFeatureKeys.PhonePlay);

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static bool IsTailscaleRunning()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(network => network.OperationalStatus == OperationalStatus.Up)
                .SelectMany(network => network.GetIPProperties().UnicastAddresses)
                .Any(address => HostSettingsValidator.IsTailscaleIpv4(address.Address));
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._disposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, () =>
        {
            if (!this._disposed)
            {
                this._isAllowed = IsTailscalePlayAllowed();
                this.StateHasChanged();
            }
        });
    }

    private async Task ChangeAsync(ChangeEventArgs e)
    {
        if (this._busy)
        {
            return;
        }

        var wanted = e.Value is true || string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (wanted && !this.CanChange)
        {
            this._revertVersion++;
            return;
        }

        this._busy = true;
        try
        {
            // Loaded anew: another page or the server launcher may have changed something else meanwhile.
            var settings = this.SettingsService.LoadToSave();
            settings.ShowTailscaleToPlayers = wanted;
            await this.SettingsService.SaveAsync(settings, null).ConfigureAwait(true);
            this._shown = wanted;
            this._failed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostSettingsUnreadableException)
        {
            this.Logger.LogError(ex, "Could not save whether players see the Tailscale address.");
            this._failed = true;
            this._revertVersion++;
        }
        finally
        {
            this._busy = false;
        }
    }
}
