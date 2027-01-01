// <copyright file="MaintenanceToolsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using PersistenceIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Audited server maintenance operations (ROADMAP 14.8): inactive/empty account finder and cleanup,
/// search for items with the same serial, and character experience fixer, all with dry-run previews.
/// The accounts are shared by all seasons; items and characters are those of the season whose panel is open.
/// </summary>
/// <param name="persistence">Persistence context provider.</param>
/// <param name="configurations">Game configuration source.</param>
/// <param name="executor">Authorization and audit executor.</param>
/// <param name="timeProvider">Clock provider.</param>
/// <param name="sharedPersistence">Optional shared-account persistence provider (<c>hnmo</c>).</param>
/// <param name="loginServer">Tells who is online; nobody who plays is touched.</param>
/// <param name="itemSerials">Finds items with the same serial; by default in the database of this season.</param>
public sealed class MaintenanceToolsOperations(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    AdminOperationExecutor executor,
    TimeProvider timeProvider,
    ISharedPersistenceContextProvider? sharedPersistence = null,
    ILoginServer? loginServer = null,
    IItemSerialDatabase? itemSerials = null)
{
    /// <summary>The audit log refuses a longer entry. What was removed also stands in the item history.</summary>
    private const int MaximumAuditedIds = 100;

    private static readonly SemaphoreSlim RemovalLock = new(1, 1);

    private ISharedPersistenceContextProvider SharedPersistence => SharedPersistenceResolver.Resolve(persistence, sharedPersistence);

    /// <summary>Dry-run scan for inactive (and optionally empty) player accounts.</summary>
    /// <param name="minInactiveDays">Minimum days since registration.</param>
    /// <param name="emptyOnly">When true, match only accounts with zero characters and zero vault items.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching candidate accounts.</returns>
    [NotExposedToAgents("Admin panel dry-run maintenance preview only.")]
    public async ValueTask<IReadOnlyList<MaintenanceAccountCandidate>> PreviewInactiveAccountsAsync(
        int minInactiveDays,
        bool emptyOnly,
        CancellationToken cancellationToken)
        => (await this.ScanInactiveAccountsAsync(minInactiveDays, emptyOnly, cancellationToken).ConfigureAwait(false)).Candidates;

    /// <summary>Like <see cref="PreviewInactiveAccountsAsync"/>, with the numbers of the accounts which stay, and why.</summary>
    /// <param name="minInactiveDays">Minimum days since the last sign-in, or the registration if none is known.</param>
    /// <param name="emptyOnly">When true, match only accounts with zero characters and zero vault items.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching accounts and the numbers.</returns>
    [NotExposedToAgents("Admin panel dry-run maintenance preview only.")]
    public async ValueTask<MaintenanceAccountPreview> ScanInactiveAccountsAsync(
        int minInactiveDays,
        bool emptyOnly,
        CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var elsewhere = await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false);
        var result = new List<MaintenanceAccountCandidate>();
        var found = await this.ListInactiveLoginsAsync(config, elsewhere, minInactiveDays, cancellationToken).ConfigureAwait(false);
        var online = await this.GetOnlineLoginsAsync().ConfigureAwait(false);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var login in found.Logins)
        {
            using var context = this.SharedPersistence.CreateNewPlayerContext(config);
            if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is { } account
                && await OwnsNothingAsync(context, account, elsewhere, emptyOnly, cancellationToken).ConfigureAwait(false))
            {
                DateTime? lastSignIn = found.LastLogins.TryGetValue(account.LoginName, out var lastLogin) ? lastLogin : null;
                result.Add(new MaintenanceAccountCandidate(
                    (account as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                    account.LoginName,
                    account.RegistrationDate,
                    (account.Vault?.Items.Count ?? 0) + elsewhere.GetValueOrDefault(account.LoginName).VaultItems)
                {
                    LastSignInUtc = lastSignIn,
                    InactiveDays = Math.Max(0, (int)(now - (lastSignIn ?? account.RegistrationDate)).TotalDays),
                    IsOnline = online.Contains(account.LoginName),
                    VaultItems = account.Vault?.Items.Select(item => $"{item.Definition?.Name} +{item.Level}").ToList() ?? [],
                });
            }
        }

        return new MaintenanceAccountPreview(
            result
                .OrderBy(c => c.RegistrationDateUtc)
                .ThenBy(c => c.LoginName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            found.Checked,
            found.Protected,
            found.Active,
            found.Checked - found.Protected - found.Active - result.Count);
    }

    /// <summary>
    /// Bans the previewed accounts which are still inactive and own nothing, and marks them for the final deletion after
    /// the retention time. Records an audit entry.
    /// </summary>
    /// <param name="minInactiveDays">Minimum days since the last sign-in.</param>
    /// <param name="emptyOnly">When true, only accounts without vault items.</param>
    /// <param name="previewed">The accounts which the host saw in the preview; no other account is touched.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of marked accounts.</returns>
    [NotExposedToAgents("Destructive maintenance cleanup requires interactive dry-run confirmation in admin panel.")]
    public ValueTask<int> PurgeInactiveAccountsAsync(
        int minInactiveDays,
        bool emptyOnly,
        IReadOnlyCollection<string> previewed,
        CancellationToken cancellationToken) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "maintenance_purge_inactive_accounts",
            new { minInactiveDays, emptyOnly },
            async _ =>
            {
                var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var elsewhere = await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false);
                var seen = previewed.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var started = timeProvider.GetUtcNow().UtcDateTime;
                var retention = AccountDeletionStore.GetRetentionDays();
                var marked = new List<AccountDeletionStore.DeletedAccountRecord>();
                try
                {
                    foreach (var login in (await this.ListInactiveLoginsAsync(config, elsewhere, minInactiveDays, cancellationToken).ConfigureAwait(false)).Logins.Where(seen.Contains))
                    {
                        await this.WhileOfflineAsync(login, MarkAsync).ConfigureAwait(false);

                        async ValueTask MarkAsync()
                        {
                            using var context = this.SharedPersistence.CreateNewPlayerContext(config);
                            if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is not { } account
                                || IsProtected(account)
                                || !await OwnsNothingAsync(context, account, elsewhere, emptyOnly, cancellationToken).ConfigureAwait(false))
                            {
                                return;
                            }

                            // The note comes first: an account which is banned without one can't be found and restored.
                            var note = new AccountDeletionStore.DeletedAccountRecord
                            {
                                LoginName = account.LoginName,
                                DeletedAtUtc = started,
                                PurgeAfterUtc = started.AddDays(retention),
                                DeletedBy = AccountDeletionStore.MaintenanceActor,
                                AllSeasonsChecked = true,
                                Reason = $"Inactive account cleanup (>{minInactiveDays} days)",
                                PreviousState = account.State,
                            };
                            AccountDeletionStore.Upsert(note);
                            marked.Add(note);
                            await this.SetStateAsync(context, config, account, AccountState.Banned, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    // Somebody may have come back while the accounts were looked at.
                    var online = await this.GetOnlineLoginsAsync().ConfigureAwait(false);
                    var lastLogins = AccountDeletionStore.LoadLastLogins();
                    var ownedNow = await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false);
                    foreach (var note in marked.ToList())
                    {
                        if (online.Contains(note.LoginName)
                            || (lastLogins.TryGetValue(note.LoginName, out var lastLogin) && lastLogin >= started)
                            || ownedNow.GetValueOrDefault(note.LoginName) != elsewhere.GetValueOrDefault(note.LoginName))
                        {
                            await this.UndoAsync(config, note).ConfigureAwait(false);
                            marked.Remove(note);
                        }
                    }
                }
                catch
                {
                    foreach (var note in marked)
                    {
                        try
                        {
                            await this.UndoAsync(config, note).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            // Its note stays, so the host can restore it. The others must still be taken back.
                        }
                    }

                    throw;
                }

                return marked.Count;
            },
            cancellationToken);

    /// <summary>
    /// Lists the items which share their serial with another item of this season. Copies which the host allowed on the
    /// page "Duplicate items" aren't listed.
    /// </summary>
    /// <param name="stateFile">The state file of the duplicate check, which holds the host's decisions.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The copies, grouped by serial; the one which stays comes first.</returns>
    [NotExposedToAgents("Admin panel dry-run maintenance preview only.")]
    public async ValueTask<IReadOnlyList<MaintenanceDuplicateItemOccurrence>> PreviewDuplicateItemsAsync(string? stateFile, CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var rows = await this.FindDuplicatesAsync(stateFile, cancellationToken).ConfigureAwait(false);
        var (untouched, banned) = await this.JudgeOwnersAsync(config, rows, cancellationToken).ConfigureAwait(false);
        var online = await this.GetOnlineLoginsAsync().ConfigureAwait(false);
        return rows
            .GroupBy(row => row.Serial)
            .SelectMany(copies => MaintenanceDuplicateItemOccurrence.Judge(copies, untouched, banned))
            .Select(copy => copy with { IsOwnerOnline = online.Contains(copy.AccountLogin) })
            .ToList();
    }

    /// <summary>
    /// Removes the given copies, as long as another copy with the same serial stays which a player can use.
    /// While a copy is removed, nobody can sign in to an account which holds one with the same serial. Nothing is
    /// removed when the owner of the copy which stays is online: that copy may be gone already and not saved yet.
    /// </summary>
    /// <param name="itemIds">The ids of the copies which the host chose.</param>
    /// <param name="stateFile">The state file of the duplicate check; a case with one copy left is closed there.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of removed copies, and of items where an error occurred.</returns>
    [NotExposedToAgents("Destructive duplicate item removal requires interactive dry-run confirmation in admin panel.")]
    public ValueTask<MaintenanceDuplicateRemoval> RemoveDuplicateItemsAsync(IReadOnlyCollection<Guid> itemIds, string? stateFile, CancellationToken cancellationToken) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "maintenance_remove_duplicate_items",
            new { count = itemIds.Count, itemIds = itemIds.Take(MaximumAuditedIds) },
            async actor =>
            {
                // Two hosts who each remove another copy of the same item must not remove both.
                await RemovalLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return await this.RemoveCopiesAsync(itemIds.ToHashSet(), stateFile, actor.Name, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    RemovalLock.Release();
                }
            },
            cancellationToken);

    /// <summary>Dry-run scan for characters whose stored experience is out of bounds for their current level.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Detected experience issues and their repaired values.</returns>
    [NotExposedToAgents("Admin panel dry-run maintenance preview only.")]
    public async ValueTask<IReadOnlyList<MaintenanceExperienceIssue>> PreviewExperienceIssuesAsync(
        CancellationToken cancellationToken)
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(config);
        var accounts = await LoadPlayerAccountsAsync(context, cancellationToken).ConfigureAwait(false);
        var expTable = GameContext.BuildExperienceTable(config.ExperienceFormula, config.MaximumLevel);
        return InspectExperienceIssues(accounts, expTable, config.MaximumLevel)
            .Select(x => x.Issue)
            .OrderBy(x => x.AccountLogin, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Applies the clamped experience repairs to the previewed characters and records an audit entry.</summary>
    /// <param name="previewed">The ids of the characters which the host saw in the preview; no other one is touched.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of characters fixed.</returns>
    [NotExposedToAgents("Character experience repair requires interactive dry-run confirmation in admin panel.")]
    public ValueTask<int> FixExperienceIssuesAsync(IReadOnlyCollection<Guid> previewed, CancellationToken cancellationToken) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "maintenance_fix_experience",
            new { action = "clamp_character_experience" },
            async _ =>
            {
                var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var expTable = GameContext.BuildExperienceTable(config.ExperienceFormula, config.MaximumLevel);
                var seen = previewed.ToHashSet();
                List<string> logins;
                using (var context = persistence.CreateNewPlayerContext(config))
                {
                    logins = InspectExperienceIssues(await LoadPlayerAccountsAsync(context, cancellationToken).ConfigureAwait(false), expTable, config.MaximumLevel)
                        .Where(match => seen.Contains(match.Issue.CharacterId))
                        .Select(match => match.Issue.AccountLogin)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }

                var corrected = 0;
                foreach (var login in logins)
                {
                    // Read again while nobody can sign in: the player may have played since the search.
                    await this.WhileOfflineAsync(login, CorrectAsync).ConfigureAwait(false);

                    async ValueTask CorrectAsync()
                    {
                        using var context = persistence.CreateNewPlayerContext(config);
                        if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is not { } account)
                        {
                            return;
                        }

                        var matches = InspectExperienceIssues([account], expTable, config.MaximumLevel).Where(match => seen.Contains(match.Issue.CharacterId)).ToList();
                        foreach (var match in matches)
                        {
                            match.Character.Experience = match.Issue.FixedExperience;
                        }

                        if (matches.Count > 0 && await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                        {
                            corrected += matches.Count;
                        }
                    }
                }

                return corrected;
            },
            cancellationToken);

    /// <summary>Loads the player accounts with their characters and items, so that changes to them are saved.</summary>
    private static async ValueTask<List<Account>> LoadPlayerAccountsAsync(IPlayerContext context, CancellationToken cancellationToken)
        => await LoadFullyAsync(
            context,
            (await ListAccountsAsync(context, cancellationToken).ConfigureAwait(false)).Where(a => !a.IsBot && !a.IsTemplate),
            cancellationToken).ConfigureAwait(false);

    private static async ValueTask<List<Account>> LoadFullyAsync(IPlayerContext context, IEnumerable<Account> listed, CancellationToken cancellationToken)
    {
        var result = new List<Account>();
        foreach (var entry in listed)
        {
            if (await TryLoadAsync(context, entry.LoginName, cancellationToken).ConfigureAwait(false) is { } account)
            {
                result.Add(account);
            }
        }

        return result;
    }

    /// <summary>
    /// Loads an account with its characters and items. Two accounts whose names differ only in upper and lower case
    /// can't be told apart, so both are left alone.
    /// </summary>
    private static async ValueTask<Account?> TryLoadAsync(IPlayerContext context, string loginName, CancellationToken cancellationToken)
    {
        try
        {
            return await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException)
        {
            return null;
        }
    }

    /// <summary>Whether nothing would be lost with the account. A player with a character in any season always loses something.</summary>
    private static async ValueTask<bool> OwnsNothingAsync(
        IPlayerContext context,
        Account account,
        IReadOnlyDictionary<string, SeasonAccountContent> elsewhere,
        bool emptyOnly,
        CancellationToken cancellationToken)
    {
        var other = elsewhere.GetValueOrDefault(account.LoginName);
        return account.Characters.Count == 0
            && other.Characters == 0
            && !other.HasOtherValuables
            && (!emptyOnly || ((account.Vault?.Items.Count ?? 0) == 0 && other.VaultItems == 0))
            && !await AccountValuables.HasAnyAsync(context, account, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the clean-up never touches the account: bots, templates, the staff, and those the host banned himself.</summary>
    private static bool IsProtected(Account account)
        => account.IsBot || account.IsTemplate
            || account.State is AccountState.GameMaster or AccountState.GameMasterInvisible or AccountState.Banned or AccountState.TemporarilyBanned;

    /// <summary>Lists all accounts, read-only and without their characters and items.</summary>
    private static async ValueTask<List<Account>> ListAccountsAsync(IPlayerContext context, CancellationToken cancellationToken)
    {
        var result = new List<Account>();
        var skip = 0;
        const int batchSize = 500;
        while (true)
        {
            var page = (await context.GetAccountsOrderedByLoginNameAsync(skip, batchSize, cancellationToken).ConfigureAwait(false)).ToList();
            if (page.Count == 0)
            {
                break;
            }

            result.AddRange(page);
            if (page.Count < batchSize)
            {
                break;
            }

            skip += page.Count;
        }

        return result;
    }

    private static IEnumerable<(Character Character, MaintenanceExperienceIssue Issue)> InspectExperienceIssues(
        IReadOnlyList<Account> accounts,
        long[] expTable,
        short maximumLevel)
    {
        foreach (var acc in accounts)
        {
            if (acc.IsBot || acc.IsTemplate)
            {
                continue;
            }

            foreach (var ch in acc.Characters)
            {
                var rawLevel = (int)(ch.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.Level.Id)?.Value ?? 1f);
                if (rawLevel > maximumLevel)
                {
                    // The host lowered the level limit later; this experience was earned and must stay.
                    continue;
                }

                var level = Math.Max(1, rawLevel);
                var minExp = level < expTable.Length ? expTable[level] : 0;
                var maxExp = level < maximumLevel && level + 1 < expTable.Length
                    ? Math.Max(minExp, expTable[level + 1] - 1)
                    : minExp;

                if (ch.Experience < minExp)
                {
                    yield return (
                        ch,
                        new MaintenanceExperienceIssue(
                            (ch as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                            acc.LoginName,
                            ch.Name,
                            level,
                            ch.Experience,
                            minExp,
                            "Below level floor"));
                }
                else if (ch.Experience > maxExp && level < maximumLevel)
                {
                    yield return (
                        ch,
                        new MaintenanceExperienceIssue(
                            (ch as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                            acc.LoginName,
                            ch.Name,
                            level,
                            ch.Experience,
                            maxExp,
                            "Exceeds level cap"));
                }
            }
        }
    }

    /// <summary>
    /// Finds the accounts nobody signed in to for some time. The list of accounts comes without characters and items, so
    /// each account must still be loaded and judged.
    /// </summary>
    private async ValueTask<InactiveLogins> ListInactiveLoginsAsync(
        GameConfiguration config,
        IReadOnlyDictionary<string, SeasonAccountContent> elsewhere,
        int minInactiveDays,
        CancellationToken cancellationToken)
    {
        using var context = this.SharedPersistence.CreateNewPlayerContext(config);
        var listed = await ListAccountsAsync(context, cancellationToken).ConfigureAwait(false);
        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(minInactiveDays, 1, 36500));
        var lastLogins = AccountDeletionStore.LoadLastLogins();
        var marked = AccountDeletionStore.LoadAll().Select(r => r.LoginName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var open = listed.Where(a => !IsProtected(a) && !marked.Contains(a.LoginName)).ToList();
        var inactive = open.Where(a => (lastLogins.TryGetValue(a.LoginName, out var lastLogin) ? lastLogin : a.RegistrationDate) <= cutoff).ToList();
        return new InactiveLogins(
            inactive
                .Where(a => elsewhere.GetValueOrDefault(a.LoginName) is { Characters: 0, HasOtherValuables: false })
                .Select(a => a.LoginName)
                .ToList(),
            lastLogins,
            listed.Count,
            listed.Count - open.Count,
            open.Count - inactive.Count);
    }

    /// <summary>Finds the items with the same serial, without those which the host allowed.</summary>
    private async ValueTask<IReadOnlyList<DuplicateItemRow>> FindDuplicatesAsync(string? stateFile, CancellationToken cancellationToken)
    {
        if ((itemSerials ?? ItemSerials.Database) is not { } database)
        {
            throw new AdminOperationException(
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                    ? "Server này không có cơ sở dữ liệu nên không có vật phẩm nào để kiểm tra."
                    : "This server has no database, so there are no items to check.",
                AdminOperationErrorKind.InvalidInput);
        }

        var rows = await Task.Run(database.FindDuplicates, cancellationToken).ConfigureAwait(false);
        var allowed = DuplicateItemsStore.Open(stateFile).Read(DuplicateItemsEngine.AllowedSerials);
        return rows.Where(row => !allowed.Contains(row.Serial)).ToList();
    }

    /// <summary>
    /// Looks at the owners of the copies. Items of bots and templates stay as they are, and so do those of an account
    /// which can't be loaded.
    /// </summary>
    private async ValueTask<(HashSet<string> Untouched, HashSet<string> Banned)> JudgeOwnersAsync(GameConfiguration config, IEnumerable<DuplicateItemRow> rows, CancellationToken cancellationToken)
    {
        var untouched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bans = this.SharedPersistence.RowBackend is { } sharedRows ? new BanManagerService(sharedRows) : BanManagerService.SharedDefault;
        var banned = AccountDeletionStore.LoadAll().Select(note => note.LoginName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var login in rows.Select(row => row.AccountLogin).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var context = persistence.CreateNewPlayerContext(config);
            if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is not { IsBot: false, IsTemplate: false } account)
            {
                untouched.Add(login);
                continue;
            }

            // The shared account knows best whether the player is banned; the season has a copy of it at most. A ban of a
            // player who was online is only in the list of bans.
            using var sharedContext = this.SharedPersistence.CreateNewPlayerContext(config);
            var shared = await TryLoadAsync(sharedContext, login, cancellationToken).ConfigureAwait(false);
            if ((shared ?? account).State == AccountState.Banned
                || bans.FindLongestAccountBan(login, timeProvider.GetUtcNow().UtcDateTime) is { ExpiresAtUtc: null })
            {
                banned.Add(login);
            }
        }

        return (untouched, banned);
    }

    private async ValueTask<MaintenanceDuplicateRemoval> RemoveCopiesAsync(HashSet<Guid> chosen, string? stateFile, string actor, CancellationToken cancellationToken)
    {
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var groups = (await this.FindDuplicatesAsync(stateFile, cancellationToken).ConfigureAwait(false))
            .GroupBy(row => row.Serial)
            .Where(copies => copies.Any(row => chosen.Contains(row.ItemId)))
            .ToList();
        var (untouched, banned) = await this.JudgeOwnersAsync(config, groups.SelectMany(copies => copies), cancellationToken).ConfigureAwait(false);
        var removed = 0;
        var errors = new List<Exception>();
        foreach (var copies in groups)
        {
            var reservations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var login in copies.Select(row => row.AccountLogin).OfType<string>().Where(login => !untouched.Contains(login)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (await this.TryReserveAsync(login).ConfigureAwait(false) is { } reservation)
                    {
                        reservations.Add(login, reservation);
                    }
                }

                // Search again while nobody can sign in: a copy may be gone, or somewhere else, since the preview.
                var now = MaintenanceDuplicateItemOccurrence.Judge(
                    (await this.FindDuplicatesAsync(stateFile, cancellationToken).ConfigureAwait(false)).Where(row => row.Serial == copies.Key),
                    untouched,
                    banned);
                if (!now.Any(copy => copy.CanStay && !chosen.Contains(copy.ItemId) && reservations.ContainsKey(copy.AccountLogin)))
                {
                    continue;
                }

                foreach (var ofAccount in now
                    .Where(copy => copy.IsInAccount && chosen.Contains(copy.ItemId) && reservations.ContainsKey(copy.AccountLogin))
                    .GroupBy(copy => copy.AccountLogin, StringComparer.OrdinalIgnoreCase))
                {
                    // A reservation ends after some minutes. Without all of them the copy which stays isn't safe.
                    if (!await this.RenewAsync(reservations).ConfigureAwait(false))
                    {
                        break;
                    }

                    removed += await this.RemoveFromAccountAsync(config, ofAccount.Key, copies.Key, ofAccount.Select(copy => copy.ItemId).ToHashSet(), actor, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                // What was removed before must still be recorded below, or the copy which stays would remain frozen.
                errors.Add(ex);
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
            finally
            {
                foreach (var (login, reservation) in reservations)
                {
                    try
                    {
                        await this.ReleaseAsync(login, reservation).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        // It ends by itself after some minutes. The other accounts must still be released.
                        errors.Add(ex);
                    }
                }
            }
        }

        if (removed == 0 && errors.Count > 0)
        {
            ExceptionDispatchInfo.Throw(errors[0]);
        }

        if (removed > 0)
        {
            try
            {
                var left = (await this.FindDuplicatesAsync(stateFile, CancellationToken.None).ConfigureAwait(false)).Select(row => row.Serial).ToHashSet();
                var closed = groups.Select(copies => copies.Key).Where(serial => !left.Contains(serial)).ToHashSet();
                DuplicateItemsStore.Open(stateFile).Mutate(data =>
                    (DuplicateItemsEngine.CloseCleanedCases(data, closed, actor, "Copies removed with the maintenance tools", timeProvider.GetUtcNow().UtcDateTime), true));
            }
            catch (Exception ex)
            {
                // The items are gone already, which the host must learn.
                errors.Add(ex);
            }
        }

        return new MaintenanceDuplicateRemoval(removed, errors);
    }

    private async ValueTask<int> RemoveFromAccountAsync(GameConfiguration config, string login, Guid serial, HashSet<Guid> itemIds, string actor, CancellationToken cancellationToken)
    {
        using var context = persistence.CreateNewPlayerContext(config);
        if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return 0;
        }

        var storages = account.Characters
            .Select(character => (Character: (string?)character.Name, Storage: character.Inventory))
            .Append((null, account.Vault));
        var gone = new List<(string? Character, Item Item)>();
        foreach (var (character, storage) in storages)
        {
            foreach (var item in storage?.Items.Where(IsCopy).ToList() ?? [])
            {
                storage!.Items.Remove(item);
                await context.DeleteAsync(item).ConfigureAwait(false);
                gone.Add((character, item));
            }
        }

        if (gone.Count == 0 || !await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        foreach (var (character, item) in gone)
        {
            ItemTraceHelper.RecordMove(item, ItemMoveKinds.Delete, actor, null, account.LoginName, character, "Copy removed with the maintenance tools");
        }

        return gone.Count;

        bool IsCopy(Item item) => item is PersistenceIdentifiable { Id: var id } && itemIds.Contains(id) && item.Serial == serial;
    }

    /// <summary>Works on an account while nobody can sign in to it. Does nothing if the player is online.</summary>
    private async ValueTask WhileOfflineAsync(string login, Func<ValueTask> work)
    {
        if (await this.TryReserveAsync(login).ConfigureAwait(false) is not { } reservation)
        {
            return;
        }

        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            await this.ReleaseAsync(login, reservation).ConfigureAwait(false);
        }
    }

    /// <summary>Holds an account offline.</summary>
    /// <returns>The reservation, or <see langword="null"/> if the player is online.</returns>
    private async ValueTask<int?> TryReserveAsync(string login)
    {
        if (loginServer is null)
        {
            return 0;
        }

        var reservation = System.Security.Cryptography.RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        return !(await this.GetOnlineLoginsAsync().ConfigureAwait(false)).Contains(login)
            && await loginServer.TryReserveAccountAsync(login, reservation).ConfigureAwait(false)
                ? reservation
                : null;
    }

    /// <summary>Holds the accounts offline for longer.</summary>
    /// <returns><see langword="true"/>, if all of them are still held.</returns>
    private async ValueTask<bool> RenewAsync(IReadOnlyDictionary<string, int> reservations)
    {
        foreach (var (login, reservation) in reservations)
        {
            if (loginServer is not null && !await loginServer.TryReserveAccountAsync(login, reservation).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    private async ValueTask ReleaseAsync(string login, int reservation)
    {
        if (loginServer is not null)
        {
            await loginServer.ReleaseAccountReservationAsync(login, reservation).ConfigureAwait(false);
        }
    }

    private async ValueTask<HashSet<string>> GetOnlineLoginsAsync()
        => loginServer is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (await loginServer.GetSnapshotAsync().ConfigureAwait(false)).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    private async ValueTask SetStateAsync(IPlayerContext context, GameConfiguration config, Account account, AccountState state, CancellationToken cancellationToken)
    {
        account.State = state;
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The account could not be saved.");
        }

        await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
            persistence,
            this.SharedPersistence,
            config,
            account.LoginName,
            shadow => shadow.State = state,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes a mark back. The note goes last, so that the host can still restore the account when this fails.</summary>
    private async ValueTask UndoAsync(GameConfiguration config, AccountDeletionStore.DeletedAccountRecord note)
    {
        using var context = this.SharedPersistence.CreateNewPlayerContext(config);
        if (await TryLoadAsync(context, note.LoginName, CancellationToken.None).ConfigureAwait(false) is { } account
            && account.State != note.PreviousState)
        {
            await this.SetStateAsync(context, config, account, note.PreviousState, CancellationToken.None).ConfigureAwait(false);
        }

        AccountDeletionStore.Remove(note.LoginName);
    }

    private sealed record InactiveLogins(List<string> Logins, IReadOnlyDictionary<string, DateTime> LastLogins, int Checked, int Protected, int Active);
}
