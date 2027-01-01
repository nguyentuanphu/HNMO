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
using HNMO.Integrity;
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
    private readonly HNMO.Web.Shared.Services.PageLanguage _language = new();

    private const string PhoneReachSection = "hostPhoneReach";
    private HostBrandSettings _brand = new();
    private string _brandName = HostBrandSettings.DefaultName;
    private string _brandMonogram = "H";
    private string _brandLogoUrl = string.Empty;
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
    private bool _showTailscaleToPlayers;
    private string? _phoneReachError;
    private PhonePlayNetwork.HostProfileResolution _phoneResolution = new([], false, string.Empty, false);
    private List<ResolvedPhoneCard> _phoneCards = [];
    private bool _isLoading = true;
    private bool _saving;
    private bool _isHostComputer;
    private bool _hubLinkBusy;
    private bool _disposed;
    private IHubFeatureGate? _subscribedGate;
    private HostHubLinkStatus _hubLinkStatus = new(false, null, null, [], null, "Not linked");

    /// <summary>Gets or sets the home network address finder (tests only).</summary>
    [Parameter]
    public Func<string?>? FindHomeNetworkAddress { get; set; }

    /// <summary>Gets or sets the Tailscale address finder (tests only).</summary>
    [Parameter]
    public Func<string?>? FindTailscaleAddress { get; set; }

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
    private IServiceProvider Services { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<HostProfile> Logger { get; set; } = null!;

    private IHubFeatureGate FeatureGate =>
        this.ServiceProvider.GetService<IHubFeatureGate>() ?? HubFeatureGate.Default;

    private bool IsAutoTunnelAllowed => this.FeatureGate.IsFeatureAllowed("whitelabel-classic:auto-tunnel");

    private bool IsDirectoryListingAllowed => this.FeatureGate.IsFeatureAllowed("directory:listing");

    private bool IsAutoTunnelHostPaused =>
        !this.IsAutoTunnelAllowed && HubFeaturePolicySnapshot.FromGate(this.FeatureGate).IsHostPaused("whitelabel-classic:auto-tunnel");

    private bool IsDirectoryListingHostPaused =>
        !this.IsDirectoryListingAllowed && HubFeaturePolicySnapshot.FromGate(this.FeatureGate).IsHostPaused("directory:listing");

    private static string DisabledFeatureMessage(bool hostPaused) => hostPaused
        ? L("Paused by you (Server settings).", "Bạn đã tạm dừng (Cài đặt server).")
        : L("Turned off by HNMO for safety.", "Đã tạm tắt bởi HNMO vì lý do an toàn.");

    private bool IsWhiteLabelAllowed => this.FeatureGate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId);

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

    private string EffectivePhonePlayUrl => this._phoneCards.Count > 0 ? this._phoneCards[0].Url : string.Empty;

    private ResolvedPhoneCard? PrimaryPhoneCard => this._phoneCards.Count > 0 ? this._phoneCards[0] : null;

    private ResolvedPhoneCard? SecondaryPhoneCard => this._phoneCards.Count > 1 ? this._phoneCards[1] : null;

    private string PhonePlayEmptyMessage => this._phoneResolution.EmptyReason switch
    {
        PhonePlayNetwork.EmptyReasonPhonePlayDisabled =>
            L("Play on Phone is switched off for this server.", "Chức năng chơi trên điện thoại đang tắt với server này."),
        PhonePlayNetwork.EmptyReasonInvalidPublicAddress =>
            L("The configured public address isn't a valid host name or IP address. Update it in Host settings or set a Tunnel URL.", "Địa chỉ công khai hiện tại không phải tên miền hay địa chỉ IP hợp lệ. Hãy sửa trong Cài đặt server hoặc nhập URL Tunnel."),
        PhonePlayNetwork.EmptyReasonNoUsableFallback when this._phoneResolution.HasHiddenTailscale =>
            L("No QR code: the public address points only to this computer (localhost), no home Wi-Fi/LAN address was found, and Tailscale for players is turned off. Turn on \"Show the Tailscale address to players\" below, connect to Wi-Fi/LAN, or set a Public address / Tunnel URL.", "Chưa tạo mã QR: địa chỉ công khai đang trỏ về chính máy này (localhost), không tìm thấy địa chỉ mạng Wi-Fi/LAN gia đình và Tailscale cho người chơi đang tắt. Hãy bật \"Hiện địa chỉ Tailscale cho người chơi\" bên dưới, kết nối Wi-Fi/LAN, hoặc nhập Địa chỉ công khai / URL Tunnel."),
        PhonePlayNetwork.EmptyReasonNoUsableFallback =>
            L("No QR code: the public address points only to this computer (localhost), so a phone scanning it would open itself, and no home network or shown Tailscale address was found. Connect this computer to Wi-Fi/LAN, enable Tailscale for players, or set a Public address / Tunnel URL.", "Chưa tạo mã QR: địa chỉ công khai đang trỏ về chính máy này (localhost) nên điện thoại quét vào sẽ tự mở chính nó, và chưa tìm thấy địa chỉ mạng gia đình hoặc Tailscale nào được bật. Hãy kết nối máy này với Wi-Fi/LAN, bật Tailscale cho người chơi, hoặc nhập Địa chỉ công khai / URL Tunnel."),
        _ =>
            L("Set a Public address or Tunnel URL to generate a QR code.", "Nhập Địa chỉ công khai hoặc Tunnel URL để tạo mã QR."),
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

    private bool _loadStarted;
    private string? _loadError;

    /// <inheritdoc />
    protected override Task OnInitializedAsync()
    {
        this._subscribedGate = this.FeatureGate;
        this._subscribedGate.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        this._isLoading = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !this._loadStarted)
        {
            this._loadStarted = true;
            _ = this.LoadHostProfileAsync();
        }

        return Task.CompletedTask;
    }

    private async Task LoadHostProfileAsync()
    {
        try
        {
            var settings = this.SettingsService.Load();
            this._publicAddress = settings.PublicAddress;
            this._gameAddress = settings.GameAddress?.Trim() ?? string.Empty;
            this._gameAddressRefreshSeconds = settings.GameAddressRefreshSeconds;
            this._webPort = settings.WebPort > 0 ? settings.WebPort : 8080;
            this._showTailscaleToPlayers = settings.ShowTailscaleToPlayers;
            this.LoadPhoneReach();
            var snapshot = await HostBrandResolver.LoadAsync(this.SettingsService, this.ContextProvider, this.Services.GetService<HostBrandState>(), this.FeatureGate).ConfigureAwait(true);
            this._brand = snapshot.Brand;
            this._brandName = snapshot.EffectiveName;
            this._brandMonogram = snapshot.Monogram;
            this._brandLogoUrl = snapshot.AdminLogoUrl;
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
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            this._loadError = L(
                "Host profile settings could not be read. Check the file permissions and reload.",
                "Không thể đọc tệp cài đặt hồ sơ server. Hãy kiểm tra quyền truy cập tệp rồi tải lại.");
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "The host profile could not be loaded."));
        }
        finally
        {
            this._isLoading = false;
            if (!this._disposed)
            {
                await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
            }
        }
    }

    private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
    {
        if (this._disposed)
        {
            return;
        }

        _ = this._language.InvokeAsync(this.InvokeAsync, async () =>
        {
            if (this._disposed)
            {
                return;
            }

            var snapshot = await HostBrandResolver.LoadAsync(this.SettingsService, this.ContextProvider, this.Services.GetService<HostBrandState>(), this.FeatureGate).ConfigureAwait(true);
            if (!this._disposed)
            {
                this._brand = snapshot.Brand;
                this._brandName = snapshot.EffectiveName;
                this._brandMonogram = snapshot.Monogram;
                this._brandLogoUrl = snapshot.AdminLogoUrl;
                this.RefreshPhoneReach();
                this.StateHasChanged();
            }
        });
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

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

        this.RefreshPhoneReach();
    }

    private void RefreshPhoneReach()
    {
        this._phoneResolution = PhonePlayNetwork.ResolveHostProfilePhoneReach(
            this._publicAddress,
            this._tunnelUrl,
            this.IsAutoTunnelAllowed,
            this._webPort,
            HostFeatureSource.IsAllowed(HostFeatureKeys.PhonePlay),
            this._showTailscaleToPlayers,
            HostFeatureSource.IsAllowed(HostFeatureKeys.Tailscale),
            this.FindHomeNetworkAddress,
            this.FindTailscaleAddress);
        this._phoneCards = this._phoneResolution.Targets
            .Select(target => new ResolvedPhoneCard(target.Kind, target.Url, BuildQrSvg(target.Url)))
            .ToList();
    }

    private Task OnTailscaleShownChangedAsync(bool shown)
    {
        this._showTailscaleToPlayers = shown;
        this.RefreshPhoneReach();
        return Task.CompletedTask;
    }

    private string PhoneCardLabel(string kind) => kind switch
    {
        PhonePlayNetwork.HomeKind => L("Home network (Wi-Fi / LAN)", "Mạng gia đình (Wi-Fi / LAN)"),
        PhonePlayNetwork.TailscaleKind => L("Tailscale", "Tailscale"),
        PhonePlayNetwork.TunnelKind => L("Tunnel / custom public URL", "URL Tunnel / công khai tùy chỉnh"),
        _ => L("Phone / browser play URL", "Đường dẫn chơi trên điện thoại / trình duyệt"),
    };

    private static string BuildQrSvg(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data);
        return svg.GetGraphic(3, "#000000", "#ffffff", drawQuietZones: true);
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
            this._phoneReachError = DisabledFeatureMessage(this.IsAutoTunnelHostPaused);
            return Task.CompletedTask;
        }

        if (!this.IsDirectoryListingAllowed && this._directoryOptIn)
        {
            this._phoneReachError = DisabledFeatureMessage(this.IsDirectoryListingHostPaused);
            return Task.CompletedTask;
        }

        if (this._directoryOptIn && !this._hubLinkStatus.IsLinked)
        {
            this._phoneReachError = L(
                "Sign in with your HNMO Hub account first before listing this server publicly.",
                "Hãy đăng nhập tài khoản HNMO Hub trước khi hiển thị server công khai.");
            return Task.CompletedTask;
        }

        if (tunnel.Length > 0 && !PhonePlayNetwork.TryValidateHttpUrl(tunnel, out tunnel))
        {
            this._phoneReachError = L("The tunnel URL must be a valid http:// or https:// URL without credentials or spaces.", "URL tunnel phải là địa chỉ http:// hoặc https:// hợp lệ, không chứa tài khoản hay khoảng trắng.");
            return Task.CompletedTask;
        }

        if (this._directoryOptIn)
        {
            var candidateUrl = tunnel.Length > 0
                ? tunnel
                : (!string.IsNullOrWhiteSpace(this._publicAddress) ? $"https://{this._publicAddress.Trim()}" : string.Empty);
            if (!IsPublicDirectoryAddress(candidateUrl))
            {
                this._phoneReachError = L(
                    "Only a public https:// address can be listed publicly. Private, localhost, and Tailscale addresses are not allowed.",
                    "Chỉ địa chỉ https:// công khai mới được đưa lên danh sách server công khai. Không cho phép địa chỉ nội bộ, localhost hoặc Tailscale.");
                return Task.CompletedTask;
            }
        }

        this._saving = true;
        try
        {
            this._tunnelUrl = tunnel;
            this._directoryLabel = label.Length > 40 ? label[..40] : label;
            var payload = new HostPhoneReachSettings(this._tunnelUrl, this._directoryOptIn, this._directoryLabel);
            HnmoStateStore.OpenShared(ResolvePhoneReachStatePath())?.WriteSection(PhoneReachSection, payload, JsonSerializerOptions.Default);
            this.RefreshPhoneReach();
            this.ToastService.ShowSuccess(L("Phone-reach & directory settings saved.", "Đã lưu cài đặt điện thoại & danh bạ."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._phoneReachError = L("The settings couldn't be saved because the save file is in use. Please try again.", "Không lưu được cài đặt vì tệp lưu đang được dùng. Vui lòng thử lại.");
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

            this._directoryOptIn = false;
            try
            {
                var payload = new HostPhoneReachSettings(this._tunnelUrl, PublicDirectoryOptIn: false, this._directoryLabel);
                HnmoStateStore.OpenShared(ResolvePhoneReachStatePath())?.WriteSection(PhoneReachSection, payload, JsonSerializerOptions.Default);
                await DeveloperHub.SyncDirectoryAsync(new DeveloperHub.DirectorySyncInput(false, string.Empty, string.Empty)).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                // Best-effort cleanup on unlink.
            }

            this.ToastService.ShowSuccess(L("HNMO Hub account unlinked cleanly without stopping running seasons.", "Đã hủy liên kết tài khoản HNMO Hub mà không dừng các season đang chạy."));
        }
        finally
        {
            this._hubLinkBusy = false;
        }
    }

    private static bool IsPublicDirectoryAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.Host.Trim().ToLowerInvariant();
        if (host.Length == 0
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.Contains("github.com", StringComparison.Ordinal))
        {
            return false;
        }

        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            return !HostSettingsValidator.IsPrivateOrLoopbackAddress(ip)
                && !HostSettingsValidator.IsTailscaleIpv4(ip);
        }

        return true;
    }

    private sealed record HostPhoneReachSettings(string TunnelUrl, bool PublicDirectoryOptIn, string PublicDirectoryLabel);

    private sealed record ResolvedPhoneCard(string Kind, string Url, string QrSvg);
}
