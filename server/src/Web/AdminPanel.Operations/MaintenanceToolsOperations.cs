// <copyright file="MaintenanceToolsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.DuplicateItems;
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
    {
        await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var elsewhere = await OtherSeasonsReader.ReadAsync(persistence, cancellationToken).ConfigureAwait(false);
        var result = new List<MaintenanceAccountCandidate>();
        foreach (var login in await this.ListInactiveLoginsAsync(config, elsewhere, minInactiveDays, cancellationToken).ConfigureAwait(false))
        {
            using var context = this.SharedPersistence.CreateNewPlayerContext(config);
            if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is { } account
                && await OwnsNothingAsync(context, account, elsewhere, emptyOnly, cancellationToken).ConfigureAwait(false))
            {
                result.Add(new MaintenanceAccountCandidate(
                    (account as PersistenceIdentifiable)?.Id ?? Guid.Empty,
                    account.LoginName,
                    account.RegistrationDate,
                    0,
                    (account.Vault?.Items.Count ?? 0) + elsewhere.GetValueOrDefault(account.LoginName).VaultItems,
                    0));
            }
        }

        return result
            .OrderBy(c => c.RegistrationDateUtc)
            .ThenBy(c => c.LoginName, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
                    foreach (var login in (await this.ListInactiveLoginsAsync(config, elsewhere, minInactiveDays, cancellationToken).ConfigureAwait(false)).Where(seen.Contains))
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
        var allowed = DuplicateItemsStore.Open(stateFile).Read(DuplicateItemsEngine.AllowedSerials);
        return (await this.FindDuplicatesAsync(cancellationToken).ConfigureAwait(false))
            .Where(row => !allowed.Contains(row.Serial))
            .GroupBy(row => row.Serial)
            .SelectMany(copies =>
            {
                // The ids of the items rise with the time, so the first one is the oldest. A copy which the market, the
                // escrow or another vault page holds can't be removed here; then that one stays.
                var ordered = copies
                    .OrderBy(row => MaintenanceDuplicateItemOccurrence.IsInAccount(row.Place, row.AccountLogin))
                    .ToList();
                return ordered.Select((row, index) => new MaintenanceDuplicateItemOccurrence(
                    row.Serial,
                    row.ItemId,
                    row.AccountLogin ?? string.Empty,
                    row.CharacterName ?? string.Empty,
                    row.Place,
                    row.ItemName,
                    row.Level,
                    index > 0 && MaintenanceDuplicateItemOccurrence.IsInAccount(row.Place, row.AccountLogin)));
            })
            .ToList();
    }

    /// <summary>
    /// Removes the given copies, as long as another copy with the same serial stays. The items of a player who is
    /// online aren't touched.
    /// </summary>
    /// <param name="itemIds">The ids of the copies which the host chose.</param>
    /// <param name="stateFile">The state file of the duplicate check; a case with one copy left is closed there.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of removed copies.</returns>
    [NotExposedToAgents("Destructive duplicate item removal requires interactive dry-run confirmation in admin panel.")]
    public ValueTask<int> RemoveDuplicateItemsAsync(IReadOnlyCollection<Guid> itemIds, string? stateFile, CancellationToken cancellationToken) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "maintenance_remove_duplicate_items",
            new { itemIds },
            async actor =>
            {
                var chosen = itemIds.ToHashSet();
                var found = (await this.FindDuplicatesAsync(cancellationToken).ConfigureAwait(false)).ToLookup(row => row.Serial);
                if (found.Any(copies => copies.All(row => chosen.Contains(row.ItemId))))
                {
                    throw new AdminOperationException("One copy of each item must stay.", AdminOperationErrorKind.InvalidInput);
                }

                var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var removed = 0;
                var logins = found
                    .SelectMany(copies => copies)
                    .Where(row => chosen.Contains(row.ItemId) && MaintenanceDuplicateItemOccurrence.IsInAccount(row.Place, row.AccountLogin))
                    .Select(row => row.AccountLogin!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var login in logins)
                {
                    await this.WhileOfflineAsync(login, RemoveAsync).ConfigureAwait(false);

                    async ValueTask RemoveAsync()
                    {
                        // Search again while nobody can sign in: the copy which stays may be gone since the preview.
                        var serials = (await this.FindDuplicatesAsync(cancellationToken).ConfigureAwait(false))
                            .GroupBy(row => row.Serial)
                            .Where(copies => copies.Any(row => !chosen.Contains(row.ItemId)))
                            .SelectMany(copies => copies)
                            .Where(row => chosen.Contains(row.ItemId))
                            .ToDictionary(row => row.ItemId, row => row.Serial);
                        using var context = persistence.CreateNewPlayerContext(config);
                        if (await TryLoadAsync(context, login, cancellationToken).ConfigureAwait(false) is not { } account)
                        {
                            return;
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
                            return;
                        }

                        removed += gone.Count;
                        foreach (var (character, item) in gone)
                        {
                            ItemTraceHelper.RecordMove(item, ItemMoveKinds.Delete, actor.Name, null, account.LoginName, character, "Copy removed with the maintenance tools");
                        }

                        bool IsCopy(Item item) => item is PersistenceIdentifiable { Id: var id } && serials.TryGetValue(id, out var serial) && item.Serial == serial;
                    }
                }

                if (removed > 0)
                {
                    var left = (await this.FindDuplicatesAsync(cancellationToken).ConfigureAwait(false)).Select(row => row.Serial).ToHashSet();
                    var closed = found.SelectMany(copies => copies)
                        .Where(row => chosen.Contains(row.ItemId) && !left.Contains(row.Serial))
                        .Select(row => row.Serial)
                        .ToHashSet();
                    DuplicateItemsStore.Open(stateFile).Mutate(data =>
                        (DuplicateItemsEngine.CloseCleanedCases(data, closed, actor.Name, "Copies removed with the maintenance tools", timeProvider.GetUtcNow().UtcDateTime), true));
                }

                return removed;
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

    /// <summary>Applies the clamped experience repairs to affected characters and records an audit entry.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of characters fixed.</returns>
    [NotExposedToAgents("Character experience repair requires interactive dry-run confirmation in admin panel.")]
    public ValueTask<int> FixExperienceIssuesAsync(CancellationToken cancellationToken) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "maintenance_fix_experience",
            new { action = "clamp_character_experience" },
            async _ =>
            {
                var config = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var expTable = GameContext.BuildExperienceTable(config.ExperienceFormula, config.MaximumLevel);
                List<string> logins;
                using (var context = persistence.CreateNewPlayerContext(config))
                {
                    logins = InspectExperienceIssues(await LoadPlayerAccountsAsync(context, cancellationToken).ConfigureAwait(false), expTable, config.MaximumLevel)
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

                        var matches = InspectExperienceIssues([account], expTable, config.MaximumLevel).ToList();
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
    private async ValueTask<List<string>> ListInactiveLoginsAsync(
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
        return listed
            .Where(a => !IsProtected(a)
                && !marked.Contains(a.LoginName)
                && (lastLogins.TryGetValue(a.LoginName, out var lastLogin) ? lastLogin : a.RegistrationDate) <= cutoff
                && elsewhere.GetValueOrDefault(a.LoginName) is { Characters: 0, HasOtherValuables: false })
            .Select(a => a.LoginName)
            .ToList();
    }

    private Task<IReadOnlyList<DuplicateItemRow>> FindDuplicatesAsync(CancellationToken cancellationToken)
    {
        if ((itemSerials ?? ItemSerials.Database) is not { } database)
        {
            throw new AdminOperationException("This server has no database, so there are no items to check.", AdminOperationErrorKind.InvalidInput);
        }

        return Task.Run(database.FindDuplicates, cancellationToken);
    }

    /// <summary>Works on an account while nobody can sign in to it. Does nothing if the player is online.</summary>
    private async ValueTask WhileOfflineAsync(string login, Func<ValueTask> work)
    {
        if (loginServer is null)
        {
            await work().ConfigureAwait(false);
            return;
        }

        var reservation = System.Security.Cryptography.RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        if ((await this.GetOnlineLoginsAsync().ConfigureAwait(false)).Contains(login)
            || !await loginServer.TryReserveAccountAsync(login, reservation).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await work().ConfigureAwait(false);
        }
        finally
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
}
