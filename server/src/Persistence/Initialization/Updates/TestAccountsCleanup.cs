// <copyright file="TestAccountsCleanup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Removes default-password seeded test accounts from existing databases and strips GM rights from any seeded test
/// account whose password was changed so hosts can review it.
/// </summary>
public static class TestAccountsCleanup
{
    /// <summary>Exact login names of the 20 accounts seeded by test account initializers.</summary>
    public static readonly IReadOnlySet<string> SeededLoginNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "test0", "test1", "test2", "test3", "test4",
        "test5", "test6", "test7", "test8", "test9",
        "test300", "test400", "ancient", "socket",
        "quest1", "quest2", "quest3", "testgm", "testgm2", "testunlock",
    };

    /// <summary>Gets or sets an optional callback invoked inside the update step to persist audit entries.</summary>
    public static Func<IReadOnlyList<DeletedSeededAccount>, Task>? AuditWriterAsync { get; set; }

    /// <summary>Gets or sets optional host login names that must never be touched.</summary>
    public static IReadOnlySet<string>? HostLoginNames { get; set; }

    /// <summary>Gets or sets an optional <see cref="HostSettings"/> file override (used by tests).</summary>
    internal static string? HostSettingsPathOverride { get; set; }

    /// <summary>A deleted seeded test account and its character count.</summary>
    /// <param name="LoginName">The account login name.</param>
    /// <param name="CharacterCount">The number of characters removed with it.</param>
    public sealed record DeletedSeededAccount(string LoginName, int CharacterCount);

    /// <summary>Outcome of scanning existing accounts against <see cref="SeededLoginNames"/>.</summary>
    /// <param name="Deleted">Seeded accounts deleted because their password still matched their login name.</param>
    /// <param name="ChangedPasswordAccounts">Seeded accounts kept (with GM rights removed) because their password was changed.</param>
    public sealed record TestAccountsCleanupResult(
        IReadOnlyList<DeletedSeededAccount> Deleted,
        IReadOnlyList<string> ChangedPasswordAccounts);

    /// <summary>Runs the cleanup against <paramref name="context"/>.</summary>
    /// <param name="context">The persistence context.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="hostLoginNames">Optional host account login names to exclude.</param>
    /// <returns>Summary of deleted and flagged accounts.</returns>
    public static async Task<TestAccountsCleanupResult> CleanupAsync(
        IContext context,
        ILogger? logger = null,
        IReadOnlySet<string>? hostLoginNames = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var excludedHosts = hostLoginNames ?? HostLoginNames;
        var accounts = (await context.GetAsync<Account>().ConfigureAwait(false)).ToList();
        var deleted = new List<DeletedSeededAccount>();
        var changedPassword = new List<string>();

        foreach (var account in accounts)
        {
            var login = account.LoginName;
            if (string.IsNullOrWhiteSpace(login)
                || !SeededLoginNames.Contains(login)
                || (excludedHosts is not null && excludedHosts.Contains(login)))
            {
                continue;
            }

            if (SafeVerifyDefaultPassword(login, account.PasswordHash))
            {
                var charCount = account.Characters.Count;
                await DeleteAccountWithOwnedDataAsync(context, account).ConfigureAwait(false);
                var entry = new DeletedSeededAccount(login, charCount);
                deleted.Add(entry);
                logger?.LogWarning(
                    "K0 security update deleted seeded test account {LoginName} ({CharacterCount} characters).",
                    login,
                    charCount);
            }
            else
            {
                if (account.State is AccountState.GameMaster or AccountState.GameMasterInvisible or AccountState.Spectator)
                {
                    account.State = AccountState.Normal;
                }

                changedPassword.Add(login);
                logger?.LogWarning(
                    "Test account {LoginName} still exists, its password was changed, review it.",
                    login);
            }
        }

        return new TestAccountsCleanupResult(deleted, changedPassword);
    }

    private static async Task DeleteAccountWithOwnedDataAsync(IContext context, Account account)
    {
        foreach (var character in account.Characters.ToList())
        {
            if (character.Inventory is { } inventory)
            {
                await DeleteStorageAsync(context, inventory).ConfigureAwait(false);
            }

            await context.DeleteAsync(character).ConfigureAwait(false);
        }

        if (account.Vault is { } vault)
        {
            await DeleteStorageAsync(context, vault).ConfigureAwait(false);
        }

        await context.DeleteAsync(account).ConfigureAwait(false);
    }

    private static async Task DeleteStorageAsync(IContext context, ItemStorage storage)
    {
        foreach (var item in storage.Items.ToList())
        {
            await context.DeleteAsync(item).ConfigureAwait(false);
        }

        await context.DeleteAsync(storage).ConfigureAwait(false);
    }

    /// <summary>Persists changed-password seeded account names to <see cref="HostSettings"/> for AdminPanel notice.</summary>
    /// <param name="changedAccounts">The changed-password seeded account names.</param>
    /// <param name="settingsPath">Optional explicit settings path.</param>
    public static void PersistReviewNotices(IReadOnlyList<string> changedAccounts, string? settingsPath = null)
    {
        if (changedAccounts.Count == 0)
        {
            return;
        }

        var path = settingsPath ?? HostSettingsPathOverride ?? HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var settings = HostSettingsStore.TryLoad(path);
        if (settings is null)
        {
            if (System.IO.File.Exists(path))
            {
                throw new System.IO.InvalidDataException($"Existing host settings at {path} could not be read; refusing to overwrite.");
            }

            settings = new HostSettings();
        }
        var merged = new HashSet<string>(settings.TestAccountReviewAccounts, StringComparer.OrdinalIgnoreCase);
        foreach (var name in changedAccounts)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                merged.Add(name);
            }
        }

        settings.TestAccountReviewAccounts = merged.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        HostSettingsStore.Save(path, settings);
    }

    /// <summary>Writes audit entries via <see cref="AuditWriterAsync"/> within the same update step.</summary>
    /// <param name="entries">The deleted seeded accounts.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    public static Task WriteAuditEntriesAsync(IReadOnlyList<DeletedSeededAccount> entries)
    {
        if (entries.Count == 0 || AuditWriterAsync is not { } writer)
        {
            return Task.CompletedTask;
        }

        return writer(entries);
    }

    private static bool SafeVerifyDefaultPassword(string loginName, string? passwordHash)
    {
        if (string.IsNullOrEmpty(passwordHash))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(loginName, passwordHash);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
