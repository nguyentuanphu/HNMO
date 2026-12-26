// <copyright file="GmManager.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Threading;
using HNMO.GameLogic.PlugIns.GmManager;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;

/// <summary>Code-behind for <see cref="GmManager"/> (ROADMAP 14.17 + 14.11).</summary>
public partial class GmManager
{
    [Inject]
    private ILogger<GmManager> Logger { get; set; } = null!;

    private static readonly TimeZoneInfo SydneyZone = HnmoTime.ResolveZone(null);

    private static readonly GmPermission[] PermissionFlags =
    [
        GmPermission.Announce,
        GmPermission.MoveSummonGoto,
        GmPermission.SpawnMonsterBoss,
        GmPermission.StartEvent,
        GmPermission.InspectInventory,
        GmPermission.MuteKick,
        GmPermission.EditCharacter,
    ];

    private IReadOnlyList<GmAssignment> _assignments = [];
    private IReadOnlyList<GmCommandAuditEntry> _audits = [];
    private bool _requireListed;
    private string _policyReason = IsVi ? "Cập nhật chính sách bảo mật" : "Security policy update";
    private string _characterName = string.Empty;
    private string _assignReason = string.Empty;
    private bool _forceExpandAssign;
    private bool _promoteOffline = true;
    private GmPermission _selectedPermissions = GmPermission.Announce | GmPermission.MoveSummonGoto | GmPermission.InspectInventory;
    private bool _busy;
    private bool _isLoading = true;
    private bool _accessDenied;
    private bool _loadError;
    private bool _disposed;
    private string _error = string.Empty;
    private string _status = string.Empty;

    [Inject]
    private GmManagerOperations Operations { get; set; } = null!;

    private static bool IsVi =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await this.ReloadAsync().ConfigureAwait(true);
            if (!this._disposed)
            {
                this.StateHasChanged();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed = true;

    private static string CommandsOf(GmPermission permission) =>
        string.Join(", ", GmCommandPermissionCatalog.AllMappings.Where(entry => entry.Value == permission).Select(entry => entry.Key).Order(StringComparer.Ordinal));

    private static string FormatSydney(DateTime utc)
    {
        var safeUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var sydney = TimeZoneInfo.ConvertTimeFromUtc(safeUtc, SydneyZone);
        return sydney.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private string L(string en, string vi) => IsVi ? vi : en;

    private static string FormatAuditOutcome(string outcome)
    {
        if (!IsVi || string.IsNullOrWhiteSpace(outcome))
        {
            return outcome;
        }

        if (string.Equals(outcome, "Allowed", StringComparison.Ordinal))
        {
            return "Cho phép";
        }

        if (string.Equals(outcome, "Allowed (legacy unlisted GM)", StringComparison.Ordinal))
        {
            return "Cho phép (GM cũ chưa liệt kê)";
        }

        if (string.Equals(outcome, "Denied (GM not listed in GM Manager)", StringComparison.Ordinal))
        {
            return "Từ chối (GM chưa có trong Quản lý GM)";
        }

        const string missingPrefix = "Denied (missing ";
        if (outcome.StartsWith(missingPrefix, StringComparison.Ordinal) && outcome.EndsWith(")", StringComparison.Ordinal))
        {
            var missing = outcome[missingPrefix.Length..^1];
            return $"Từ chối (thiếu {missing})";
        }

        return outcome;
    }

    private bool HasPermission(GmPermission flag) => (this._selectedPermissions & flag) == flag;

    private void TogglePermission(GmPermission flag, bool checkedState)
    {
        if (checkedState)
        {
            this._selectedPermissions |= flag;
        }
        else
        {
            this._selectedPermissions &= ~flag;
        }
    }

    private void SelectForEdit(GmAssignment gm)
    {
        this._characterName = gm.CharacterName;
        this._selectedPermissions = gm.Permissions;
        this._assignReason = gm.Notes;
        this._forceExpandAssign = true;
    }

    private async Task ReloadAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._isLoading = true;
        this._accessDenied = false;
        this._loadError = false;
        this._error = string.Empty;
        try
        {
            var (assignments, requireListed, audits) = await this.Operations.LoadAsync(CancellationToken.None).ConfigureAwait(true);
            if (this._disposed)
            {
                return;
            }

            this._assignments = assignments;
            this._requireListed = requireListed;
            this._audits = audits;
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
            this._error = AdminHostError.ForHost(ex, this.Logger, "GmManager.ReloadAsync failed");
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SavePolicyAsync()
    {
        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            await this.Operations.SetRequireListedAsync(this._requireListed, this._policyReason, CancellationToken.None).ConfigureAwait(true);
            await this.ReloadAsync().ConfigureAwait(true);
            this._status = this.L("Saved GM enforcement policy.", "Đã lưu chính sách kiểm tra GM.");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "GmManager.SavePolicyAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task SaveAssignmentAsync()
    {
        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            var saved = await this.Operations.AssignGmAsync(
                this._characterName,
                this._selectedPermissions,
                this._promoteOffline,
                this._assignReason,
                CancellationToken.None).ConfigureAwait(true);
            await this.ReloadAsync().ConfigureAwait(true);
            this._status = this.L(
                $"Updated GM permissions for {saved.CharacterName}.",
                $"Đã cập nhật quyền GM cho {saved.CharacterName}.");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "GmManager.SaveAssignmentAsync failed");
        }
        finally
        {
            this._busy = false;
        }
    }

    private async Task RevokeAsync(string characterName)
    {
        this._error = string.Empty;
        this._status = string.Empty;
        this._busy = true;
        try
        {
            var reason = string.IsNullOrWhiteSpace(this._assignReason) ? "GM access revoked" : this._assignReason;
            await this.Operations.RevokeGmAsync(characterName, reason, CancellationToken.None).ConfigureAwait(true);
            await this.ReloadAsync().ConfigureAwait(true);
            this._status = this.L($"Revoked GM permissions for {characterName}.", $"Đã thu hồi quyền GM của {characterName}.");
        }
        catch (Exception ex)
        {
            this._error = AdminHostError.ForHost(ex, this.Logger, "GmManager.RevokeAsync failed");

            // The permissions may be withdrawn already, although the status of the character couldn't be lowered.
            await this.ReloadAsync().ConfigureAwait(true);
        }
        finally
        {
            this._busy = false;
        }
    }
}
