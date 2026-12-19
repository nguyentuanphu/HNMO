// <copyright file="HostProfile.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QRCoder;

/// <summary>
/// The host profile: what players see about the server (stored in the Game name plug-in, which the website already
/// reads) and what stays private (the host account's e-mail, the public address).
/// </summary>
public partial class HostProfile : ComponentBase, IDisposable
{
    private const string PhoneReachSection = "hostPhoneReach";
    private readonly List<string> _errors = [];
    private GameNameConfiguration? _brand;
    private AdminUser? _user;
    private string _email = string.Empty;
    private string? _emailError;
    private string _publicAddress = string.Empty;
    private string _gameAddress = string.Empty;
    private int _gameAddressRefreshSeconds = 300;
    private int _webPort = 8080;
    private string _tunnelUrl = string.Empty;
    private bool _directoryOptIn;
    private string _directoryLabel = string.Empty;
    private string? _phoneReachError;
    private string _phoneQrSvg = string.Empty;
    private bool _isLoading = true;
    private bool _saving;
    private bool _isHostComputer;
    private bool _hubLinkBusy;
    private bool _disposed;
    private IHubFeatureGate? _subscribedGate;
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <summary>Gets or sets the state file path override (tests only).</summary>
    internal static Func<string>? StateFilePathForTests { get; set; }

    [Inject]
    private IPersistenceContextProvider ContextProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private CurrentAdminUserService CurrentUser { get; set; } = null!;

    [Inject]
    private UserManager<AdminUser> UserManager { get; set; } = null!;

