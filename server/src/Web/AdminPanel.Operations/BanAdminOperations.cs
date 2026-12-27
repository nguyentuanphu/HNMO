// <copyright file="BanAdminOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited administrator/operator moderation operations (timed/permanent bans, mutes, salted network/device bans).</summary>
/// <param name="persistence">Account persistence provider.</param>
/// <param name="configurations">Canonical game configuration source.</param>
/// <param name="login">Authoritative login server snapshot and lease provider.</param>
/// <param name="executor">Mandatory RBAC and durable admin audit executor.</param>
/// <param name="clock">Authoritative clock.</param>
/// <param name="rows">Optional isolated moderation row store (defaults to shared host row store).</param>
/// <param name="activity">Optional isolated Activity Log callback.</param>
/// <param name="writeSettings">Optional read-only write protection settings.</param>
/// <param name="sharedPersistence">Optional shared-account persistence provider (<c>hnmo</c>).</param>
public sealed class BanAdminOperations(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    ILoginServer login,
    AdminOperationExecutor executor,
    TimeProvider clock,
    IHnmoPlayerStateRowBackend? rows = null,
    Action<ActivityLogEntry>? activity = null,
    AdminWriteSettings? writeSettings = null,
    ISharedPersistenceContextProvider? sharedPersistence = null)
{
    private readonly IHnmoPlayerStateRowBackend? _injectedRows = rows;
    private IHnmoPlayerStateRowBackend? _rows = rows;

    private ISharedPersistenceContextProvider SharedPersistence => SharedPersistenceResolver.Resolve(persistence, sharedPersistence, this._injectedRows);

    private IHnmoPlayerStateRowBackend Rows => this._rows ??= HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName));

    private IHnmoPlayerStateRowBackend SharedRows => this._injectedRows
        ?? this.SharedPersistence.RowBackend
        ?? (HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase()
            ? throw new InvalidOperationException("Shared row backend is unavailable on secondary/split realms; refusing fallback to realm store.")
            : this.Rows);

    private BanManagerService Service => new(this.Rows);

    private BanManagerService SharedService => new(this.SharedRows);

    private static bool IsSharedKind(BanTargetKind kind)
        => kind is BanTargetKind.AccountBan or BanTargetKind.AccountMute or BanTargetKind.NetworkBan or BanTargetKind.DeviceBan;

    /// <summary>
    /// Bans and mutes of characters are kept by each season. What the Shared Host's database still holds of them is
    /// the old copy of Season 6.3: changing it would do nothing.
    /// </summary>
    private static AdminOperationException CharactersAreInTheSeasons()
        => new(
            AdminOperationException.L(
                "Bans and mutes of characters are kept by each season. Open that season's admin panel.",
                "Lệnh khóa và cấm chat nhân vật được lưu riêng theo từng season. Hãy mở trang quản trị của season đó."),
            AdminOperationErrorKind.InvalidInput);

    private BanManagerService ServiceFor(BanTargetKind kind)
        => this._injectedRows is null && IsSharedKind(kind) ? this.SharedService : this.Service;

    /// <summary>Searches moderation records with optional text, type, and active filter.</summary>
    /// <param name="query">Search text.</param>
    /// <param name="kindFilter">Optional target kind filter.</param>
    /// <param name="activeOnly">Whether to return only active unexpired entries.</param>
    /// <param name="offset">Zero-based page offset.</param>
    /// <param name="limit">Page size.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching records and total count.</returns>
    [AdminOperation(AdminRole.Viewer)]
    [NotExposedToAgents("Admin panel Ban & Mute Manager UI only.")]
    public ValueTask<(IReadOnlyList<BanRecord> Items, int Total)> SearchAsync(
        string? query,
        BanTargetKind? kindFilter,
        bool activeOnly,
        int offset,
        int limit,
        CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Viewer,
            "moderation_search",
            new { query, kind = kindFilter?.ToString(), activeOnly, offset, limit },
            _ => ValueTask.FromResult(this.SearchCombined(query, kindFilter, activeOnly, clock.GetUtcNow().UtcDateTime, offset, limit)),
            cancellationToken);

    /// <summary>Issues a timed or permanent account/character ban, chat mute, or salted network/device ban.</summary>
    /// <param name="kind">Enforcement scope.</param>
    /// <param name="target">Account login, character name, IP address, or device token.</param>
    /// <param name="reasonEn">Player-visible English reason.</param>
    /// <param name="reasonVi">Player-visible Vietnamese reason.</param>
    /// <param name="expiresAtUtc">UTC expiry or <c>null</c> for permanent.</param>
    /// <param name="auditReason">Mandatory private internal reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created moderation record.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    [NotExposedToAgents("Admin panel Ban & Mute Manager UI only.")]
    public async ValueTask<BanRecord> IssueAsync(
        BanTargetKind kind,
        string target,
        string reasonEn,
        string reasonVi,
        DateTime? expiresAtUtc,
        string auditReason,
        CancellationToken cancellationToken)
    {
        if (writeSettings is not null)
        {
            await AdminChangeExecution.RequireAsync(executor, writeSettings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        }

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "moderation_issue",
            new { kind = kind.ToString(), target = kind is BanTargetKind.NetworkBan or BanTargetKind.DeviceBan ? "<hashed>" : target, expiresAtUtc, reason = auditReason },
            async actor =>
            {
                AccountWriteOperations.ValidateReason(auditReason);
                var now = clock.GetUtcNow().UtcDateTime;
                if (expiresAtUtc.HasValue && expiresAtUtc.Value <= now)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("Expiration time must be in the future (Sydney time).", "Thời điểm hết hạn phải ở tương lai (theo giờ Sydney)."),
                        AdminOperationErrorKind.InvalidInput);
                }

                // For account/character targets, verify entity existence when offline-safe persistence is queried.
                string canonicalTarget = target?.Trim() ?? string.Empty;
                if (kind is BanTargetKind.AccountBan or BanTargetKind.AccountMute or BanTargetKind.CharacterBan or BanTargetKind.CharacterMute)
                {
                    if (string.IsNullOrWhiteSpace(canonicalTarget))
                    {
                        throw new AdminOperationException(
                            AdminOperationException.L("Target login or character name is required.", "Cần nhập tên tài khoản hoặc tên nhân vật."),
                            AdminOperationErrorKind.InvalidInput);
                    }

                    var cfg = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
                    if (kind is BanTargetKind.AccountBan or BanTargetKind.AccountMute)
                    {
                        var shared = this.SharedPersistence;
                        using var context = shared.CreateSharedPlayerContext(cfg);
                        var account = await context.GetAccountByLoginNameAsync(canonicalTarget, cancellationToken).ConfigureAwait(false)
                            ?? throw new AdminOperationException(
                                AdminOperationException.L($"Account '{canonicalTarget}' not found.", $"Không tìm thấy tài khoản '{canonicalTarget}'."),
                                AdminOperationErrorKind.InvalidInput);
                        canonicalTarget = account.LoginName;

                        // Synchronize persisted Account.State / ChatBanUntil safely only if offline and reserved.
                        await TryMutateOfflineAccountAsync(
                            login,
                            canonicalTarget,
                            cancellationToken,
                            async () =>
                            {
                                // Load it again now that nobody else changes it: a clean-up may have locked it meanwhile.
                                using var context = shared.CreateSharedPlayerContext(cfg);
                                var account = await context.GetAccountByLoginNameAsync(canonicalTarget, cancellationToken).ConfigureAwait(false)
                                    ?? throw new AdminOperationException($"Account '{canonicalTarget}' not found.", AdminOperationErrorKind.InvalidInput);
                                var bannedState = expiresAtUtc.HasValue ? AccountState.TemporarilyBanned : AccountState.Banned;
                                var lockedByDeletion = account.State == AccountState.Banned && AccountDeletionStore.FindByLogin(account.LoginName) is not { IsLockedByBan: true };
                                if (kind == BanTargetKind.AccountBan
                                    && AccountDeletionStore.TryChangePreviousState(account.LoginName, bannedState, !lockedByDeletion)
                                    && lockedByDeletion)
                                {
                                    // The deleted account is locked already. Restoring it mustn't lift this ban.
                                    return;
                                }

                                if (kind == BanTargetKind.AccountBan)
                                {
                                    account.State = bannedState;
                                }
                                else
                                {
                                    account.ChatBanUntil = expiresAtUtc ?? new DateTime(9999, 12, 31, 23, 59, 59, DateTimeKind.Utc);
                                }

                                await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                                await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
                                    persistence,
                                    shared,
                                    cfg,
                                    account.LoginName,
                                    shadow =>
                                    {
                                        if (kind == BanTargetKind.AccountBan)
                                        {
                                            shadow.State = account.State;
                                        }
                                        else
                                        {
                                            shadow.ChatBanUntil = account.ChatBanUntil;
                                        }
                                    },
                                    cancellationToken).ConfigureAwait(false);
                            }).ConfigureAwait(false);
                    }
                    else if (cfg is null)
                    {
                        throw CharactersAreInTheSeasons();
                    }
                    else
                    {
                        using var context = persistence.CreateNewPlayerContext(cfg);
                        var owner = await context.GetAccountByCharacterNameAsync(canonicalTarget, cancellationToken).ConfigureAwait(false);
                        var character = owner?.Characters.FirstOrDefault(c => c.Name.Equals(canonicalTarget, StringComparison.OrdinalIgnoreCase))
                            ?? throw new AdminOperationException(
                                AdminOperationException.L($"Character '{canonicalTarget}' not found.", $"Không tìm thấy nhân vật '{canonicalTarget}'."),
                                AdminOperationErrorKind.InvalidInput);
                        canonicalTarget = character.Name;
                        // Only a permanent ban sets the character's status; a timed one is enforced by its record
                        // alone, so when it ends nothing is left behind to undo (and a status set by hand stays).
                        if (kind == BanTargetKind.CharacterBan && !expiresAtUtc.HasValue && owner is not null)
                        {
                            await TryMutateOfflineAccountAsync(
                                login,
                                owner.LoginName,
                                cancellationToken,
                                async () =>
                                {
                                    character.CharacterStatus = CharacterStatus.Banned;
                                    await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                                }).ConfigureAwait(false);
                        }
                    }
                }

                BanRecord created;
                try
                {
                    created = this.ServiceFor(kind).Issue(kind, canonicalTarget, reasonEn, reasonVi, actor.Id, now, expiresAtUtc);
                }
                catch (ArgumentException ex)
                {
                    throw new AdminOperationException(ex.Message, AdminOperationErrorKind.InvalidInput);
                }

                this.RecordActivity(now, created, "issue", auditReason);
                return created;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lifts an active ban or mute and restores account/character state if offline and no other active ban remains.</summary>
    /// <param name="recordId">The moderation record ID.</param>
    /// <param name="unbanReason">Mandatory internal audit reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated record.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    [NotExposedToAgents("Admin panel Ban & Mute Manager UI only.")]
    public async ValueTask<BanRecord> LiftAsync(string recordId, string unbanReason, CancellationToken cancellationToken)
    {
        if (writeSettings is not null)
        {
            await AdminChangeExecution.RequireAsync(executor, writeSettings, AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        }

        return await executor.ExecuteAsync(
            AdminRoles.Operator,
            "moderation_lift",
            new { recordId, reason = unbanReason },
            async actor =>
            {
                AccountWriteOperations.ValidateReason(unbanReason);
                if (HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled() && this.Service.Find(recordId) is { } record && !IsSharedKind(record.Kind))
                {
                    throw CharactersAreInTheSeasons();
                }

                var now = clock.GetUtcNow().UtcDateTime;
                var updated = this.LiftRecord(recordId, actor.Id, unbanReason, now)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("Moderation record not found.", "Không tìm thấy bản ghi xử phạt."),
                        AdminOperationErrorKind.InvalidInput);

                if (updated.Kind is BanTargetKind.AccountBan or BanTargetKind.AccountMute or BanTargetKind.CharacterBan)
                {
                    var cfg = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
                    if (updated.Kind == BanTargetKind.AccountBan)
                    {
                        // Another ban may still run. A timed one must not leave the state of a lifted permanent one behind.
                        var remaining = this.ServiceFor(updated.Kind).FindLongestAccountBan(updated.TargetDisplay, now);
                        var newState = remaining switch
                        {
                            null => AccountState.Normal,
                            { ExpiresAtUtc: null } => AccountState.Banned,
                            _ => AccountState.TemporarilyBanned,
                        };
                        await TryMutateOfflineAccountAsync(
                            login,
                            updated.TargetDisplay,
                            cancellationToken,
                            async () =>
                            {
                                var shared = this.SharedPersistence;
                                using var context = shared.CreateSharedPlayerContext(cfg);
                                if (await context.GetAccountByLoginNameAsync(updated.TargetDisplay, cancellationToken).ConfigureAwait(false) is { } account
                                    && account.State is AccountState.Banned or AccountState.TemporarilyBanned)
                                {
                                    var note = AccountDeletionStore.FindByLogin(account.LoginName);
                                    if (note is not null && note.PreviousState is not (AccountState.Banned or AccountState.TemporarilyBanned))
                                    {
<<<<<<< HEAD
                                        if (remaining is not null)
                                        {
                                            return;
                                        }

                                        throw new AdminOperationException("This account is soft-deleted. Use Restore instead.", AdminOperationErrorKind.InvalidInput);
=======
                                        throw new AdminOperationException(
                                            AdminOperationException.L("This account is soft-deleted. Use Restore instead.", "Tài khoản này đang bị xóa tạm. Hãy dùng chức năng Khôi phục."),
                                            AdminOperationErrorKind.InvalidInput);
>>>>>>> a6a94c7339095c30cd55ab3d60012db8845a4dc3
                                    }

                                    // An account which the deletion locked stays locked until the host restores it.
                                    if (note is not { IsLockedByBan: false })
                                    {
                                        account.State = newState;
                                        await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                                        await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
                                            persistence,
                                            shared,
                                            cfg,
                                            account.LoginName,
                                            shadow => shadow.State = newState,
                                            cancellationToken).ConfigureAwait(false);
                                    }

                                    if (note is not null)
                                    {
                                        AccountDeletionStore.TryChangePreviousState(account.LoginName, newState, note.IsLockedByBan && remaining is not null);
                                    }
                                }
                            }).ConfigureAwait(false);
                    }
                    else if (updated.Kind == BanTargetKind.AccountMute)
                    {
                        await TryMutateOfflineAccountAsync(
                            login,
                            updated.TargetDisplay,
                            cancellationToken,
                            async () =>
                            {
                                var shared = this.SharedPersistence;
                                using var context = shared.CreateSharedPlayerContext(cfg);
                                if (await context.GetAccountByLoginNameAsync(updated.TargetDisplay, cancellationToken).ConfigureAwait(false) is { } mutedAccount)
                                {
                                    mutedAccount.ChatBanUntil = null;
                                    await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                                    await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
                                        persistence,
                                        shared,
                                        cfg,
                                        mutedAccount.LoginName,
                                        shadow => shadow.ChatBanUntil = null,
                                        cancellationToken).ConfigureAwait(false);
                                }
                            }).ConfigureAwait(false);
                    }
                    else if (updated.Kind == BanTargetKind.CharacterBan && cfg is not null)
                    {
                        using var context = persistence.CreateNewPlayerContext(cfg);
                        if (await context.GetAccountByCharacterNameAsync(updated.TargetDisplay, cancellationToken).ConfigureAwait(false) is { } owner
                            && owner.Characters.FirstOrDefault(c => c.Name.Equals(updated.TargetDisplay, StringComparison.OrdinalIgnoreCase)) is { } character
                            && character.CharacterStatus == CharacterStatus.Banned)
                        {
                            await TryMutateOfflineAccountAsync(
                                login,
                                owner.LoginName,
                                cancellationToken,
                                async () =>
                                {
                                    character.CharacterStatus = CharacterStatus.Normal;
                                    await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                                }).ConfigureAwait(false);
                        }
                    }
                }

                this.RecordActivity(now, updated, "lift", unbanReason);
                return updated;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private (IReadOnlyList<BanRecord> Items, int Total) SearchCombined(
        string? query,
        BanTargetKind? kindFilter,
        bool activeOnly,
        DateTime nowUtc,
        int offset,
        int limit)
    {
        if (HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled())
        {
            var shared = this.SharedService.Search(query, kindFilter, activeOnly, nowUtc, 0, 200).Items.Where(r => IsSharedKind(r.Kind)).ToArray();
            return (shared.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 200)).ToArray(), shared.Length);
        }

        if (this._injectedRows is not null || ReferenceEquals(this.SharedRows, this.Rows))
        {
            return this.Service.Search(query, kindFilter, activeOnly, nowUtc, offset, limit);
        }

        var sharedMatches = this.SharedService.Search(query, kindFilter, activeOnly, nowUtc, 0, 200).Items;
        var realmMatches = this.Service.Search(query, kindFilter, activeOnly, nowUtc, 0, 200).Items;
        var combined = sharedMatches
            .Concat(realmMatches)
            .GroupBy(r => r.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToArray();
        var boundedOffset = Math.Max(0, offset);
        var boundedLimit = Math.Clamp(limit, 1, 200);
        return (combined.Skip(boundedOffset).Take(boundedLimit).ToArray(), combined.Length);
    }

    private BanRecord? LiftRecord(string recordId, string actorId, string unbanReason, DateTime nowUtc)
    {
        if (this._injectedRows is null && !ReferenceEquals(this.SharedRows, this.Rows)
            && this.SharedService.Lift(recordId, actorId, unbanReason, nowUtc) is { } sharedUpdated)
        {
            return sharedUpdated;
        }

        return this.Service.Lift(recordId, actorId, unbanReason, nowUtc);
    }

    private static async ValueTask TryMutateOfflineAccountAsync(
        ILoginServer login,
        string loginName,
        CancellationToken cancellationToken,
        Func<Task> mutation)
    {
        var snapshot = await login.GetSnapshotAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot.Keys.Contains(loginName, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        var reservationId = System.Security.Cryptography.RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        if (!await login.TryReserveAccountAsync(loginName, reservationId).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await mutation().ConfigureAwait(false);
        }
        finally
        {
            await login.ReleaseAccountReservationAsync(loginName, reservationId).ConfigureAwait(false);
        }
    }

    private void RecordActivity(DateTime nowUtc, BanRecord record, string action, string auditReason)
    {
        try
        {
            var entry = new ActivityLogEntry
            {
                TimestampUtc = nowUtc,
                Kind = ActivityKind.Administration,
                Account = record.Kind is BanTargetKind.AccountBan or BanTargetKind.AccountMute ? record.TargetDisplay : string.Empty,
                Character = record.Kind is BanTargetKind.CharacterBan or BanTargetKind.CharacterMute ? record.TargetDisplay : string.Empty,
                ItemSummary = $"moderation:{action}:{record.Kind}",
                Details = JsonSerializer.Serialize(new
                {
                    kind = "moderation",
                    action,
                    scope = record.Kind.ToString(),
                    target = record.TargetDisplay,
                    expiresAtUtc = record.ExpiresAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                    reason = auditReason,
                }),
            };

            if (activity is not null)
            {
                activity(entry);
            }
            else if (this._injectedRows is null)
            {
                ActivityLogStore.Open(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName)).Append(entry);
            }
        }
        catch
        {
            // Non-fatal: moderation record is already persisted.
        }
    }
}
