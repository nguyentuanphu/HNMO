// <copyright file="AdminGiftAuthorityService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;

/// <summary>
/// Enforces K3 host gift authority, host-delegated admin permissions, per-day limits,
/// mandatory 10-character reasons for delegates, and host gift defaults.
/// </summary>
public static class AdminGiftAuthorityService
{
    /// <summary>Minimum reason length required when a delegated admin gives items or coins.</summary>
    public const int DelegateMinimumReasonLength = 10;

    /// <summary>Gets or sets an optional <see cref="HostSettings"/> file path override (used by tests).</summary>
    internal static string? HostSettingsPathOverride { get; set; }

    /// <summary>Loads the active <see cref="HostSettings"/>.</summary>
    /// <returns>The loaded or default settings.</returns>
    public static HostSettings LoadHostSettings()
    {
        var path = HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return HostSettingsStore.TryLoad(path) ?? new HostSettings();
    }

    /// <summary>Saves updated <see cref="HostSettings"/>.</summary>
    /// <param name="settings">The settings to persist.</param>
    public static void SaveHostSettings(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var path = HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        HostSettingsStore.Save(path, settings);
    }

    /// <summary>Returns whether <paramref name="actor"/> is the host account.</summary>
    /// <param name="actor">The authenticated admin actor.</param>
    /// <param name="settings">The host settings.</param>
    /// <returns><see langword="true"/> when <paramref name="actor"/> is the host.</returns>
    public static bool IsHost(AdminActor actor, HostSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        settings ??= LoadHostSettings();
        if (string.IsNullOrWhiteSpace(settings.HostLoginName))
        {
            var settingsPath = HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
            return System.IO.File.Exists(settingsPath)
                ? string.Equals(actor.Name, "admin", StringComparison.OrdinalIgnoreCase)
                : actor.Roles.Contains(AdminRoles.Administrator, StringComparer.OrdinalIgnoreCase);
        }

        return string.Equals(actor.Name, settings.HostLoginName, StringComparison.OrdinalIgnoreCase)
               || string.Equals(actor.Id, settings.HostLoginName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates whether <paramref name="actor"/> may give <paramref name="itemCount"/> items and
    /// <paramref name="coinCount"/> coins with <paramref name="reason"/>.
    /// </summary>
    /// <param name="actor">The authenticated admin actor.</param>
    /// <param name="reason">The operational reason.</param>
    /// <param name="itemCount">Total item pieces being created/given.</param>
    /// <param name="coinCount">Total coins being granted.</param>
    /// <param name="audit">Optional audit repository for checking daily delegate usage.</param>
    /// <param name="settings">Optional host settings override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async ValueTask AuthorizeGiftAsync(
        AdminActor actor,
        string? reason,
        int itemCount,
        int coinCount,
        IAdminAuditRepository? audit = null,
        HostSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        settings ??= LoadHostSettings();
        if (IsHost(actor, settings))
        {
            return;
        }

        var rule = settings.GiftDelegates.FirstOrDefault(d =>
            string.Equals(d.LoginName, actor.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.LoginName, actor.Id, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
        {
            throw new AdminOperationException(
                "Only the host account or host-delegated admins may give items or coins.",
                AdminOperationErrorKind.Forbidden);
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < DelegateMinimumReasonLength)
        {
            throw new AdminOperationException(
                $"Delegated admins must enter a reason of at least {DelegateMinimumReasonLength} characters.",
                AdminOperationErrorKind.InvalidInput);
        }

        if (audit is { } auditRepo && (rule.DailyItemLimit.HasValue || rule.DailyCoinLimit.HasValue))
        {
            var (usedItems, usedCoins) = await CountTodayUsageAsync(actor, auditRepo, cancellationToken).ConfigureAwait(false);
            if (rule.DailyItemLimit is { } maxItems && usedItems + itemCount > maxItems)
            {
                throw new AdminOperationException(
                    $"Daily item gift limit ({maxItems}) exceeded for delegated admin {actor.Name}.",
                    AdminOperationErrorKind.Forbidden);
            }

            if (rule.DailyCoinLimit is { } maxCoins && usedCoins + coinCount > maxCoins)
            {
                throw new AdminOperationException(
                    $"Daily coin gift limit ({maxCoins}) exceeded for delegated admin {actor.Name}.",
                    AdminOperationErrorKind.Forbidden);
            }
        }
    }

    /// <summary>Resolves whether an item should be bound based on host default and optional per-gift override.</summary>
    /// <param name="perGiftOverride">Optional per-gift override.</param>
    /// <param name="settings">Optional host settings.</param>
    /// <returns><see langword="true"/> when bound.</returns>
    public static bool ResolveBound(bool? perGiftOverride, HostSettings? settings = null)
        => perGiftOverride ?? (settings ?? LoadHostSettings()).GiftBoundByDefault;

    private static async Task<(int Items, int Coins)> CountTodayUsageAsync(
        AdminActor actor,
        IAdminAuditRepository audit,
        CancellationToken cancellationToken)
    {
        var todayLocal = HostSettings.ConvertFromUtc(DateTime.UtcNow).Date;
        IReadOnlyList<AdminAuditEntry> entries;
        try
        {
            (entries, _) = await audit.ReadAsync(0, 100, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return (0, 0);
        }

        var totalItems = 0;
        var totalCoins = 0;
        foreach (var entry in entries)
        {
            if (!string.Equals(entry.Outcome, "Succeeded", StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(entry.PrincipalId, actor.Id, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entry.PrincipalName, actor.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (HostSettings.ConvertFromUtc(DateTime.SpecifyKind(entry.StartedAt, DateTimeKind.Utc)).Date != todayLocal)
            {
                continue;
            }

            if (entry.Operation is not ("gift_box_send" or "gift_code_save" or "gm_item_command" or "admin_inventory_edit"))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(entry.ArgumentsJson);
                if (doc.RootElement.TryGetProperty("itemCount", out var itemProp) && itemProp.TryGetInt32(out var ic))
                {
                    totalItems += Math.Max(0, ic);
                }

                if (doc.RootElement.TryGetProperty("coinCount", out var coinProp) && coinProp.TryGetInt32(out var cc))
                {
                    totalCoins += Math.Max(0, cc);
                }
            }
            catch (JsonException)
            {
            }
        }

        return (totalItems, totalCoins);
    }
}
