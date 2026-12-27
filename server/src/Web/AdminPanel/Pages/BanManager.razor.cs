// <copyright file="BanManager.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>Admin Panel page for managing timed/permanent bans, chat mutes, and salted network/device bans (ROADMAP 14.16).</summary>
public partial class BanManager
{
    [Inject]
    private ILogger<BanManager> Logger { get; set; } = null!;

    private readonly Dictionary<string, string> _unbanReasons = new(StringComparer.Ordinal);
    private IReadOnlyList<BanRecord> _records = Array.Empty<BanRecord>();
    private int _total;
    private static bool SharedHost => HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled();

    private BanTargetKind _kind = BanTargetKind.AccountBan;
    private string _target = string.Empty;
    private bool _permanent;
    private int _durationMinutes = 60;
    private string _reasonEn = string.Empty;
    private string _reasonVi = string.Empty;
    private string _auditReason = string.Empty;
    private string _search = string.Empty;
    private bool _activeOnly = true;
    private bool _busy;
    private bool _isLoading = true;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;
    private string? _statusMessage;
    private bool _statusError;

    [Inject]
    private BanAdminOperations Operations { get; set; } = null!;

    /// <summary>Gets or sets optional pre-filled target from query string (e.g. from <c>/anti-cheat</c>).</summary>
    [SupplyParameterFromQuery(Name = "target")]
    public string? QueryTarget { get; set; }

    /// <summary>Gets or sets optional pre-filled ban kind from query string.</summary>
    [SupplyParameterFromQuery(Name = "kind")]
    public string? QueryKind { get; set; }

    private bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (!string.IsNullOrWhiteSpace(this.QueryTarget))
        {
            this._target = this.QueryTarget.Trim();
            this._search = this._target;
        }

        if (!string.IsNullOrWhiteSpace(this.QueryKind)
            && Enum.TryParse<BanTargetKind>(this.QueryKind, ignoreCase: true, out var parsedKind)
            && Enum.IsDefined(parsedKind))
        {
            this._kind = parsedKind;
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.LoadAsync().ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task LoadAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._isLoading = true;
        this._accessDenied = false;
        this._loadError = false;
        try
        {
            var (items, total) = await this.Operations.SearchAsync(this._search, null, this._activeOnly, 0, 50, default).ConfigureAwait(true);
            if (this._disposed)
            {
                return;
            }

            this._records = items;
            this._total = total;
        }
        catch (HNMO.Web.AdminPanel.Operations.AdminOperationException ex) when (ex.Kind == HNMO.Web.AdminPanel.Operations.AdminOperationErrorKind.Forbidden)
        {
            if (this._disposed)
            {
                return;
            }

            this._accessDenied = true;
        }
        catch (Exception ex)
        {
            if (this._disposed)
            {
                return;
            }

            this._loadError = true;
            this._statusError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "BanManager.LoadAsync failed");
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private string GetUnbanReason(string id)
        => this._unbanReasons.GetValueOrDefault(id) ?? string.Empty;

    private void SetUnbanReason(string id, string? value)
        => this._unbanReasons[id] = value ?? string.Empty;

    private async Task IssueAsync()
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._statusError = false;
        this._statusMessage = null;
        try
        {
            DateTime? expiresUtc = this._permanent ? null : DateTime.UtcNow.AddMinutes(Math.Clamp(this._durationMinutes, 1, 5256000));
            var created = await this.Operations.IssueAsync(
                this._kind,
                this._target,
                this._reasonEn,
                this._reasonVi,
                expiresUtc,
                this._auditReason,
                default).ConfigureAwait(true);

            this._target = string.Empty;
            this._reasonEn = string.Empty;
            this._reasonVi = string.Empty;
            this._auditReason = string.Empty;
            this._statusMessage = L($"Applied {created.Kind} for {created.TargetDisplay}.", $"Đã áp dụng {created.Kind} cho {created.TargetDisplay}.");
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._statusError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "BanManager.IssueAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task LiftAsync(string recordId)
    {
        if (this._busy)
        {
            return;
        }

        this._busy = true;
        this._statusError = false;
        this._statusMessage = null;
        try
        {
            var reason = this.GetUnbanReason(recordId);
            var lifted = await this.Operations.LiftAsync(recordId, reason, default).ConfigureAwait(true);
            this._unbanReasons.Remove(recordId);
            this._statusMessage = L($"Lifted restriction on {lifted.TargetDisplay}.", $"Đã gỡ hạn chế cho {lifted.TargetDisplay}.");
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this._statusError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "BanManager.LiftAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }
}
