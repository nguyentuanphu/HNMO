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

/// <summary>What one gift gives: item pieces, cash-shop coins, zen and level-up/master/stat points.</summary>
/// <param name="Items">Item pieces.</param>
/// <param name="Coins">Cash-shop coins.</param>
/// <param name="Zen">Zen.</param>
/// <param name="Points">Level-up, master level-up and stat points.</param>
public readonly record struct GiftAmounts(long Items, long Coins, long Zen = 0, long Points = 0);

/// <summary>The result of an allowed gift check.</summary>
/// <param name="IsHost">Whether the giver is the host.</param>
/// <param name="Settings">The host settings the check used.</param>
public sealed record GiftPermit(bool IsHost, HostSettings Settings)
{
    /// <summary>
    /// Returns whether the gift's items are bound. Only the host may choose per gift; a delegate always gets the host's
    /// default, and a delegate's different choice is refused rather than silently changed.
    /// </summary>
    /// <param name="perGiftOverride">The bound choice made for this gift, if any.</param>
    /// <returns><see langword="true"/> when the items are bound.</returns>
    public bool ResolveBound(bool? perGiftOverride)
    {
        if (this.IsHost)
        {
            return perGiftOverride ?? this.Settings.GiftBoundByDefault;
        }

        if (perGiftOverride is { } choice && choice != this.Settings.GiftBoundByDefault)
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Delegated admins can't choose whether a gift is bound; the host's default is used.",
                    "Quản trị viên được ủy quyền không thể chọn khóa vật phẩm quà tặng; mặc định của chủ máy sẽ được áp dụng."),
                AdminOperationErrorKind.Forbidden);
        }

        return this.Settings.GiftBoundByDefault;
    }
}

/// <summary>
/// Enforces K3 host gift authority, host-delegated admin permissions, per-day limits,
/// mandatory 10-character reasons for delegates, and host gift defaults.
/// </summary>
public static class AdminGiftAuthorityService
{
    /// <summary>Minimum reason length required when a delegated admin gives items or coins.</summary>
    public const int DelegateMinimumReasonLength = 10;

    /// <summary>
    /// The audit operation written for every gift of a delegate before it is given. Its argument JSON carries
    /// <c>itemCount</c>, <c>coinCount</c>, <c>zenCount</c> and <c>pointCount</c>, and it is what the daily limits count.
    /// </summary>
    public const string ReservationOperation = "gift_reservation";

    /// <summary>The audit operations that give items or coins (for the audit views).</summary>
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

    /// <summary>The audit operations a delegate's daily limits count: one row per gift, written before it is given.</summary>
    public static readonly IReadOnlyCollection<string> CountedOperations = [ReservationOperation];

    /// <summary>Gets or sets an optional <see cref="HostSettings"/> file path override (used by tests).</summary>
    internal static string? HostSettingsPathOverride { get; set; }

    /// <summary>Loads the active <see cref="HostSettings"/>.</summary>
    /// <returns>The loaded or default settings.</returns>
    public static HostSettings LoadHostSettings()
    {
        var path = HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return HostSettingsStore.LoadOrCreateStrict(path);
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
    /// Returns the id of the host admin user, binding it on first use: the user saved in
    /// <see cref="HostSettings.HostLoginName"/>, or for an install from before K3 the earliest created, enabled
    /// Administrator. Once saved in <see cref="HostSettings.HostAdminUserId"/> it never moves to another user, so a host
    /// login deleted and created again by someone else is not the host.
    /// </summary>
    /// <param name="users">The admin users.</param>
    /// <param name="settings">The host settings (updated and saved when the id is bound).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The host's id, or <see langword="null"/> when there is none.</returns>
    public static async ValueTask<string?> ResolveHostUserIdAsync(IAdminUserRepository users, HostSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.IsNullOrWhiteSpace(settings.HostAdminUserId))
        {
            return settings.HostAdminUserId;
        }

        var all = await users.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var host = !string.IsNullOrWhiteSpace(settings.HostLoginName)
            ? all.FirstOrDefault(u => string.Equals(u.LoginName, settings.HostLoginName, StringComparison.OrdinalIgnoreCase))
            : all.Where(u => !u.IsDisabled && AdminRoles.HasAdministrator(u.Roles))
                .OrderBy(u => u.CreatedAt)
                .ThenBy(u => u.Id)
                .FirstOrDefault();
        if (host is null)
        {
            return null;
        }

        settings.HostAdminUserId = host.Id.ToString();
        settings.HostLoginName = host.LoginName;
        SaveHostSettings(settings);
        return settings.HostAdminUserId;
    }

