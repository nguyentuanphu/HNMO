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

    /// <summary>
    /// The audit operations that give items or coins. Their argument JSON carries <c>itemCount</c> and <c>coinCount</c>
    /// at the top level, and they count towards a delegate's daily limits.
    /// </summary>
    public static readonly IReadOnlyCollection<string> GiftOperations =
    [
        "gift_box_send",
        "gift_code_save",
        "players_give_item",
        "characters_add_item",
        "characters_update",
        "character_tools_edit_offline",
        "admin_inventory_edit",
        "cashshop_grant",
        "cashshop_set_balance",
        GmGiftAuthority.AuditOperation,
    ];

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

    /// <summary>
    /// Returns whether <paramref name="actorName"/> / <paramref name="actorId"/> is the host account. The host is the
    /// login saved in <see cref="HostSettings.HostLoginName"/>. An install from before K3 has none saved; then the host is
    /// the earliest created, enabled Administrator (saved once, so it can't change later). No login name such as "admin"
    /// is ever the host by itself, and without admin users nobody is.
    /// </summary>
    /// <param name="actorName">The admin login name.</param>
    /// <param name="actorId">The admin's stable id.</param>
    /// <param name="users">The admin users, to find the host of an install from before K3.</param>
    /// <param name="settings">Optional host settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the actor is the host.</returns>
    public static async ValueTask<bool> IsHostAsync(string actorName, string? actorId, IAdminUserRepository? users, HostSettings? settings = null, CancellationToken cancellationToken = default)
    {
        settings ??= LoadHostSettings();
        if (string.IsNullOrWhiteSpace(settings.HostLoginName) && users is not null)
        {
            var host = (await users.GetAllAsync(cancellationToken).ConfigureAwait(false))
                .Where(u => !u.IsDisabled && AdminRoles.HasAdministrator(u.Roles))
                .OrderBy(u => u.CreatedAt)
                .ThenBy(u => u.Id)
                .FirstOrDefault();
            if (host is not null)
            {
                settings.HostLoginName = host.LoginName;
                SaveHostSettings(settings);
            }
        }

        return !string.IsNullOrWhiteSpace(settings.HostLoginName)
               && (string.Equals(actorName, settings.HostLoginName, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(actorId, settings.HostLoginName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Validates whether <paramref name="actor"/> may give <paramref name="itemCount"/> items and
    /// <paramref name="coinCount"/> coins with <paramref name="reason"/>. Throws when not.
    /// </summary>
    /// <param name="actor">The authenticated admin actor.</param>
    /// <param name="reason">The operational reason.</param>
    /// <param name="itemCount">Total item pieces being created/given.</param>
    /// <param name="coinCount">Total coins being granted.</param>
    /// <param name="audit">The audit repository, for a delegate's daily usage. Required when the delegate has a limit.</param>
    /// <param name="users">The admin users, to find the host of an install from before K3.</param>
    /// <param name="settings">Optional host settings override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public static async ValueTask AuthorizeGiftAsync(
        AdminActor actor,
        string? reason,
        long itemCount,
        long coinCount,
        IAdminAuditRepository? audit,
        IAdminUserRepository? users,
        HostSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        settings ??= LoadHostSettings();
        if (await IsHostAsync(actor.Name, actor.Id, users, settings, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // Read fresh on every call: a revoked delegation stops working at once.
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

        if (rule.DailyItemLimit.HasValue || rule.DailyCoinLimit.HasValue)
        {
            if (audit is null)
            {
                // Fail closed: a limit that can't be counted is not a limit.
                throw new AdminOperationException("The daily gift limit can't be checked right now.", AdminOperationErrorKind.Forbidden);
            }

            (long Items, long Coins) used;
            try
            {
                used = await CountTodayUsageAsync(actor, audit, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                throw new AdminOperationException("The daily gift limit can't be checked right now.", AdminOperationErrorKind.Forbidden);
            }

            if (rule.DailyItemLimit is { } maxItems && used.Items + itemCount > maxItems)
            {
                throw new AdminOperationException(
                    $"Daily item gift limit ({maxItems}) exceeded for delegated admin {actor.Name}.",
                    AdminOperationErrorKind.Forbidden);
            }

            if (rule.DailyCoinLimit is { } maxCoins && used.Coins + coinCount > maxCoins)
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

    private static async Task<(long Items, long Coins)> CountTodayUsageAsync(
        AdminActor actor,
        IAdminAuditRepository audit,
        CancellationToken cancellationToken)
    {
        // "Today" is the host's day (HostSettings time zone); its start in UTC.
        var nowLocal = HostSettings.ConvertFromUtc(DateTime.UtcNow);
        var startUtc = DateTime.SpecifyKind(DateTime.UtcNow - (nowLocal - nowLocal.Date), DateTimeKind.Utc);
        var entries = await audit.ReadSucceededSinceAsync(actor.Id, actor.Name, startUtc, GiftOperations, cancellationToken).ConfigureAwait(false);

        long totalItems = 0;
        long totalCoins = 0;
        foreach (var entry in entries)
        {
            try
            {
                using var doc = JsonDocument.Parse(entry.ArgumentsJson);

                // Most operations write the counts at the top level; changes run through AdminChangeExecution keep them
                // under "request".
                var root = doc.RootElement;
                var counts = root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("itemCount", out _) && !root.TryGetProperty("coinCount", out _)
                    && root.TryGetProperty("request", out var request) && request.ValueKind == JsonValueKind.Object
                    ? request
                    : root;
                if (counts.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (counts.TryGetProperty("itemCount", out var itemProp) && itemProp.TryGetInt64(out var ic))
                {
                    totalItems += Math.Max(0, ic);
                }

                if (counts.TryGetProperty("coinCount", out var coinProp) && coinProp.TryGetInt64(out var cc))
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

/// <summary>
/// The K3 gift check for one request scope: the same rules as <see cref="AdminGiftAuthorityService"/>, with the audit
/// and admin-user repositories of the admin panel. Every path that gives items, zen, coins or points calls it before
/// it changes anything.
/// </summary>
public sealed class AdminGiftAuthority
{
    private readonly IAdminAuditRepository audit;
    private readonly IAdminUserRepository? users;

    /// <summary>Initializes a new instance of the <see cref="AdminGiftAuthority"/> class.</summary>
    /// <param name="audit">The audit repository (daily limits).</param>
    /// <param name="users">The admin users (host of an install from before K3); without them such an install has no host.</param>
    public AdminGiftAuthority(IAdminAuditRepository audit, IAdminUserRepository? users)
    {
        this.audit = audit;
        this.users = users;
    }

    /// <summary>Throws unless <paramref name="actor"/> may give this much now.</summary>
    /// <param name="actor">The admin.</param>
    /// <param name="reason">The reason entered with the gift.</param>
    /// <param name="itemCount">Item pieces given.</param>
    /// <param name="coinCount">Coins given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public ValueTask AuthorizeAsync(AdminActor actor, string? reason, long itemCount, long coinCount, CancellationToken cancellationToken = default)
        => AdminGiftAuthorityService.AuthorizeGiftAsync(actor, reason, itemCount, coinCount, this.audit, this.users, cancellationToken: cancellationToken);

    /// <summary>Returns whether the named admin is the host.</summary>
    /// <param name="actorName">The admin login name.</param>
    /// <param name="actorId">The admin's stable id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> for the host.</returns>
    public ValueTask<bool> IsHostAsync(string actorName, string? actorId, CancellationToken cancellationToken = default)
        => AdminGiftAuthorityService.IsHostAsync(actorName, actorId, this.users, cancellationToken: cancellationToken);
}
