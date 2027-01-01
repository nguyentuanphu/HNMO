// <copyright file="PendingRestartBanner.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Single deduplicated yellow banner shown when one or more restart-required domains have pending changes (<c>LR-AS-01</c>).
/// </summary>
public partial class PendingRestartBanner : IDisposable
{
    private IPendingRestartCoordinator? _coordinator;
    private IToastService? _toastService;
    private IReadOnlyCollection<RestartRequiredDomain> _pendingDomains = [];
    private bool _countdownActive;
    private string? _errorMessage;
    private bool _disposed;

    /// <summary>Gets or sets the target realm key.</summary>
    [Parameter]
    public string RealmKey { get; set; } = "default";

    /// <summary>Gets or sets an optional administrator override (primarily for tests).</summary>
    [Parameter]
    public bool? IsAdministratorOverride { get; set; }

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        this._disposed = true;
        if (this._coordinator is not null)
        {
            this._coordinator.Changed -= this.OnPendingChanged;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        this._coordinator = this.ServiceProvider.GetService<IPendingRestartCoordinator>();
        this._toastService = this.ServiceProvider.GetService<IToastService>();
        if (this._coordinator is not null)
        {
            this._coordinator.Changed += this.OnPendingChanged;
            this._pendingDomains = this._coordinator.GetPendingDomains(this.RealmKey);
        }
    }

    private static string FormatDomain(RestartRequiredDomain domain) => domain switch
    {
        RestartRequiredDomain.SeasonEnableDisable => L("Season", "Season"),
        RestartRequiredDomain.NetworkPortsOrDatabase => L("Ports / DB", "Cổng / CSDL"),
        RestartRequiredDomain.MapTerrainOrUpgrade => L("Map / Upgrade", "Bản đồ / Nâng cấp"),
        RestartRequiredDomain.Settings => L("Settings", "Cài đặt"),
        _ => domain.ToString(),
    };

    private static string L(string en, string vi)
        => string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? vi
            : en;

    private void OnPendingChanged(object? sender, EventArgs e)
    {
        if (this._disposed || this._coordinator is null)
        {
            return;
        }

        this._pendingDomains = this._coordinator.GetPendingDomains(this.RealmKey);
        try
        {
            _ = this.InvokeAsync(this.StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // Circuit closed.
        }
    }

    private async Task<bool> IsAdministratorAsync()
    {
        if (this.IsAdministratorOverride is { } explicitAdmin)
        {
            return explicitAdmin;
        }

        if (this.AuthenticationStateTask is null)
        {
            return false;
        }

        var state = await this.AuthenticationStateTask.ConfigureAwait(true);
        return state.User.Identity?.IsAuthenticated is true
            && state.User.IsInRole(AdminPolicies.Administrator);
    }

    private async Task ApplyNowAsync()
    {
        if (this._coordinator is null || this._countdownActive)
        {
            return;
        }

        this._errorMessage = null;
        var isAdmin = await this.IsAdministratorAsync().ConfigureAwait(true);
        if (!isAdmin)
        {
            this._errorMessage = L(
                "Administrator permission is required to restart a season.",
                "Cần quyền Quản trị viên để khởi động lại Season.");
            return;
        }

        this._countdownActive = true;
        try
        {
            var (ok, error) = await this._coordinator.TriggerCountdownRestartAsync(this.RealmKey, isAdmin).ConfigureAwait(true);
            if (ok)
            {
                this._pendingDomains = this._coordinator.GetPendingDomains(this.RealmKey);
                this._toastService?.ShowSuccess(L(
                    "Season restarted & new settings active.",
                    "Season đã khởi động lại & cấu hình mới đã có hiệu lực."));
            }
            else
            {
                this._errorMessage = error ?? L("Restart failed.", "Khởi động lại thất bại.");
            }
        }
        finally
        {
            this._countdownActive = false;
        }
    }

    private async Task CancelCountdownAsync()
    {
        if (this._coordinator is null || !this._countdownActive)
        {
            return;
        }

        var isAdmin = await this.IsAdministratorAsync().ConfigureAwait(true);
        if (await this._coordinator.CancelCountdownRestartAsync(this.RealmKey, isAdmin).ConfigureAwait(true))
        {
            this._countdownActive = false;
        }
    }
}