    /// <summary>
    /// Returns whether the admin <paramref name="actorId"/> is the host: the admin user bound by
    /// <see cref="ResolveHostUserIdAsync"/>. No login name such as "admin" is ever the host by itself, and without
    /// admin users nobody is. Only without an admin user store (the game server alone) is the saved name compared.
    /// </summary>
    /// <param name="actorName">The admin login name.</param>
    /// <param name="actorId">The admin's stable id.</param>
    /// <param name="users">The admin users.</param>
    /// <param name="settings">Optional host settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the actor is the host.</returns>
    public static async ValueTask<bool> IsHostAsync(string actorName, string? actorId, IAdminUserRepository? users, HostSettings? settings = null, CancellationToken cancellationToken = default)
    {
        settings ??= LoadHostSettings();
        if (users is null)
        {
            return !string.IsNullOrWhiteSpace(settings.HostAdminUserId)
                ? string.Equals(actorId, settings.HostAdminUserId, StringComparison.OrdinalIgnoreCase)
                : !string.IsNullOrWhiteSpace(settings.HostLoginName) && string.Equals(actorName, settings.HostLoginName, StringComparison.OrdinalIgnoreCase);
        }

        var hostId = await ResolveHostUserIdAsync(users, settings, cancellationToken).ConfigureAwait(false);
        return hostId is not null && string.Equals(actorId, hostId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns whether another admin may change the admin user <paramref name="targetId"/> (password, second factor,
    /// role, name, enabled state, deletion). The host account may only be changed by the host.
    /// </summary>
    /// <param name="targetId">The admin user to change.</param>
    /// <param name="actingUserId">The admin who changes it.</param>
    /// <param name="users">The admin users.</param>
    /// <param name="settings">Optional host settings.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the change may go ahead.</returns>
    public static async ValueTask<bool> MayChangeAdminUserAsync(Guid targetId, Guid? actingUserId, IAdminUserRepository users, HostSettings? settings = null, CancellationToken cancellationToken = default)
    {
        settings ??= LoadHostSettings();
        var hostId = await ResolveHostUserIdAsync(users, settings, cancellationToken).ConfigureAwait(false);
        if (hostId is null || !Guid.TryParse(hostId, out var host) || host != targetId)
        {
            return true;
        }

        return actingUserId == host;
    }

    /// <summary>Returns whether the game account <paramref name="accountLogin"/> acts as the host in the game.</summary>
    /// <param name="accountLogin">The game account login.</param>
    /// <param name="settings">The host settings.</param>
    /// <returns><see langword="true"/> for a host game account.</returns>
    public static bool IsHostGameAccount(string accountLogin, HostSettings settings)
        => !string.IsNullOrWhiteSpace(accountLogin)
           && settings.HostGameAccounts.Any(a => string.Equals(a?.Trim(), accountLogin, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the delegation whose game accounts include <paramref name="accountLogin"/>.</summary>
    /// <param name="accountLogin">The game account login.</param>
    /// <param name="settings">The host settings.</param>
    /// <returns>The delegation, or <see langword="null"/>.</returns>
    public static GiftDelegateRule? FindDelegateByGameAccount(string accountLogin, HostSettings settings)
        => string.IsNullOrWhiteSpace(accountLogin)
            ? null
            : settings.GiftDelegates.FirstOrDefault(d => d.GameAccounts.Any(a => string.Equals(a?.Trim(), accountLogin, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Validates whether <paramref name="actor"/> may give <paramref name="itemCount"/> items and
    /// <paramref name="coinCount"/> coins with <paramref name="reason"/>. Throws when not.
    /// </summary>
    /// <param name="actor">The authenticated admin actor.</param>
    /// <param name="reason">The operational reason.</param>
    /// <param name="itemCount">Total item pieces being created/given.</param>
    /// <param name="coinCount">Total coins being granted.</param>
    /// <param name="audit">The audit repository, for a delegate's daily usage.</param>
    /// <param name="users">The admin users, to find the host.</param>
    /// <param name="settings">Optional host settings override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The permit.</returns>
    public static ValueTask<GiftPermit> AuthorizeGiftAsync(
        AdminActor actor,
        string? reason,
        long itemCount,
        long coinCount,
        IAdminAuditRepository? audit,
        IAdminUserRepository? users,
        HostSettings? settings = null,
        CancellationToken cancellationToken = default)
        => AuthorizeGiftAsync(actor, reason, new GiftAmounts(itemCount, coinCount), audit, users, settings, cancellationToken);

    /// <summary>
    /// Validates whether <paramref name="actor"/> may give <paramref name="amounts"/> with <paramref name="reason"/>,
    /// and for a delegate writes the gift's reservation row that the daily limits count. Throws when not allowed.
    /// </summary>
    /// <param name="actor">The authenticated admin actor.</param>
    /// <param name="reason">The operational reason.</param>
    /// <param name="amounts">What the gift gives.</param>
    /// <param name="audit">The audit repository, for a delegate's daily usage.</param>
    /// <param name="users">The admin users, to find the host.</param>
    /// <param name="settings">Optional host settings override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The permit.</returns>
    public static async ValueTask<GiftPermit> AuthorizeGiftAsync(
        AdminActor actor,
        string? reason,
        GiftAmounts amounts,
        IAdminAuditRepository? audit,
        IAdminUserRepository? users,
        HostSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        settings ??= LoadHostSettings();
        if (await IsHostAsync(actor.Name, actor.Id, users, settings, cancellationToken).ConfigureAwait(false))
        {
            return new GiftPermit(true, settings);
        }

        // Read fresh on every call: a revoked delegation stops working at once.
        var rule = settings.GiftDelegates.FirstOrDefault(d =>
            string.Equals(d.LoginName, actor.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.LoginName, actor.Id, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Only the host account or host-delegated admins may give items or coins.",
                    "Chỉ tài khoản chủ máy hoặc quản trị viên được ủy quyền mới có thể tặng vật phẩm hoặc xu."),
                AdminOperationErrorKind.Forbidden);
        }

        var refusal = await ReserveDelegateGiftAsync(rule, actor.Id, actor.Name, actor.Frontend, ReservationOperation, reason, amounts, null, audit, cancellationToken).ConfigureAwait(false);
        if (refusal is not null)
        {
            throw new AdminOperationException(refusal.Message, refusal.Kind);
        }

        return new GiftPermit(false, settings);
    }

    /// <summary>Resolves whether an item should be bound based on host default and optional per-gift override.</summary>
    /// <param name="perGiftOverride">Optional per-gift override.</param>
    /// <param name="settings">Optional host settings.</param>
    /// <returns><see langword="true"/> when bound.</returns>
    /// <remarks>Only for the host's own gifts; a delegate's gift uses <see cref="GiftPermit.ResolveBound"/>.</remarks>
    public static bool ResolveBound(bool? perGiftOverride, HostSettings? settings = null)
        => perGiftOverride ?? (settings ?? LoadHostSettings()).GiftBoundByDefault;

    /// <summary>
    /// Checks a delegate's reason and daily limits and, when the gift fits, writes its reservation row, all under the
    /// audit repository's reservation lock so parallel gifts can't all pass.
    /// </summary>
    /// <param name="rule">The delegation.</param>
    /// <param name="principalId">The admin's stable id.</param>
    /// <param name="principalName">The admin's login name (the delegation's login).</param>
    /// <param name="frontend">The front end.</param>
    /// <param name="operation">The reservation row's operation.</param>
    /// <param name="reason">The reason entered.</param>
    /// <param name="amounts">What the gift gives.</param>
    /// <param name="details">Extra details written to the row.</param>
    /// <param name="audit">The audit repository.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The refusal, or <see langword="null"/> when the gift may go ahead.</returns>
    internal static async ValueTask<GiftRefusal?> ReserveDelegateGiftAsync(
        GiftDelegateRule rule,
        string principalId,
        string principalName,
        string frontend,
        string operation,
        string? reason,
        GiftAmounts amounts,
        object? details,
        IAdminAuditRepository? audit,
        CancellationToken cancellationToken)
    {
        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < DelegateMinimumReasonLength)
        {
            return new GiftRefusal(
                AdminOperationException.L(
                    $"Delegated admins must enter a reason of at least {DelegateMinimumReasonLength} characters.",
                    $"Quản trị viên được ủy quyền phải nhập lý do tối thiểu {DelegateMinimumReasonLength} ký tự."),
                AdminOperationErrorKind.InvalidInput);
        }

        if (audit is null)
        {
            // Fail closed: a limit that can't be counted is not a limit.
            return new GiftRefusal(
                AdminOperationException.L(
                    "The daily gift limit can't be checked right now.",
                    "Không thể kiểm tra giới hạn tặng quà hằng ngày ngay lúc này."),
                AdminOperationErrorKind.Forbidden);
        }

        var now = DateTime.UtcNow;
        var reservation = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            CompletedAt = now,
            PrincipalId = principalId,
            PrincipalName = principalName,
            Frontend = frontend,
            Operation = operation,
            ArgumentsJson = JsonSerializer.Serialize(new
            {
                itemCount = amounts.Items,
                coinCount = amounts.Coins,
                zenCount = amounts.Zen,
                pointCount = amounts.Points,
                reason = trimmedReason,
                details,
            }),
            ResultJson = """{"allowed":true}""",
            Outcome = "Succeeded",
        };

        string? refusal;
        try
        {
            refusal = await audit.ReserveAsync(
                principalId,
                principalName,
                StartOfHostDayUtc(),
                CountedOperations,
                entries => CheckLimits(rule, principalName, Sum(entries), amounts),
                reservation,
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            refusal = AdminOperationException.L(
                "The daily gift limit can't be checked right now.",
                "Không thể kiểm tra giới hạn tặng quà hằng ngày ngay lúc này.");
        }

        return refusal is null ? null : new GiftRefusal(refusal, AdminOperationErrorKind.Forbidden);
    }

    private static string? CheckLimits(GiftDelegateRule rule, string name, GiftAmounts used, GiftAmounts amounts)
    {
        if (amounts.Items < 0 || amounts.Coins < 0 || amounts.Zen < 0 || amounts.Points < 0)
        {
            return "A gift can't have a negative amount.";
        }

        var maxItems = rule.DailyItemLimit ?? GiftDelegateRule.DefaultDailyItemLimit;
        if (used.Items + amounts.Items > maxItems)
        {
            return AdminOperationException.L(
                $"Daily item gift limit ({maxItems}) exceeded for delegated admin {name}.",
                $"Quản trị viên được ủy quyền {name} đã vượt giới hạn tặng vật phẩm hằng ngày ({maxItems}).");
        }

        var maxCoins = rule.DailyCoinLimit ?? GiftDelegateRule.DefaultDailyCoinLimit;
        if (used.Coins + amounts.Coins > maxCoins)
        {
            return AdminOperationException.L(
                $"Daily coin gift limit ({maxCoins}) exceeded for delegated admin {name}.",
                $"Quản trị viên được ủy quyền {name} đã vượt giới hạn tặng xu hằng ngày ({maxCoins}).");
        }

        var maxZen = rule.DailyZenLimit ?? GiftDelegateRule.DefaultDailyZenLimit;
        if (used.Zen + amounts.Zen > maxZen)
        {
            return AdminOperationException.L(
                $"Daily zen gift limit ({maxZen}) exceeded for delegated admin {name}.",
                $"Quản trị viên được ủy quyền {name} đã vượt giới hạn tặng Zen hằng ngày ({maxZen}).");
        }

        var maxPoints = rule.DailyPointLimit ?? GiftDelegateRule.DefaultDailyPointLimit;
        if (used.Points + amounts.Points > maxPoints)
        {
            return AdminOperationException.L(
                $"Daily point gift limit ({maxPoints}) exceeded for delegated admin {name}.",
                $"Quản trị viên được ủy quyền {name} đã vượt giới hạn tặng điểm hằng ngày ({maxPoints}).");
        }

        return null;
    }

    /// <summary>"Today" is the host's day (HostSettings time zone); its start in UTC.</summary>
    private static DateTime StartOfHostDayUtc()
    {
        var nowLocal = HostSettings.ConvertFromUtc(DateTime.UtcNow);
        return DateTime.SpecifyKind(DateTime.UtcNow - (nowLocal - nowLocal.Date), DateTimeKind.Utc);
    }

    private static GiftAmounts Sum(IReadOnlyList<AdminAuditEntry> entries)
    {
        long items = 0, coins = 0, zen = 0, points = 0;
        foreach (var entry in entries)
        {
            try
            {
                using var doc = JsonDocument.Parse(entry.ArgumentsJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                items += Read(root, "itemCount");
                coins += Read(root, "coinCount");
                zen += Read(root, "zenCount");
                points += Read(root, "pointCount");
            }
            catch (JsonException)
            {
            }
        }

        return new GiftAmounts(items, coins, zen, points);

        static long Read(JsonElement root, string name)
            => root.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? Math.Max(0, number) : 0;
    }
}

/// <summary>Why a gift was refused.</summary>
/// <param name="Message">The message.</param>
/// <param name="Kind">The error kind.</param>
internal sealed record GiftRefusal(string Message, AdminOperationErrorKind Kind);

/// <summary>
/// The K3 gift check for one request scope: the same rules as <see cref="AdminGiftAuthorityService"/>, with the audit
/// and admin-user repositories of the admin panel. Every path that gives items, zen, coins or points calls it before
/// it changes anything.
/// </summary>
public sealed class AdminGiftAuthority
{
    private readonly IAdminAuditRepository audit;
    private readonly IAdminUserRepository? users;
    private readonly AdminAuditSettings? auditSettings;

    /// <summary>Initializes a new instance of the <see cref="AdminGiftAuthority"/> class.</summary>
    /// <param name="audit">The audit repository (daily limits).</param>
    /// <param name="users">The admin users (the host); without them only a saved host id or name is compared.</param>
    /// <param name="auditSettings">
    /// The audit settings (the in-memory demo flag). Only in the demo, and only while no admin user exists, is the
    /// anonymous panel user treated as the host by <see cref="RequireHostAsync"/> and
    /// <see cref="RequireHostOrDelegateAsync"/>: the same rule (<see cref="AdminAuditSettings.IsOpenDemo"/>) that lets it open the panel at all. Gifts are not
    /// affected.
    /// </param>
    public AdminGiftAuthority(IAdminAuditRepository audit, IAdminUserRepository? users, AdminAuditSettings? auditSettings = null)
    {
        this.audit = audit;
        this.users = users;
        this.auditSettings = auditSettings;
    }

    /// <summary>Throws unless <paramref name="actor"/> may give this much now.</summary>
    /// <param name="actor">The admin.</param>
    /// <param name="reason">The reason entered with the gift.</param>
    /// <param name="itemCount">Item pieces given.</param>
    /// <param name="coinCount">Coins given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The permit.</returns>
    public ValueTask<GiftPermit> AuthorizeAsync(AdminActor actor, string? reason, long itemCount, long coinCount, CancellationToken cancellationToken = default)
        => AdminGiftAuthorityService.AuthorizeGiftAsync(actor, reason, new GiftAmounts(itemCount, coinCount), this.audit, this.users, cancellationToken: cancellationToken);

    /// <summary>Throws unless <paramref name="actor"/> may give <paramref name="amounts"/> now.</summary>
    /// <param name="actor">The admin.</param>
    /// <param name="reason">The reason entered with the gift.</param>
    /// <param name="amounts">What the gift gives.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The permit.</returns>
    public ValueTask<GiftPermit> AuthorizeAsync(AdminActor actor, string? reason, GiftAmounts amounts, CancellationToken cancellationToken = default)
        => AdminGiftAuthorityService.AuthorizeGiftAsync(actor, reason, amounts, this.audit, this.users, cancellationToken: cancellationToken);

    /// <summary>
    /// For a preview: throws unless <paramref name="actor"/> is the host or a delegate, without counting anything
    /// towards the daily limits (that happens when the gift is applied, with <see cref="AuthorizeAsync(AdminActor, string?, GiftAmounts, CancellationToken)"/>).
    /// </summary>
    /// <param name="actor">The admin.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The permit, for the bound choice.</returns>
    public async ValueTask<GiftPermit> PreviewAsync(AdminActor actor, CancellationToken cancellationToken = default)
    {
        var settings = AdminGiftAuthorityService.LoadHostSettings();
        if (await AdminGiftAuthorityService.IsHostAsync(actor.Name, actor.Id, this.users, settings, cancellationToken).ConfigureAwait(false))
        {
            return new GiftPermit(true, settings);
        }

        if (!settings.GiftDelegates.Any(d => string.Equals(d.LoginName, actor.Name, StringComparison.OrdinalIgnoreCase)
                                            || string.Equals(d.LoginName, actor.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Only the host account or host-delegated admins may give items or coins.",
                    "Chỉ tài khoản chủ máy hoặc quản trị viên được ủy quyền mới có thể tặng vật phẩm hoặc xu."),
                AdminOperationErrorKind.Forbidden);
        }

        return new GiftPermit(false, settings);
    }

    /// <summary>Throws unless <paramref name="actor"/> is the host (set-type changes and reward settings).</summary>
    /// <param name="actor">The admin.</param>
    /// <param name="what">What is being changed, for the message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async ValueTask RequireHostAsync(AdminActor actor, string what, CancellationToken cancellationToken = default)
    {
        if (!await this.IsHostAsync(actor.Name, actor.Id, cancellationToken).ConfigureAwait(false)
            && !await this.IsDemoWithoutUsersAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new AdminOperationException(
                AdminOperationException.L($"Only the host account may {what}.", $"Chỉ tài khoản chủ máy mới có thể {what}."),
                AdminOperationErrorKind.Forbidden);
        }
    }

    /// <summary>
    /// Throws unless <paramref name="actor"/> is the host or a host-delegated admin (reward settings: starter kit,
    /// mission and milestone rewards, NPC shop prices).
    /// </summary>
    /// <param name="actor">The admin.</param>
    /// <param name="what">What is being changed, for the message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async ValueTask RequireHostOrDelegateAsync(AdminActor actor, string what, CancellationToken cancellationToken = default)
    {
        if (await this.IsHostAsync(actor.Name, actor.Id, cancellationToken).ConfigureAwait(false)
            || await this.IsDemoWithoutUsersAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var settings = AdminGiftAuthorityService.LoadHostSettings();
        if (!settings.GiftDelegates.Any(d => string.Equals(d.LoginName, actor.Name, StringComparison.OrdinalIgnoreCase)
                                            || string.Equals(d.LoginName, actor.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    $"Only the host account or a host-delegated admin may {what}.",
                    $"Chỉ tài khoản chủ máy hoặc quản trị viên được ủy quyền mới có thể {what}."),
                AdminOperationErrorKind.Forbidden);
        }
    }

    /// <summary>Returns whether the named admin is the host.</summary>
    /// <param name="actorName">The admin login name.</param>
    /// <param name="actorId">The admin's stable id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> for the host.</returns>
    public ValueTask<bool> IsHostAsync(string actorName, string? actorId, CancellationToken cancellationToken = default)
        => AdminGiftAuthorityService.IsHostAsync(actorName, actorId, this.users, cancellationToken: cancellationToken);

    private async ValueTask<bool> IsDemoWithoutUsersAsync(CancellationToken cancellationToken)
    {
        if (this.auditSettings is not { IsDemo: true } settings || this.users is null)
        {
            return false;
        }

        var all = await this.users.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return settings.IsOpenDemo(all.Count > 0);
    }
}
