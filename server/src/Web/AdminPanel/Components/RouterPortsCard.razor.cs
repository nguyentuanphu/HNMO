// <copyright file="RouterPortsCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The card with which the host lets HNMO open the ports of the running seasons in the router. Only on the host's computer.
/// </summary>
public partial class RouterPortsCard : ComponentBase
{
    private UpnpStatusSnapshot? _status;
    private bool _includeWeb;
    private bool _understood;
    private bool _busy;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private IUpnpPortForwardingService Ports => this.ServiceProvider.GetRequiredService<IUpnpPortForwardingService>();

    private bool CanChange => this._status is { ErrorCode: not (UpnpErrorCodes.HostOnly or UpnpErrorCodes.LauncherUnavailable) };

    private string StateClass => this._status?.State switch
    {
        UpnpServiceState.Active when this._status.Mappings.Count > 0 => "text-bg-success",
        UpnpServiceState.Partial or UpnpServiceState.Unavailable or UpnpServiceState.Error => "text-bg-warning",
        _ => "text-bg-secondary",
    };

    /// <summary>Gets a value indicating whether HNMO opened ports before, but the last talk with the router failed.</summary>
    private bool IsUncertain => this._status is { State: UpnpServiceState.Error or UpnpServiceState.Unavailable } status && status.Mappings.Any(m => m.Mapped);

    private string StateText => this._status switch
    {
        null => "-",
        { State: UpnpServiceState.Active, Mappings.Count: > 0 } => L("Open", "Đang mở"),
        { State: UpnpServiceState.Active } => L("Waiting for a season", "Đang chờ season"),
        { State: UpnpServiceState.Partial } => L("Partly open", "Mở một phần"),
        { State: UpnpServiceState.Discovering } => L("Asking the router", "Đang hỏi router"),
        { Enabled: true } when this.IsUncertain => L("Not certain", "Chưa chắc chắn"),
        { Enabled: true } => L("Not open", "Chưa mở được"),
        _ => L("Off", "Đang tắt"),
    };

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (await this.IsAdministratorAsync().ConfigureAwait(true))
        {
            this.Show(await this.Ports.GetStatusAsync().ConfigureAwait(true));
        }
    }

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string NameOf(string role, string? season)
    {
        var part = role switch
        {
            "Web" => L("Web game", "Game web"),
            "ConnectServer" => L("server list", "danh sách máy chủ"),
            "ChatServer" => L("friends chat", "chat bạn bè"),
            _ => L("game", "game"),
        };
        if (season is null)
        {
            return part;
        }

        var descriptor = HnmoSeasonInstance.Describe(season);
        return $"{L(descriptor.DisplayName, descriptor.DisplayNameVi)}: {part}";
    }

    private static string ErrorText(string? code) => code switch
    {
        UpnpErrorCodes.PermissionDenied => L("The router refused. Allow UPnP in the router's settings.", "Router từ chối. Hãy bật UPnP trong cài đặt của router."),
        UpnpErrorCodes.PortConflict => L("Another device already uses this port in the router.", "Một thiết bị khác đã dùng cổng này trên router."),
        UpnpErrorCodes.PermanentOnly => L("Your router only opens ports without an end. HNMO doesn't do that, because they would stay open after a crash. Open the port by hand in the router's settings.", "Router của bạn chỉ mở cổng vĩnh viễn. HNMO không làm vậy vì cổng sẽ vẫn mở nếu máy bị tắt đột ngột. Hãy tự mở cổng trong cài đặt của router."),
        UpnpErrorCodes.Timeout => L("The router did not answer in time. HNMO tries again by itself.", "Router không trả lời kịp. HNMO sẽ tự thử lại."),
        UpnpErrorCodes.InvalidPortRefused => L("HNMO never opens this port.", "HNMO không bao giờ mở cổng này."),
        _ => L("The router did not open it. HNMO tries again by itself.", "Router chưa mở được. HNMO sẽ tự thử lại."),
    };

    private string? ProblemText(UpnpStatusSnapshot status) => status.ErrorCode switch
    {
        null or UpnpErrorCodes.Disabled or UpnpErrorCodes.IpWarningRequired => null,
        UpnpErrorCodes.NeedsGoogleAccount => L("Opening ports in the router needs a Google account. Sign in with Google on the Host profile page.", "Cần đăng nhập Google để mở cổng trên router. Hãy đăng nhập ở trang Hồ sơ máy chủ."),
        UpnpErrorCodes.HostOnly => L("This can only be changed on the computer on which HNMO runs.", "Chỉ có thể thay đổi mục này trên máy đang chạy HNMO."),
        UpnpErrorCodes.LauncherUnavailable => L("HNMO's launcher does not answer. Start HNMO with its start file.", "Trình khởi chạy HNMO không trả lời. Hãy mở HNMO bằng tệp khởi động."),
        UpnpErrorCodes.NoGateway => L("No router was found which can open ports by itself. Switch on UPnP in the router, open the ports there by hand, or use a Cloudflare Tunnel for the web game.", "Không tìm thấy router có thể tự mở cổng. Hãy bật UPnP trên router, tự mở cổng trên đó, hoặc dùng Cloudflare Tunnel cho game web."),
        UpnpErrorCodes.CgnatDetected => L("Your internet provider shares one public address among several customers, so no port can be opened from here. Ask the provider for an own public address, or use a Cloudflare Tunnel for the web game.", "Nhà mạng của bạn dùng chung một địa chỉ công khai cho nhiều khách hàng nên không thể mở cổng từ đây. Hãy xin nhà mạng địa chỉ công khai riêng, hoặc dùng Cloudflare Tunnel cho game web."),
        UpnpErrorCodes.PartialMapping when !status.Enabled => L("Some ports could not be closed in the router. They close by themselves within an hour.", "Một số cổng chưa đóng được trên router. Chúng sẽ tự đóng trong vòng một giờ."),
        UpnpErrorCodes.PartialMapping => L("Some ports could not be opened; the list names the reason.", "Một số cổng chưa mở được; xem lý do trong danh sách."),
        _ => ErrorText(status.ErrorCode),
    };

    private Task OpenAsync() => this.RunAsync(() => this.Ports.ApplyAsync(new UpnpApplyOptions(true, this._includeWeb, IncludeGamePorts: true, AcknowledgeIpExposure: this._understood)));

    private Task CloseAsync() => this.RunAsync(() => this.Ports.ApplyAsync(new UpnpApplyOptions(false, IncludeWebPort: false)));

    private Task TryAgainAsync() => this.RunAsync(() => this.Ports.RefreshAsync());

    private async Task RunAsync(Func<Task<UpnpStatusSnapshot>> work)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        try
        {
            if (await this.IsAdministratorAsync().ConfigureAwait(true))
            {
                this.Show(await work().ConfigureAwait(true));
            }
        }
        finally
        {
            this._busy = false;
        }
    }

    private void Show(UpnpStatusSnapshot status)
    {
        this._status = status;
        this._understood = false;
    }

    private async Task<bool> IsAdministratorAsync()
    {
        // Asked anew before each change: the role can have been taken away while the page was open.
        if (this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authentication
            || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization
            || this.ServiceProvider.GetService<IUpnpPortForwardingService>() is null)
        {
            return false;
        }

        var state = await authentication.GetAuthenticationStateAsync().ConfigureAwait(true);
        return (await authorization.AuthorizeAsync(state.User, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded;
    }
}