    [Inject]
    private IHostSettingsService SettingsService { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<HostProfile> Logger { get; set; } = null!;

    private IHubFeatureGate FeatureGate =>
        this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private bool IsAutoTunnelAllowed => this.FeatureGate.IsFeatureAllowed("whitelabel-classic:auto-tunnel");

    private bool IsDirectoryListingAllowed => this.FeatureGate.IsFeatureAllowed("directory:listing");

    /// <summary>
    /// Checks the public fields the same way the website does.
    /// </summary>
    /// <param name="configuration">The brand settings.</param>
    /// <returns>The messages; empty when everything is fine.</returns>
    internal static IReadOnlyList<string> Validate(GameNameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(configuration, new ValidationContext(configuration), results, validateAllProperties: true);
        var messages = results.Select(r => r.ErrorMessage ?? string.Empty).Where(m => m.Length > 0).ToList();
        if (configuration.DiscordLink.Trim().Length > 0 && WebsiteBrand.FromConfiguration(configuration).DiscordLink is null)
        {
            messages.Add(L("The Discord link must be an HTTPS address.", "Liên kết Discord phải là địa chỉ HTTPS."));
        }

        ValidateHttpsLink(configuration.ZaloLink, L("The Zalo link must be an HTTPS address.", "Liên kết Zalo phải là địa chỉ HTTPS."), messages);
        ValidateHttpsLink(configuration.FacebookLink, L("The Facebook link must be an HTTPS address.", "Liên kết Facebook phải là địa chỉ HTTPS."), messages);

        return messages;
    }

    private static void ValidateHttpsLink(string? value, string errorMessage, List<string> messages)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            messages.Add(errorMessage);
        }
    }

    private string EffectivePhonePlayUrl => this.BuildEffectivePhonePlayUrl();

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
    protected override async Task OnInitializedAsync()
    {
        try
        {
            this._subscribedGate = this.FeatureGate;
            this._subscribedGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
            var settings = this.SettingsService.Load();
            this._publicAddress = settings.PublicAddress;
            this._gameAddress = settings.GameAddress?.Trim() ?? string.Empty;
            this._gameAddressRefreshSeconds = settings.GameAddressRefreshSeconds;
            this._webPort = settings.WebPort > 0 ? settings.WebPort : 8080;
            this.LoadPhoneReach();
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this.ContextProvider, typeof(GameNamePlugIn), default).ConfigureAwait(true);
            this._brand = isActive || saved is null ? Clone(saved ?? new GameNameConfiguration()) : null;
            this._user = await this.CurrentUser.GetCurrentUserAsync().ConfigureAwait(true);
            if (this._user is { } user && BootstrapAdminUserProvider.IsBootstrapUser(user))
            {
                this._user = null;
            }

            this._email = this._user?.Email ?? string.Empty;
            this._isHostComputer = HostComputerRequest.IsFromHostComputer(this.ServiceProvider.GetService<IHttpContextAccessor>()?.HttpContext);
            this._hubLinkStatus = this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus()
                ?? DeveloperHub.IsHostLinkedToHub();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            this.Logger.LogError(ex, "The host profile could not be loaded.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._disposed)
        {
            return;
        }

        _ = this.InvokeAsync(() =>
        {
            if (!this._disposed)
            {
                this.RefreshQrSvg();
                this.StateHasChanged();
            }
        });
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static GameNameConfiguration Clone(GameNameConfiguration source) =>
        System.Text.Json.JsonSerializer.Deserialize<GameNameConfiguration>(System.Text.Json.JsonSerializer.Serialize(source)) ?? new GameNameConfiguration();

    private async Task SaveAsync()
    {
        if (this._brand is not { } brand || this._saving)
        {
            return;
        }

        brand.Name = AdminHostBranding.StripControlAndBidiChars(brand.Name);
        brand.ShortDescription = AdminHostBranding.StripControlAndBidiChars(brand.ShortDescription);
        brand.WebsiteLink = brand.WebsiteLink.Trim();
        brand.DiscordLink = brand.DiscordLink.Trim();
        brand.ZaloLink = brand.ZaloLink.Trim();
        brand.FacebookLink = brand.FacebookLink.Trim();
        brand.LogoUrl = brand.LogoUrl.Trim();
        brand.AccentColor = brand.AccentColor.Trim();
        brand.BackgroundColor = brand.BackgroundColor.Trim();
        brand.PanelColor = brand.PanelColor.Trim();
        brand.TextColor = brand.TextColor.Trim();
        this._errors.Clear();
        this._errors.AddRange(Validate(brand));
        if (this._errors.Count > 0)
        {
            return;
        }

        this._saving = true;
        try
        {
            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(brand, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(GameNamePlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, brand, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, brand, json, true, token, default).ConfigureAwait(true);
            }

            AdminHostBranding.Invalidate();
            this.ToastService.ShowSuccess(L("Saved. The website shows it within a minute.", "Đã lưu. Website sẽ hiện trong vòng một phút."));
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._saving = false;
        }
    }

    private async Task SaveEmailAsync()
    {
        if (this._user is not { } user || this._saving)
        {
            return;
        }

        var email = this._email.Trim();
        this._emailError = FirstHostAccountService.IsValidEmail(email) ? null : L("That doesn't look like an e-mail address.", "Đây không giống địa chỉ e-mail.");
        if (this._emailError is not null)
        {
            return;
        }

        this._saving = true;
        try
        {
            user.Email = email;
            var result = await this.UserManager.UpdateAsync(user).ConfigureAwait(true);
            if (result.Succeeded)
            {
                this.ToastService.ShowSuccess(L("E-mail saved.", "Đã lưu e-mail."));
            }
            else
            {
                this._emailError = string.Join(' ', result.Errors.Select(e => e.Description));
            }
        }
        finally
        {
            this._saving = false;
        }
    }

    private static string ResolvePhoneReachStatePath() =>
        StateFilePathForTests?.Invoke() ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);

    private void LoadPhoneReach()
    {
        var path = ResolvePhoneReachStatePath();
        var stored = HnmoStateStore.OpenShared(path)?.ReadSection<HostPhoneReachSettings>(PhoneReachSection, JsonSerializerOptions.Default);
        if (stored is not null)
        {
            this._tunnelUrl = stored.TunnelUrl ?? string.Empty;
            this._directoryOptIn = stored.PublicDirectoryOptIn;
            this._directoryLabel = stored.PublicDirectoryLabel ?? string.Empty;
        }

        this.RefreshQrSvg();
    }

    private string BuildEffectivePhonePlayUrl()
    {
        var tunnel = this._tunnelUrl.Trim();
        if (this.IsAutoTunnelAllowed && tunnel.Length > 0 && TryValidateHttpUrl(tunnel, out var normalizedTunnel))
        {
            return normalizedTunnel;
        }

        var addr = this._publicAddress.Trim();
        if (addr.Length == 0 || string.Equals(addr, "0.0.0.0", StringComparison.Ordinal) || addr.Any(char.IsWhiteSpace) || addr.Contains('@', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var formattedHost = addr.Contains(':', StringComparison.Ordinal) && !addr.StartsWith('[') ? $"[{addr}]" : addr;
        var candidate = this._webPort == 80 ? $"http://{formattedHost}/" : $"http://{formattedHost}:{this._webPort}/";
        return TryValidateHttpUrl(candidate, out var normalizedFallback) ? normalizedFallback : string.Empty;
    }

    private void RefreshQrSvg()
    {
        var url = this.EffectivePhonePlayUrl;
        if (string.IsNullOrEmpty(url))
        {
            this._phoneQrSvg = string.Empty;
            return;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data);
        this._phoneQrSvg = svg.GetGraphic(3, "#000000", "#ffffff", drawQuietZones: true);
    }

    private static bool TryValidateHttpUrl(string value, out string normalized)
    {
        normalized = string.Empty;
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        normalized = uri.AbsoluteUri;
        return true;
    }

    private Task SavePhoneReachAsync()
    {
        if (this._saving)
        {
            return Task.CompletedTask;
        }

        var tunnel = this._tunnelUrl.Trim();
        var label = this._directoryLabel.Trim();
        this._phoneReachError = null;
        if (!this.IsAutoTunnelAllowed && tunnel.Length > 0)
        {
            this._phoneReachError = L(
                "Custom or auto-tunnel URLs are disabled by current Hub feature policy or local pause (whitelabel-classic:auto-tunnel).",
                "URL tunnel hiện đang bị tắt bởi chính sách tính năng Hub hoặc tạm ngưng cục bộ (whitelabel-classic:auto-tunnel).");
            return Task.CompletedTask;
        }

        if (!this.IsDirectoryListingAllowed && this._directoryOptIn)
        {
            this._phoneReachError = L(
                "Public directory listing is disabled by current Hub feature policy or local pause (directory:listing).",
                "Hiển thị danh bạ công khai hiện đang bị tắt bởi chính sách tính năng Hub hoặc tạm ngưng cục bộ (directory:listing).");
            return Task.CompletedTask;
        }

        if (tunnel.Length > 0 && !TryValidateHttpUrl(tunnel, out tunnel))
        {
            this._phoneReachError = L("The tunnel URL must be a valid http:// or https:// URL without credentials or spaces.", "URL tunnel phải là địa chỉ http:// hoặc https:// hợp lệ, không chứa tài khoản hay khoảng trắng.");
            return Task.CompletedTask;
        }

        this._saving = true;
        try
        {
            this._tunnelUrl = tunnel;
            this._directoryLabel = label.Length > 40 ? label[..40] : label;
            var payload = new HostPhoneReachSettings(this._tunnelUrl, this._directoryOptIn, this._directoryLabel);
            HnmoStateStore.OpenShared(ResolvePhoneReachStatePath())?.WriteSection(PhoneReachSection, payload, JsonSerializerOptions.Default);
            this.RefreshQrSvg();
            this.ToastService.ShowSuccess(L("Phone-reach & directory settings saved.", "Đã lưu cài đặt điện thoại & danh bạ."));
        }
        finally
        {
            this._saving = false;
        }

        return Task.CompletedTask;
    }

    private async Task UnlinkHubAsync()
    {
        var hubLink = this.ServiceProvider.GetService<IHostHubLinkService>();
        if (!this._isHostComputer || this._hubLinkBusy)
        {
            return;
        }

        this._hubLinkBusy = true;
        try
        {
            if (hubLink is not null)
            {
                await hubLink.UnlinkAsync().ConfigureAwait(true);
                this._hubLinkStatus = hubLink.GetOfflineStatus();
            }
            else
            {
                DeveloperHub.ClearHostAccountLink();
                this._hubLinkStatus = DeveloperHub.IsHostLinkedToHub();
            }

            this.ToastService.ShowSuccess(L("HNMO Hub account unlinked cleanly without stopping running realms.", "Đã hủy liên kết tài khoản HNMO Hub mà không dừng các realm đang chạy."));
        }
        finally
        {
            this._hubLinkBusy = false;
        }
    }

    private sealed record HostPhoneReachSettings(string TunnelUrl, bool PublicDirectoryOptIn, string PublicDirectoryLabel);
}
