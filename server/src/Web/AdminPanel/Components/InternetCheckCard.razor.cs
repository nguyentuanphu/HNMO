// <copyright file="InternetCheckCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The card with which the host lets the hub try the public ports from the internet.
/// </summary>
public partial class InternetCheckCard : ComponentBase
{
    private InternetCheckResult? _result;
    private bool _linked;
    private bool _busy;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <inheritdoc />
    protected override void OnInitialized() => this._linked = this.IsLinked();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string NameOf(InternetCheckItem item)
    {
        var part = item.Role switch
        {
            "web" => L("Web game", "Game web"),
            "connect" => L("server list", "danh sách máy chủ"),
            "classicConnect" => L("server list for the old Windows game", "danh sách máy chủ cho bản game Windows cũ"),
            "chat" => L("friends chat", "chat bạn bè"),
            "httpsRoot" => L("Website (https)", "Trang web (https)"),
            "seasonsJson" => L("Website: list of seasons", "Trang web: danh sách season"),
            _ => L("game", "game"),
        };
        if (!HnmoSeasonInstance.TryParse(item.Season, out var season))
        {
            return part;
        }

        var descriptor = HnmoSeasonInstance.Describe(season);
        return $"{L(descriptor.DisplayName, descriptor.DisplayNameVi)}: {part}";
    }

    private static string StateText(InternetCheckItem item) => item.State switch
    {
        InternetCheckState.Closed when item.IsOptional => L("Closed (that is fine)", "Đang đóng (không sao)"),
        InternetCheckState.Open => L("Open", "Đang mở"),
        InternetCheckState.Closed => L("Closed", "Đang đóng"),
        _ => L("Not tested", "Chưa kiểm tra được"),
    };

    private static string StateClass(InternetCheckItem item) => item.State switch
    {
        InternetCheckState.Closed when item.IsOptional => "text-muted",
        InternetCheckState.Open => "text-success",
        InternetCheckState.Closed => "text-danger",
        _ => "text-muted",
    };

    private static string Summary(IReadOnlyList<InternetCheckItem> items)
    {
        var closed = items.Count(i => i.State == InternetCheckState.Closed && !i.IsOptional);
        var untested = items.Count(i => i.State == InternetCheckState.NotTested);
        if (closed > 0)
        {
            return L($"{closed} of {items.Count} can't be reached from the internet.", $"{closed} trong {items.Count} mục không kết nối được từ Internet.");
        }

        return untested > 0
            ? L($"Nothing is closed, but {untested} of {items.Count} could not be tested.", $"Không có mục nào bị đóng, nhưng {untested} trong {items.Count} mục chưa kiểm tra được.")
            : L("Everything players need can be reached from the internet.", "Mọi thứ người chơi cần đều kết nối được từ Internet.");
    }

    private bool IsLinked() =>
        (this.ServiceProvider.GetService<IHostHubLinkService>()?.GetOfflineStatus() ?? DeveloperHub.IsHostLinkedToHub()).IsLinked;

    private async Task RunAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._result = null;
        try
        {
            // Asked anew: the role or the link can have been taken away while the page was open.
            this._linked = this.IsLinked();
            if (this._linked && await this.IsAdministratorAsync().ConfigureAwait(true)
                && this.ServiceProvider.GetService<IInternetCheckService>() is { } check)
            {
                this._result = await check.RunAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            this.ServiceProvider.GetService<ILogger<InternetCheckCard>>()?.LogWarning(ex, "The internet check failed.");
            this._result = new InternetCheckResult([], "The check could not be finished. Please try again later.", "Không hoàn thành được lần kiểm tra. Vui lòng thử lại sau.");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task<bool> IsAdministratorAsync()
    {
        if (this.ServiceProvider.GetService<AuthenticationStateProvider>() is not { } authentication
            || this.ServiceProvider.GetService<IAuthorizationService>() is not { } authorization)
        {
            return false;
        }

        var state = await authentication.GetAuthenticationStateAsync().ConfigureAwait(true);
        return (await authorization.AuthorizeAsync(state.User, AdminPolicies.Administrator).ConfigureAwait(true)).Succeeded;
    }
}
