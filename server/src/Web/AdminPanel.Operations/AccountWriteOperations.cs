// <copyright file="AccountWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging;

/// <summary>Creates accounts and changes offline accounts without exposing credentials.</summary>
/// <param name="persistence">The persistence provider.</param>
/// <param name="configurations">The shared configuration source.</param>
/// <param name="login">The login server.</param>
/// <param name="executor">The authorization and audit service.</param>
/// <param name="sharedPersistence">Optional shared-account database provider (<c>hnmo</c>).</param>
/// <param name="finalDeletion">Optional final deletion over the databases of all seasons.</param>
/// <param name="logger">Optional logger.</param>
public sealed class AccountWriteOperations(
    IPersistenceContextProvider? persistence,
    IDataSource<GameConfiguration>? configurations,
    ILoginServer login,
    AdminOperationExecutor executor,
    ISharedPersistenceContextProvider? sharedPersistence = null,
    IFinalAccountDeletion? finalDeletion = null,
    ILogger<AccountWriteOperations>? logger = null)
{
    private static readonly SemaphoreSlim[] RegistrationLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// Determines whether accounts can be deleted for good. When the seasons have databases of their own, this
    /// needs the deletion over all of them; otherwise characters would stay there without an account.
    /// </summary>
    /// <returns><c>true</c>, if they can be deleted.</returns>
    [NotExposedToAgents("Only for the page: the deletion itself says the same.")]
    public bool CanDeleteForGood() => finalDeletion is not null || IsPurgeAllowedInCurrentTopology();

    private ISharedPersistenceContextProvider ResolveSharedPersistence()
    {
        if (sharedPersistence is not null)
        {
            return sharedPersistence;
        }

        if (persistence is not null)
        {
            return SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        }

        throw new InvalidOperationException("Neither a shared persistence provider nor a local persistence provider is available.");
    }

    private async ValueTask<(GameConfiguration? Config, ISharedPersistenceContextProvider Shared, IPlayerContext Context)> OpenSharedContextAsync(CancellationToken cancellationToken)
    {
        var shared = this.ResolveSharedPersistence();
        GameConfiguration? config = null;
        if (configurations is not null)
        {
            try
            {
                config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (OwnerNotFoundException) when (sharedPersistence is not null)
            {
                // Standalone Shared Host mode runs without a seeded world GameConfiguration.
                config = null;
            }
        }

        return (config, shared, shared.CreateSharedPlayerContext(config));
    }

    /// <summary>Creates a normal account using the public registration API's validation.</summary>
    /// <param name="loginName">The new login name.</param>
    /// <param name="password">The initial password; never recorded in the audit trail.</param>
    /// <param name="email">The optional email address.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the account was created or already exists.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    public ValueTask<JsonObject> CreateAsync(string loginName, string password, string? email, CancellationToken cancellationToken)
        => this.CreateWithLanguageAsync(loginName, password, email, null, cancellationToken);

    /// <summary>Creates a normal account and persists the website UI language chosen during sign-up.</summary>
    /// <param name="loginName">The new login name.</param>
    /// <param name="password">The initial password; never recorded in the audit trail.</param>
    /// <param name="email">The optional email address.</param>
    /// <param name="languageIsoCode">The optional UI language code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the account was created or already exists.</returns>
    [NotExposedToAgents("Used internally by website registration API; agents create accounts with CreateAsync.")]
    public ValueTask<JsonObject> CreateWithLanguageAsync(string loginName, string password, string? email, string? languageIsoCode, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Operator,
            "accounts_create",
            new { loginName, email },
            async _ =>
            {
                var normalizedLanguage = AccountLanguagePreferences.NormalizeIsoCode(languageIsoCode);
                var registration = new AccountRegistration { LoginName = loginName, Password = password, EMail = email, LanguageIsoCode = normalizedLanguage };
                var validation = new List<ValidationResult>();
                if (!Validator.TryValidateObject(registration, new ValidationContext(registration), validation, true))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            $"Use a login name of 3-10 ASCII letters or digits, a printable ASCII {nameof(password)} of 3-20 characters and a valid optional email address.",
                            "Hãy dùng tên đăng nhập gồm 3-10 chữ cái hoặc chữ số ASCII, mật khẩu 3-20 ký tự ASCII in được và địa chỉ email hợp lệ (nếu có)."),
                        AdminOperationErrorKind.InvalidInput);
                }

                if (AccountDeletionStore.IsPurgedTombstone(loginName))
                {
                    return AdminReadResult.From(new { status = "already_exists", loginName });
                }

                var regLock = RegistrationLocks[Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(loginName)) & 63];
                await regLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                    using var contextScope = context;
                    var bannedMatch = BannedWordsPlugIn.EvaluateForAdminOrRegistration(loginName, config);
                    if (bannedMatch.IsMatched)
                    {
                        throw new AdminOperationException(
                            AdminOperationException.L(
                                $"That account name is reserved or restricted ({bannedMatch.MatchedTerm}, {bannedMatch.MatchMode}).",
                                $"Tên tài khoản này thuộc danh sách hạn chế hoặc dành riêng ({bannedMatch.MatchedTerm}, {bannedMatch.MatchMode})."),
                            AdminOperationErrorKind.InvalidInput);
                    }

                    if (await ExistsNowAsync().ConfigureAwait(false))
                    {
                        return AdminReadResult.From(new { status = "already_exists", loginName });
                    }

                    // The server gives the welcome coins itself, in the save which makes the account. Coins which can't be
                    // given never keep a player out: the account is then made without them, and the answer says so.
                    var passwordHash = BCrypt.Net.BCrypt.HashPassword(password);
                    WelcomeCoinResult welcome;
                    try
                    {
                        welcome = await SaveNewAsync(true).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (await ExistsNowAsync().ConfigureAwait(false))
                        {
                            return AdminReadResult.From(new { status = "already_exists", loginName });
                        }

                        await SaveNewAsync(false).ConfigureAwait(false);
                        welcome = new WelcomeCoinResult(string.Empty, true);
                    }

                    return AdminReadResult.From(new { status = "created", loginName, coins = welcome.Coins, coinsFailed = welcome.CoinsFailed });

                    async ValueTask<bool> ExistsNowAsync()
                    {
                        using var check = shared.CreateSharedPlayerContext(config);
                        return await ExistsAsync(shared, check, loginName, cancellationToken).ConfigureAwait(false);
                    }

                    async ValueTask<WelcomeCoinResult> SaveNewAsync(bool withCoins)
                    {
                        using var context = shared.CreateSharedPlayerContext(config);
                        var account = context.CreateNew<Account>();
                        account.LoginName = loginName;
                        account.EMail = email ?? string.Empty;
                        account.PasswordHash = passwordHash;
                        account.State = AccountState.Normal;
                        account.RegistrationDate = DateTime.UtcNow;
                        if (normalizedLanguage is not null)
                        {
                            account.LanguageIsoCode = normalizedLanguage;
                        }
                        var coins = withCoins
                            ? await WelcomeCoins.AddToNewAccountAsync(context, account, cancellationToken).ConfigureAwait(false)
                            : new WelcomeCoinResult(string.Empty, false);
                        await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                        return coins;
                    }
                }
                finally
                {
                    regLock.Release();
                }
            },
            cancellationToken);

    /// <summary>Changes an offline account's state with a mandatory audit reason.</summary>
    /// <param name="loginName">The exact login name.</param>
    /// <param name="state">The requested state.</param>
    /// <param name="reason">The audit reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new state.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    public ValueTask<JsonObject> SetStateAsync(string loginName, AccountState state, string reason, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Operator,
            "accounts_set_state",
            new { loginName, state = state.ToString(), reason },
            async _ =>
            {
                ValidateReason(reason);
                if (!Enum.IsDefined(state))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("Unknown account state.", "Trạng thái tài khoản không hợp lệ."),
                        AdminOperationErrorKind.InvalidInput);
                }

                var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("Account not found.", "Không tìm thấy tài khoản."),
                        AdminOperationErrorKind.InvalidInput);
                if (AccountDeletionStore.FindByLogin(account.LoginName) is not null)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("This account is soft-deleted. Use Restore instead.", "Tài khoản này đang bị xóa tạm. Hãy dùng chức năng Khôi phục."),
                        AdminOperationErrorKind.InvalidInput);
                }

                await this.RequireOfflineAsync(account.LoginName).ConfigureAwait(false);
                if (IsPrivileged(account.State) || IsPrivileged(state))
                {
                    await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
                }

                account.State = state;
                await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                await SharedPersistenceResolver.SyncMirrorIfPresentAsync(persistence, shared, config, account.LoginName, shadow => shadow.State = state, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.From(new { loginName = account.LoginName, state = state.ToString() });
            },
            cancellationToken);

    /// <summary>Resets an offline account's password without returning or auditing the secret.</summary>
    /// <param name="loginName">The exact login name.</param>
    /// <param name="password">The new password.</param>
    /// <param name="reason">The audit reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A success status with no credentials.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = false)]
    public ValueTask<JsonObject> ResetPasswordAsync(string loginName, string password, string reason, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Operator,
            "accounts_reset_password",
            new { loginName, reason },
            async _ =>
            {
                ValidateReason(reason);
                if (password.Length is < 3 or > 20 || password.Any(c => c is < ' ' or > '~'))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            $"The {nameof(password)} must contain 3-20 printable ASCII characters.",
                            "Mật khẩu phải gồm 3-20 ký tự ASCII in được."),
                        AdminOperationErrorKind.InvalidInput);
                }

                var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("Account not found.", "Không tìm thấy tài khoản."),
                        AdminOperationErrorKind.InvalidInput);
                if (AccountDeletionStore.FindByLogin(account.LoginName) is not null)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("This account is soft-deleted. Use Restore instead.", "Tài khoản này đang bị xóa tạm. Hãy dùng chức năng Khôi phục."),
                        AdminOperationErrorKind.InvalidInput);
                }

                await this.RequireOfflineAsync(account.LoginName).ConfigureAwait(false);
                if (IsPrivileged(account.State))
                {
                    await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
                }

                var hash = BCrypt.Net.BCrypt.HashPassword(password);
                account.PasswordHash = hash;
                await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                await SharedPersistenceResolver.SyncMirrorIfPresentAsync(persistence, shared, config, account.LoginName, shadow => shadow.PasswordHash = hash, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.From(new { loginName = account.LoginName, status = "password_reset" });
            },
            cancellationToken);

    /// <summary>
    /// Changes the other values of an offline account which belong to all seasons, in the shared database. The panels of
    /// Season 9, Arena and Classic use it, because each sign-in copies the shared values over the season's own ones.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="details">The new values.</param>
    /// <param name="shown">
    /// The values which the user saw before the change. Only what differs from them is written, so that a change which
    /// somebody else made meanwhile, e.g. a chat ban, stays.
    /// </param>
    /// <param name="reason">The audit reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The safe result.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents("Account editor of the Season 9, Arena and Classic panels only.")]
    public ValueTask<JsonObject> SetSharedDetailsAsync(string loginName, SharedAccountDetails details, SharedAccountDetails shown, string reason, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_set_shared_details",
            DescribeChange(loginName, details, shown, reason),
            async _ =>
            {
                ValidateReason(reason);
                switch (details.Check(shown))
                {
                    case SharedAccountDetailsProblem.EMail:
                        throw new AdminOperationException(
                            AdminOperationException.L("Use a valid email address.", "Vui lòng nhập địa chỉ email hợp lệ."),
                            AdminOperationErrorKind.InvalidInput);
                    case SharedAccountDetailsProblem.Language:
                        throw new AdminOperationException(
                            AdminOperationException.L("Use a language code of 2 or 3 letters, e.g. en or vi.", "Hãy dùng mã ngôn ngữ gồm 2 hoặc 3 chữ cái, ví dụ en hoặc vi."),
                            AdminOperationErrorKind.InvalidInput);
                    case SharedAccountDetailsProblem.SecurityCode:
                        throw new AdminOperationException(
                            AdminOperationException.L("The security code must contain 3-10 characters.", "Mã bảo mật phải gồm 3-10 ký tự."),
                            AdminOperationErrorKind.InvalidInput);
                }

                var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L("Account not found.", "Không tìm thấy tài khoản."),
                        AdminOperationErrorKind.InvalidInput);
                if (AccountDeletionStore.FindByLogin(account.LoginName) is not null)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("This account is soft-deleted. Use Restore instead.", "Tài khoản này đang bị xóa tạm. Hãy dùng chức năng Khôi phục."),
                        AdminOperationErrorKind.InvalidInput);
                }

                await this.RequireOfflineAsync(account.LoginName).ConfigureAwait(false);
                Apply(account);
                if (context.HasChanges)
                {
                    await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                }

                await SharedPersistenceResolver.SyncMirrorIfPresentAsync(persistence, shared, config, account.LoginName, Apply, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.From(new { loginName = account.LoginName, status = "saved" });

                void Apply(Account target)
                {
                    if (details.EMail != shown.EMail)
                    {
                        target.EMail = details.EMail?.Trim() ?? string.Empty;
                    }

                    if (details.LanguageIsoCode != shown.LanguageIsoCode)
                    {
                        target.LanguageIsoCode = details.LanguageIsoCode!.Trim();
                    }

                    if (details.ChatBanUntil != shown.ChatBanUntil)
                    {
                        target.ChatBanUntil = details.ChatBanUntil is { } until ? DateTime.SpecifyKind(until, DateTimeKind.Utc) : null;
                    }

                    if (!string.IsNullOrEmpty(details.SecurityCode))
                    {
                        target.SecurityCode = details.SecurityCode;
                    }
                }
            },
            cancellationToken);

    /// <summary>Loads soft-deleted account records and the retention window (days).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The retention days and soft-deleted records.</returns>
    [AdminOperation(AdminRole.Operator, ReadOnly = true)]
    public async ValueTask<(int RetentionDays, IReadOnlyList<AccountDeletionStore.DeletedAccountRecord> Deleted)> GetDeletedAccountsAsync(CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Operator, cancellationToken).ConfigureAwait(false);
        return (AccountDeletionStore.GetRetentionDays(), AccountDeletionStore.LoadAll());
    }

    /// <summary>Updates the soft-delete retention window (default 30 days) with an audit entry.</summary>
    /// <param name="retentionDays">Days before permanent removal (1..3650).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Result JSON.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> SetDeletionRetentionDaysAsync(int retentionDays, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_delete_retention",
            new { retentionDays },
            _ =>
            {
                AccountDeletionStore.SetRetentionDays(retentionDays);
                return ValueTask.FromResult(AdminReadResult.From(new { retentionDays = AccountDeletionStore.GetRetentionDays() }));
            },
            cancellationToken);

    /// <summary>Soft-deletes selected player accounts with a required reason and records them in the audit log.</summary>
    /// <param name="loginNames">The account login names to soft-delete.</param>
    /// <param name="reason">The required deletion reason.</param>
    /// <param name="actor">The admin actor name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Summary of soft-deleted accounts.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> SoftDeleteAccountsAsync(
        IReadOnlyCollection<string> loginNames,
        string reason,
        string? actor,
        CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_soft_delete",
            new { loginNames, reason },
            async _ =>
            {
                ValidateReason(reason);
                if (loginNames is null || loginNames.Count == 0)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L("Select at least one account to delete.", "Hãy chọn ít nhất một tài khoản để xóa."),
                        AdminOperationErrorKind.InvalidInput);
                }

                var hostSettings = AdminGiftAuthorityService.LoadHostSettings();
                foreach (var name in loginNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (AdminGiftAuthorityService.IsHostGameAccount(name?.Trim() ?? string.Empty, hostSettings))
                    {
                        throw new AdminOperationException(
                            IsVietnamese
                                ? $"Không thể xóa tạm tài khoản game của chủ server '{name}'."
                                : $"Host game account '{name}' cannot be soft-deleted.",
                            AdminOperationErrorKind.InvalidInput);
                    }
                }

                var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var now = DateTime.UtcNow;
                var retention = AccountDeletionStore.GetRetentionDays();
                var deleted = new List<string>();
                var pendingRecords = new List<AccountDeletionStore.DeletedAccountRecord>();
                foreach (var name in loginNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    await this.RequireOfflineAsync(name).ConfigureAwait(false);
                    if (await HNMO.Interfaces.AuctionAccountGuardRegistry.HasOpenExposureAsync(name, cancellationToken).ConfigureAwait(false))
                    {
                        throw new AdminOperationException(
                            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                                ? $"Tài khoản '{name}' đang có đấu giá hoặc vật phẩm/tiền chờ nhận nên chưa thể xóa."
                                : $"Account '{name}' has active item auctions or unclaimed auction items/payouts and cannot be deleted yet.",
                            AdminOperationErrorKind.InvalidInput);
                    }

                    var account = await context.GetAccountByLoginNameAsync(name, cancellationToken).ConfigureAwait(false);
                    if (account is null)
                    {
                        continue;
                    }

                    // Repeated soft delete is a no-op so original deadline and PreviousState are preserved. An old note of
                    // the clean-up isn't a deletion: the host's own one replaces it.
                    if (AccountDeletionStore.FindByLogin(account.LoginName) is { } note && !IsOldNoteOfTheCleanUp(note))
                    {
                        continue;
                    }

                    var previousState = account.State;
                    account.State = AccountState.Banned;
                    pendingRecords.Add(new AccountDeletionStore.DeletedAccountRecord
                    {
                        LoginName = account.LoginName,
                        DeletedAtUtc = now,
                        PurgeAfterUtc = now.AddDays(retention),
                        DeletedBy = string.IsNullOrWhiteSpace(actor) ? "admin" : actor.Trim(),
                        Reason = reason.Trim(),
                        PreviousState = previousState,
                    });
                    deleted.Add(account.LoginName);
                }

                if (deleted.Count > 0)
                {
                    await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                    foreach (var rec in pendingRecords)
                    {
                        await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
                            persistence,
                            shared,
                            config,
                            rec.LoginName,
                            shadow => shadow.State = AccountState.Banned,
                            cancellationToken).ConfigureAwait(false);
                        AccountDeletionStore.Upsert(rec);
                    }
                }

                return AdminReadResult.From(new { deleted, retentionDays = retention });
            },
            cancellationToken);

    /// <summary>Restores a soft-deleted account and writes an audit entry.</summary>
    /// <param name="loginName">The login name to restore.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Result JSON.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> RestoreDeletedAccountAsync(string loginName, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_restore",
            new { loginName },
            async _ =>
            {
                var record = AccountDeletionStore.LoadAll().FirstOrDefault(r => string.Equals(r.LoginName, loginName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new AdminOperationException(
                        AdminOperationException.L($"Deleted account '{loginName}' was not found.", $"Không tìm thấy tài khoản đã xóa '{loginName}'."),
                        AdminOperationErrorKind.InvalidInput);
                if (record.FinalDeletionStartedAtUtc is not null)
                {
                    throw new AdminOperationException(
                        IsVietnamese
                            ? $"Tài khoản '{record.LoginName}' đã bị xóa một phần, nên không khôi phục được nữa. Hãy xóa vĩnh viễn lần nữa để hoàn tất."
                            : $"A part of account '{record.LoginName}' is already deleted for good, so it can't be restored any more. Delete it permanently again to finish.",
                        AdminOperationErrorKind.InvalidInput);
                }

                var (config, shared, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var account = await context.GetAccountByLoginNameAsync(record.LoginName, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L($"Account '{record.LoginName}' no longer exists in the database.", $"Tài khoản '{record.LoginName}' không còn tồn tại trong cơ sở dữ liệu."),
                        AdminOperationErrorKind.InvalidInput);
                account.State = record.PreviousState;
                await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
                    persistence,
                    shared,
                    config,
                    record.LoginName,
                    shadow => shadow.State = record.PreviousState,
                    cancellationToken).ConfigureAwait(false);

                AccountDeletionStore.Remove(record.LoginName);
                return AdminReadResult.From(new { loginName = record.LoginName, status = "restored" });
            },
            cancellationToken);

    /// <summary>Permanently deletes a soft-deleted account and writes an audit entry.</summary>
    /// <param name="loginName">The login name to permanently remove.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Result JSON.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> PermanentlyDeleteAccountAsync(string loginName, CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_permanent_delete",
            new { loginName },
            async _ =>
            {
                this.EnsureCanDeleteForGood();
                var now = DateTime.UtcNow;
                var record = AccountDeletionStore.FindByLogin(loginName)
                    ?? throw new AdminOperationException(
                        AdminOperationException.L($"Account '{loginName}' must be soft-deleted before permanent purge.", $"Tài khoản '{loginName}' phải được xóa tạm trước khi xóa vĩnh viễn."),
                        AdminOperationErrorKind.InvalidInput);
                if (now < record.PurgeAfterUtc)
                {
                    throw new AdminOperationException(
                        AdminOperationException.L($"Account '{record.LoginName}' cannot be purged before {record.PurgeAfterUtc:yyyy-MM-dd HH:mm} UTC.", $"Không thể xóa vĩnh viễn tài khoản '{record.LoginName}' trước {record.PurgeAfterUtc:yyyy-MM-dd HH:mm} UTC."),
                        AdminOperationErrorKind.InvalidInput);
                }

                if (!IsPurgeAllowedInCurrentTopology())
                {
                    if (await this.DeleteInAllSeasonsAsync(record, now, cancellationToken).ConfigureAwait(false) is { } obstacle)
                    {
                        throw new AdminOperationException(obstacle, AdminOperationErrorKind.InvalidInput);
                    }

                    return AdminReadResult.From(new { loginName = record.LoginName, status = "permanently_deleted" });
                }

                var (_, _, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var account = await context.GetAccountByLoginNameAsync(record.LoginName, cancellationToken).ConfigureAwait(false);
                var leftoversDeleted = true;
                if (account is not null && (record.DeletedAccountId is null || account.GetId() == record.DeletedAccountId.Value))
                {
                    if (IsOldNoteOfTheCleanUp(record))
                    {
                        throw new AdminOperationException(TextOfOldNote(record), AdminOperationErrorKind.InvalidInput);
                    }

                    if (account.State != AccountState.Banned)
                    {
                        throw new AdminOperationException(
                            AdminOperationException.L(
                                $"Account '{record.LoginName}' is not banned (state is {account.State}); restore or re-ban before purging.",
                                $"Tài khoản '{record.LoginName}' không ở trạng thái bị khóa (đang là {account.State}); hãy khôi phục hoặc khóa lại trước khi xóa vĩnh viễn."),
                            AdminOperationErrorKind.InvalidInput);
                    }

                    if (record.DeletedBy == AccountDeletionStore.MaintenanceActor
                        && await MustBeKeptAsync(
                            context,
                            record,
                            account,
                            persistence is not null
                                ? await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false)
                                : new Dictionary<string, SeasonAccountContent>(),
                            cancellationToken).ConfigureAwait(false))
                    {
                        throw new AdminOperationException(
                            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                                ? $"Tài khoản '{record.LoginName}' do công cụ dọn dẹp đánh dấu xóa nhưng có thể vẫn còn nhân vật, vật phẩm hoặc xu, nên không bị xóa. Hãy khôi phục tài khoản."
                                : $"Account '{record.LoginName}' was marked by the clean-up of inactive accounts but may still own characters, items or coins, so it was not deleted. Restore the account.",
                            AdminOperationErrorKind.InvalidInput);
                    }

                    await this.RequireOfflineAsync(account.LoginName).ConfigureAwait(false);
                    if (await HNMO.Interfaces.AuctionAccountGuardRegistry.HasOpenExposureAsync(account.LoginName, cancellationToken).ConfigureAwait(false))
                    {
                        throw new AdminOperationException(
                            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                                ? $"Tài khoản '{record.LoginName}' đang có đấu giá hoặc vật phẩm/tiền chờ nhận nên chưa thể xóa vĩnh viễn."
                                : $"Account '{record.LoginName}' has active item auctions or unclaimed auction items/payouts and cannot be permanently deleted yet.",
                            AdminOperationErrorKind.InvalidInput);
                    }

                    if (AccountOpenBusiness.Find(record.LoginName, now) is { } open)
                    {
                        throw new AdminOperationException(TextOf(open, record.LoginName), AdminOperationErrorKind.InvalidInput);
                    }

                    var accountId = account.GetId();
                    var charIds = account.Characters.Select(c => c.GetId()).ToList();
                    var charNames = account.Characters.Select(c => c.Name).Where(n => !string.IsNullOrEmpty(n)).ToList();
                    record.DeletedAccountId = accountId;
                    record.DeletedCharacterIds = charIds;
                    record.DeletedCharacterNames = charNames;
                    AccountDeletionStore.Upsert(record);

                    await context.DeleteAsync(account).ConfigureAwait(false);
                    await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                    if (HNMO.Interfaces.AuctionStoreRegistry.Current is { } auctionStore)
                    {
                        await auctionStore.DeleteAccountRowsAsync(record.LoginName, cancellationToken).ConfigureAwait(false);
                    }

                    leftoversDeleted = await this.TryDeleteLeftoversAsync(record.LoginName, accountId, charIds, charNames, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    leftoversDeleted = await this.TryDeleteLeftoversAsync(
                        record.LoginName,
                        record.DeletedAccountId ?? Guid.Empty,
                        record.DeletedCharacterIds ?? [],
                        record.DeletedCharacterNames ?? [],
                        cancellationToken).ConfigureAwait(false);
                }

                AccountDeletionStore.RecordPurgedTombstone(record.LoginName, now);
                if (leftoversDeleted)
                {
                    AccountDeletionStore.Remove(record.LoginName);
                }

                return AdminReadResult.From(new { loginName = record.LoginName, status = "permanently_deleted" });
            },
            cancellationToken);

    /// <summary>Permanently purges all soft-deleted accounts whose retention window has expired.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Purged login names.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> PurgeExpiredDeletedAccountsAsync(CancellationToken cancellationToken)
        => executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_purge_expired",
            new { },
            async _ =>
            {
                this.EnsureCanDeleteForGood();
                var now = DateTime.UtcNow;
                var expired = AccountDeletionStore.LoadAll().Where(r => r.PurgeAfterUtc <= now).ToList();
                if (expired.Count == 0)
                {
                    return AdminReadResult.From(new { purged = Array.Empty<string>(), kept = Array.Empty<string>(), postponed = Array.Empty<string>() });
                }

                if (!IsPurgeAllowedInCurrentTopology())
                {
                    return await this.PurgeInAllSeasonsAsync(expired, now, cancellationToken).ConfigureAwait(false);
                }

                // The clean-up of earlier versions called accounts empty which own characters in another season.
                var elsewhere = persistence is not null && expired.Any(r => r.DeletedBy == AccountDeletionStore.MaintenanceActor)
                    ? await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false)
                    : new Dictionary<string, SeasonAccountContent>();

                var (_, _, context) = await this.OpenSharedContextAsync(cancellationToken).ConfigureAwait(false);
                using var contextScope = context;
                var purged = new List<string>();
                var kept = new List<string>();
                var postponed = new List<string>();
                foreach (var record in expired)
                {
                    var account = await context.GetAccountByLoginNameAsync(record.LoginName, cancellationToken).ConfigureAwait(false);
                    if (account is not null && (record.DeletedAccountId is null || account.GetId() == record.DeletedAccountId.Value))
                    {
                        if (IsOldNoteOfTheCleanUp(record))
                        {
                            kept.Add(record.LoginName);
                            continue;
                        }

                        if (account.State != AccountState.Banned)
                        {
                            continue;
                        }

                        if (await HNMO.Interfaces.AuctionAccountGuardRegistry.HasOpenExposureAsync(account.LoginName, cancellationToken).ConfigureAwait(false)
                            || (record.DeletedBy == AccountDeletionStore.MaintenanceActor
                                && await MustBeKeptAsync(context, record, account, elsewhere, cancellationToken).ConfigureAwait(false)))
                        {
                            kept.Add(record.LoginName);
                            continue;
                        }

                        await this.RequireOfflineAsync(account.LoginName).ConfigureAwait(false);
                        if (AccountOpenBusiness.Find(record.LoginName, now) is { } open)
                        {
                            postponed.Add(TextOf(open, record.LoginName));
                            continue;
                        }

                        var accountId = account.GetId();
                        var charIds = account.Characters.Select(c => c.GetId()).ToList();
                        var charNames = account.Characters.Select(c => c.Name).Where(n => !string.IsNullOrEmpty(n)).ToList();
                        record.DeletedAccountId = accountId;
                        record.DeletedCharacterIds = charIds;
                        record.DeletedCharacterNames = charNames;
                        AccountDeletionStore.Upsert(record);

                        await context.DeleteAsync(account).ConfigureAwait(false);
                        await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                        var leftoversDeleted = await this.TryDeleteLeftoversAsync(record.LoginName, accountId, charIds, charNames, cancellationToken).ConfigureAwait(false);

                        AccountDeletionStore.RecordPurgedTombstone(record.LoginName, now);
                        if (leftoversDeleted)
                        {
                            AccountDeletionStore.Remove(record.LoginName);
                        }

                        purged.Add(record.LoginName);
                        continue;
                    }

                    var retryOk = await this.TryDeleteLeftoversAsync(
                        record.LoginName,
                        record.DeletedAccountId ?? Guid.Empty,
                        record.DeletedCharacterIds ?? [],
                        record.DeletedCharacterNames ?? [],
                        cancellationToken).ConfigureAwait(false);
                    AccountDeletionStore.RecordPurgedTombstone(record.LoginName, now);
                    if (retryOk)
                    {
                        AccountDeletionStore.Remove(record.LoginName);
                    }

                    purged.Add(record.LoginName);
                }

                if (purged.Count > 0)
                {
                    await SaveAsync(context, cancellationToken).ConfigureAwait(false);
                }

                return AdminReadResult.From(new { purged, kept, postponed });
            },
            cancellationToken);

    /// <summary>
    /// Whether an account which the clean-up marked must not be deleted: it has characters in any season, vault items in
    /// a season other than Season 6.3, or other valuables, or the note comes from a version which took real players for empty accounts.
    /// </summary>
    private static async ValueTask<bool> MustBeKeptAsync(
        IPlayerContext context,
        AccountDeletionStore.DeletedAccountRecord record,
        Account account,
        IReadOnlyDictionary<string, SeasonAccountContent> elsewhere,
        CancellationToken cancellationToken)
        => IsOldNoteOfTheCleanUp(record)
            || account.Characters.Count > 0
            || elsewhere.ContainsKey(account.LoginName)
            || await AccountValuables.HasAnyAsync(context, account, cancellationToken).ConfigureAwait(false);

    private static bool IsOldNoteOfTheCleanUp(AccountDeletionStore.DeletedAccountRecord record)
        => record.DeletedBy == AccountDeletionStore.MaintenanceActor && !record.AllSeasonsChecked;

    private static bool IsVietnamese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private static string TextOfOldNote(AccountDeletionStore.DeletedAccountRecord record) => IsVietnamese
        ? $"Tài khoản '{record.LoginName}' do công cụ dọn dẹp đánh dấu xóa và có thể vẫn còn nhân vật, nên không bị xóa. Hãy khôi phục tài khoản."
        : $"Account '{record.LoginName}' was marked by the clean-up of inactive accounts and may still own characters, so it was not deleted. Restore the account.";

    private static string TextOf(FinalAccountDeletionResult result, string loginName)
    {
        var place = result.Season is { } season
            ? HnmoSeasonInstance.Describe(season).DisplayName
            : IsVietnamese ? "tài khoản chung" : "the shared accounts";
        var reason = result.Obstacle switch
        {
            FinalAccountDeletionObstacle.NotBanned => IsVietnamese
                ? $"Tài khoản '{loginName}' không còn bị khóa, nên không bị xóa. Hãy khôi phục hoặc khóa lại tài khoản."
                : $"Account '{loginName}' is not banned any more, so it was not deleted. Restore it or ban it again.",
            FinalAccountDeletionObstacle.NotOnePlayer => IsVietnamese
                ? $"Có nhiều tài khoản chỉ khác '{loginName}' ở chữ hoa, chữ thường, hoặc đó là bot ({place}), nên không xóa gì."
                : $"Several accounts differ from '{loginName}' only in capital letters, or it is a bot ({place}), so nothing was deleted there.",
            FinalAccountDeletionObstacle.OpenPayment => IsVietnamese
                ? $"Tài khoản '{loginName}' còn một giao dịch chưa xong ở {place}. Hãy thử lại sau vài phút."
                : $"Account '{loginName}' has a payment which isn't finished yet ({place}). Try again in a few minutes.",
            FinalAccountDeletionObstacle.AccessRefused when SeasonSixDataHint.For(isAccessRefused: true) is { } hint => IsVietnamese
                ? $"Chưa xóa xong tài khoản '{loginName}'. {hint}"
                : $"Account '{loginName}' could not be deleted completely. {hint}",
            _ => IsVietnamese
                ? $"Chưa xóa xong tài khoản '{loginName}' vì cơ sở dữ liệu của {place} không trả lời. Hãy thử lại."
                : $"Account '{loginName}' could not be deleted completely, because the database of {place} did not answer. Try again.",
        };
        return !result.HasDeleted
            ? reason
            : reason + (IsVietnamese ? " Một phần đã bị xóa; lần sau HNMO xóa tiếp phần còn lại." : " A part is already deleted; the next try goes on with the rest.");
    }

    private static string TextOf((AccountOpenBusiness.Kind Kind, string? Season) open, string loginName)
    {
        var place = open.Season is { } season
            ? HnmoSeasonInstance.Describe(season).DisplayName
            : IsVietnamese ? "phần dùng chung" : "shared by all seasons";
        var (en, vi) = open.Kind switch
        {
            AccountOpenBusiness.Kind.Escrow => ("a trade contract which isn't finished, or money of one which must be paid out or sent back. Settle it on the page of the trade contracts", "một hợp đồng giao dịch chưa xong, hoặc tiền của hợp đồng chưa trả hay chưa hoàn. Hãy giải quyết ở trang hợp đồng giao dịch"),
            AccountOpenBusiness.Kind.CashOut => ("a request for a payout which isn't paid or refused", "một yêu cầu rút tiền chưa trả hoặc chưa từ chối"),
            AccountOpenBusiness.Kind.TradeCredit => ("trade credit, which is worth real money. Restore the account, so that the player can have it paid out or exchange it for coins", "tín dụng giao dịch, có giá trị như tiền thật. Hãy khôi phục tài khoản để người chơi rút tiền hoặc đổi thành xu"),
            AccountOpenBusiness.Kind.Market => ("an offer, a purchase or a payout on the market. Take the offer down or wait until it is finished", "một món đang bán, một lần mua hoặc một khoản trả ở chợ. Hãy gỡ món đang bán hoặc chờ xong"),
            AccountOpenBusiness.Kind.Vip => ("a VIP purchase or removal which isn't finished", "một lần mua hoặc gỡ VIP chưa xong"),
            AccountOpenBusiness.Kind.TopUp => ("a top-up which isn't finished, or a transfer you still have to check", "một lần nạp chưa xong, hoặc một khoản chuyển tiền bạn chưa kiểm tra"),
            _ => ("a saved file which can't be read, so HNMO doesn't know what is open", "một tệp lưu không đọc được nên HNMO không biết còn gì chưa xong"),
        };
        return IsVietnamese
            ? $"Chưa xóa tài khoản '{loginName}' vì còn ({place}): {vi}."
            : $"Account '{loginName}' was not deleted, because there still is ({place}): {en}.";
    }

    private static bool IsPurgeAllowedInCurrentTopology()
    {
        try
        {
            EnsurePurgeAllowedInCurrentTopology();
            return true;
        }
        catch (AdminOperationException)
        {
            return false;
        }
    }

    private void EnsureCanDeleteForGood()
    {
        if (finalDeletion is null)
        {
            EnsurePurgeAllowedInCurrentTopology();
        }
    }

    private async ValueTask<JsonObject> PurgeInAllSeasonsAsync(List<AccountDeletionStore.DeletedAccountRecord> expired, DateTime now, CancellationToken cancellationToken)
    {
        var purged = new List<string>();
        var kept = new List<string>();
        var postponed = new List<string>();
        foreach (var record in expired)
        {
            if (IsOldNoteOfTheCleanUp(record))
            {
                kept.Add(record.LoginName);
            }
            else
            {
                string? obstacle;
                try
                {
                    obstacle = await this.DeleteInAllSeasonsAsync(record, now, cancellationToken).ConfigureAwait(false);
                }
                catch (AdminOperationException ex)
                {
                    obstacle = ex.Message; // online: the others are deleted nevertheless
                }

                if (obstacle is null)
                {
                    purged.Add(record.LoginName);
                }
                else
                {
                    postponed.Add(obstacle);
                }
            }
        }

        return AdminReadResult.From(new { purged, kept, postponed });
    }

    /// <summary>Deletes an account in the databases of all seasons and the shared one.</summary>
    /// <returns>Why it isn't deleted completely; <c>null</c> when it is.</returns>
    private async ValueTask<string?> DeleteInAllSeasonsAsync(AccountDeletionStore.DeletedAccountRecord record, DateTime now, CancellationToken cancellationToken)
    {
        if (IsOldNoteOfTheCleanUp(record))
        {
            return TextOfOldNote(record);
        }

        await this.RequireOfflineAsync(record.LoginName).ConfigureAwait(false);

        if (AccountOpenBusiness.Find(record.LoginName, now) is { } open)
        {
            return TextOf(open, record.LoginName);
        }

        if (await HNMO.Interfaces.AuctionAccountGuardRegistry.HasOpenExposureAsync(record.LoginName, cancellationToken).ConfigureAwait(false))
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                ? $"Tài khoản '{record.LoginName}' đang có đấu giá hoặc vật phẩm/tiền chờ nhận nên chưa thể xóa vĩnh viễn."
                : $"Account '{record.LoginName}' has active item auctions or unclaimed auction items/payouts and cannot be permanently deleted yet.";
        }

        // Written before the first season, so that nobody restores half an account after an interruption.
        var isFirstTry = record.FinalDeletionStartedAtUtc is null;
        record.FinalDeletionStartedAtUtc ??= now;
        AccountDeletionStore.Upsert(record);
        var result = await finalDeletion!.DeleteAsync(record.LoginName, cancellationToken).ConfigureAwait(false);
        if (result.Obstacle is not null)
        {
            if (isFirstTry && !result.HasDeleted)
            {
                record.FinalDeletionStartedAtUtc = null;
                AccountDeletionStore.Upsert(record);
            }

            return TextOf(result, record.LoginName);
        }

        AccountDeletionStore.RecordPurgedTombstone(record.LoginName, now);
        AccountDeletionStore.Remove(record.LoginName);
        return null;
    }

    private async ValueTask<bool> TryDeleteLeftoversAsync(
        string loginName,
        Guid accountId,
        IReadOnlyList<Guid> characterIds,
        IReadOnlyList<string> characterNames,
        CancellationToken cancellationToken)
    {
        if (finalDeletion is null)
        {
            return true;
        }

        try
        {
            await finalDeletion.DeleteLeftoversAsync(loginName, accountId, characterIds, characterNames, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Final account leftover cleanup failed for {LoginName}; tombstone recorded and cleanup remains retryable.", loginName);
            System.Diagnostics.Trace.TraceWarning($"Final account leftover cleanup failed for '{loginName}': {ex.Message}");
            return false;
        }
    }

    /// <summary>Validates that permanent account purge is allowed in the current hosting topology.</summary>
    /// <param name="hostOverride">Optional host settings override (defaults to disk settings).</param>
    /// <param name="usesSeparateSharedDbOverride">Optional override for <see cref="HnmoSeasonInstance.UsesSeparateSharedDatabase"/>.</param>
    /// <param name="rawHostModeOverride">Optional override for <see cref="HnmoHostModeParser.EnvironmentVariableName"/>.</param>
    internal static void EnsurePurgeAllowedInCurrentTopology(
        HNMO.Interfaces.HostSettings? hostOverride = null,
        bool? usesSeparateSharedDbOverride = null,
        string? rawHostModeOverride = null)
    {
        var host = hostOverride ?? HNMO.Interfaces.HostSettingsStore.TryLoad(HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var usesSeparateSharedDb = usesSeparateSharedDbOverride ?? HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase();
        var standaloneSharedHost = HNMO.Interfaces.HnmoSeasonInstance.IsStandaloneSharedHostEnabled(host, rawHostModeOverride);
        if (usesSeparateSharedDb
            || standaloneSharedHost
            || (host is not null && (host.SeasonNineEnabled || host.ArenaEnabled || host.ClassicEnabled)))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Permanent account purge is disabled while another season (Season 9, Arena, or Classic 0.97d), split Season 6.3 database, or standalone Shared Host mode is enabled.",
                    "Không thể xóa vĩnh viễn tài khoản khi đang bật season khác (Season 9, Arena hoặc Classic 0.97d), tách cơ sở dữ liệu Season 6.3 hoặc chạy chế độ Shared Host độc lập."),
                AdminOperationErrorKind.InvalidInput);
        }
    }

    /// <summary>Validates that an operational audit reason is bounded and nonempty.</summary>
    /// <param name="reason">The reason.</param>
    internal static void ValidateReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000)
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    $"An audit {nameof(reason)} of 1-1000 characters is required.",
                    "Cần nhập lý do dài 1-1000 ký tự."),
                AdminOperationErrorKind.InvalidInput);
        }
    }

    private static async ValueTask<bool> ExistsAsync(ISharedPersistenceContextProvider shared, IPlayerContext context, string loginName, CancellationToken cancellationToken)
    {
        if (shared is ISharedAccountStore store && await store.FindAsync(loginName, cancellationToken).ConfigureAwait(false) is not null)
        {
            return true;
        }

        return await context.AccountExistsIgnoreCaseAsync(loginName, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsPrivileged(AccountState state) => state is not (AccountState.Normal or AccountState.Banned or AccountState.TemporarilyBanned);

    private static JsonObject DescribeChange(string loginName, SharedAccountDetails details, SharedAccountDetails shown, string reason)
    {
        var result = new JsonObject { ["loginName"] = loginName };
        if (details.EMail != shown.EMail)
        {
            result["eMail"] = details.EMail;
        }

        if (details.LanguageIsoCode != shown.LanguageIsoCode)
        {
            result["languageIsoCode"] = details.LanguageIsoCode;
        }

        if (details.ChatBanUntil != shown.ChatBanUntil)
        {
            result["chatBanUntil"] = details.ChatBanUntil;
        }

        if (!string.IsNullOrEmpty(details.SecurityCode))
        {
            result["newSecurityCode"] = true;
        }

        result["reason"] = reason;
        return result;
    }

    private static async ValueTask SaveAsync(IContext context, CancellationToken cancellationToken)
    {
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new AdminOperationException(AdminOperationException.L("The account change could not be saved.", "Không thể lưu thay đổi tài khoản."));
        }
    }

    private async ValueTask RequireOfflineAsync(string loginName)
    {
        if ((await login.GetSnapshotAsync().ConfigureAwait(false)).Keys.Contains(loginName, StringComparer.OrdinalIgnoreCase))
        {
            throw new AdminOperationException(AdminOperationException.L(
                "The account is online. Disconnect this account first, or ban the online character.",
                "Tài khoản đang trực tuyến. Hãy ngắt kết nối tài khoản này trước, hoặc khóa nhân vật đang chơi."));
        }
    }
}
