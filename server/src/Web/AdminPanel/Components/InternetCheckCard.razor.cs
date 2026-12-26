// <copyright file="InternetCheckCard.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The card with which the host lets the hub try the public ports from the internet.
/// </summary>
public partial class InternetCheckCard : ComponentBase, IDisposable
{
    private readonly PageLanguage _language = new();

    private InternetCheckResult? _result;
    private IHubFeatureGate? _subscribedGate;
    private bool _linked;
    private bool _busy;
    private bool _disposed;

    /// <summary>Gets or sets an optional Hub-link status hint supplied by the parent page.</summary>
    [Parameter]
    public bool? HubLinked { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private bool IsOpenPortsAllowed => InternetCheckPlan.IsAllowed();

    private bool IsEffectivelyLinked => this._linked && (HostFeatureSource.Current()?.IsLinked ?? true);

    private bool CanRun => this.IsOpenPortsAllowed && this.IsEffectivelyLinked;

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
        this._linked = this.HubLinked ?? this.IsLinked();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (this.HubLinked is { } hubLinked)
        {
            this._linked = hubLinked;
        }
    }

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
                this._linked = this.HubLinked ?? this.IsLinked();
                this.StateHasChanged();
            }
        });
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
            // Asked anew: the role, the link, or the open-ports rule can have changed while the page was open.
            this._linked = this.IsLinked();
            if (!this.CanRun)
            {
                return;
            }

            if (await this.IsAdministratorAsync().ConfigureAwait(true)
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
