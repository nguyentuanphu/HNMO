// <copyright file="EntityDataContext.Coins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Data;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

/// <content>
/// The coins of an account in the shared database. Several programs change them there at the same time, so a save must add
/// what changed here to the balance stored now, and never write the balance this context once read: otherwise it takes back
/// what the other seasons earned and spent since.
/// </content>
public partial class EntityDataContext
{
    private static readonly string[] CoinProperties = [nameof(Account.WCoinC), nameof(Account.WCoinP), nameof(Account.GoblinPoints)];

    // What the save which runs now did to the coins in memory; nothing after a save which is over.
    private readonly List<CoinChange> _savedCoins = [];

    // The transaction of the save which runs now, and an earlier one whose commit got no answer, with its coins.
    private long _coinTransaction;
    private (long Transaction, CoinChange[] Coins)? _unansweredCoins;

    /// <summary>
    /// Gets whether this context writes the accounts of the shared database: Season 6.3 without a database of its own, the
    /// Shared Host, and the contexts which the other seasons open there. The coins in a season's own database are only a copy,
    /// written by that season alone.
    /// </summary>
    private bool WritesSharedCoins
        => this.ConnectionStringOverride is { Length: > 0 } connectionString
            ? SharedAccountStore.Current is not PostgresSharedAccountStore store || store.IsDatabaseOf(connectionString)
            : (DatabaseConnectionLimits.IsSharedHostProgram || !HnmoSeasonInstance.UsesSeparateSharedDatabase())
                && SharedAccountStore.Current is not ISharedPersistenceContextProvider { IsSeparateDatabase: true };

    /// <inheritdoc />
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        this._savedCoins.Clear();
        if (!this.WritesSharedCoins || !this.Database.IsNpgsql() || (this._unansweredCoins is null && this.FindChangedCoins().Count == 0))
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        if (this.Database.CurrentTransaction is not null)
        {
            // The caller commits, and tells with CoinsNotSaved if that didn't work.
            await this.AddToStoredCoinsAsync(cancellationToken).ConfigureAwait(false);
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        var isCommitting = false;
        try
        {
            await using var transaction = await this.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await this.AddToStoredCoinsAsync(cancellationToken).ConfigureAwait(false);
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken).ConfigureAwait(false);
            isCommitting = true;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            this.CoinsSaved();
            if (acceptAllChangesOnSuccess)
            {
                this.ChangeTracker.AcceptAllChanges();
            }

            return result;
        }
        catch (Exception exception)
        {
            this.CoinsNotSaved(isCommitting ? exception : null);
            throw;
        }
    }

    /// <summary>
    /// Puts the coins in memory back to how they were before a save whose transaction wasn't committed: a caller which takes
    /// its purchase back then writes the balance it saw before, and the next save finds the right difference.
    /// </summary>
    /// <param name="commitError">What went wrong while committing, or <c>null</c> if it didn't come that far. Without an answer of PostgreSQL the commit may have worked: the next save asks.</param>
    internal void CoinsNotSaved(Exception? commitError)
    {
        if (this._savedCoins.Count == 0)
        {
            return;
        }

        foreach (var change in this._savedCoins)
        {
            SetCoins(change.Property, change.Before + ((long)(int)change.Property.CurrentValue! - change.Stored), change.Before);
        }

        if (commitError is not null and not PostgresException)
        {
            this._unansweredCoins = (this._coinTransaction, [.. this._savedCoins]);
        }

        this._savedCoins.Clear();
    }

    /// <summary>The transaction with the coins was committed.</summary>
    internal void CoinsSaved() => this._savedCoins.Clear();

    /// <summary>
    /// The save whose commit got no answer went through, and its changes were accepted: the balance it wrote is the one to
    /// compare with from now on, so a later save doesn't ask again and doesn't add something which was read from the database.
    /// </summary>
    internal void UnansweredCoinsWereSaved()
    {
        if (this._unansweredCoins is not { } unanswered)
        {
            return;
        }

        foreach (var change in unanswered.Coins)
        {
            SetCoins(change.Property, (int)change.Property.CurrentValue!, change.Written);
        }

        this._unansweredCoins = null;
    }

    // Below zero is possible for a moment: the balance here, without what another season added.
    private static void SetCoins(PropertyEntry property, long current, int original)
    {
        property.CurrentValue = (int)Math.Clamp(current, int.MinValue, int.MaxValue);
        property.OriginalValue = original;
        property.IsModified = (int)property.CurrentValue != original;
    }

    private static bool HasChangedCoins(EntityEntry<Account> entry)
        => entry.State == EntityState.Modified && CoinProperties.Any(name => entry.Property(name).IsModified);

    // In the order of the ids, so that two saves can't wait for each other. With a grant, the coins may be as before because
    // something was bought with it in the same save.
    private IReadOnlyList<EntityEntry<Account>> FindChangedCoins()
    {
        var accounts = this.ChangeTracker.Entries<Account>().ToList();
        var granted = this.ChangeTracker.Entries<CashShopCoinGrant>().Where(IsAppliedBySave).Select(entry => entry.Entity.AccountId).ToHashSet();
        return accounts
            .Where(entry => HasChangedCoins(entry) || (granted.Contains(entry.Entity.Id) && entry.State is EntityState.Unchanged or EntityState.Modified))
            .OrderBy(entry => entry.Entity.Id)
            .ToList();
    }

    private static bool IsAppliedBySave(EntityEntry<CashShopCoinGrant> entry)
        => entry.State == EntityState.Modified && entry.Property(grant => grant.AppliedAt) is { OriginalValue: null, CurrentValue: not null };

    /// <summary>
    /// Takes the coins of grants out again which another season has applied since they were read here. The account is locked,
    /// and the seasons apply grants only while they have it locked.
    /// </summary>
    private async Task ForgetGrantsAppliedElsewhereAsync(EntityEntry<Account> account, CancellationToken cancellationToken)
    {
        var grants = this.ChangeTracker.Entries<CashShopCoinGrant>().Where(entry => entry.Entity.AccountId == account.Entity.Id && IsAppliedBySave(entry)).ToDictionary(entry => entry.Entity.Id);
        if (grants.Count == 0)
        {
            return;
        }

        var applied = new List<(EntityEntry<CashShopCoinGrant> Grant, DateTime At)>();
        await using (var command = this.CreateCoinCommand("""SELECT "Id", "AppliedAt" FROM data."CashShopCoinGrant" WHERE "Id" = ANY(@ids) AND "AppliedAt" IS NOT NULL"""))
        {
            command.Parameters.Add(new NpgsqlParameter("ids", grants.Keys.ToArray()));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add((grants[reader.GetGuid(0)], reader.GetDateTime(1)));
            }
        }

        foreach (var (grant, at) in applied)
        {
            var coins = account.Property(grant.Entity.CoinType switch
            {
                CashShopCoinType.WCoinC => nameof(Account.WCoinC),
                CashShopCoinType.WCoinP => nameof(Account.WCoinP),
                _ => nameof(Account.GoblinPoints),
            });
            var (current, before) = ((int)coins.CurrentValue!, (int)coins.OriginalValue!);

            // A grant which takes coins stops at zero, so it may have taken less than its amount here.
            var amount = Math.Max(grant.Entity.Amount, Math.Min(0, current - before));
            SetCoins(coins, (long)current - amount, before);
            var appliedAt = grant.Property(g => g.AppliedAt);
            appliedAt.CurrentValue = at;
            appliedAt.OriginalValue = at;
            appliedAt.IsModified = false;
        }
    }

    /// <summary>Locks the accounts until the end of the transaction and adds the changes to the balances stored now.</summary>
    private async Task AddToStoredCoinsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await this.SettleUnansweredCoinsAsync(cancellationToken).ConfigureAwait(false);
            foreach (var account in this.FindChangedCoins())
            {
                // Not FOR UPDATE: two players who give each other something at once would then wait for each other, as the gift
                // refers to the account of the receiver.
                await using var command = this.CreateCoinCommand("""SELECT "WCoinC", "WCoinP", "GoblinPoints", txid_current() FROM data."Account" WHERE "Id" = @id FOR NO KEY UPDATE""");
                command.Parameters.Add(new NpgsqlParameter("id", account.Entity.Id));
                int[] stored;
                await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        continue; // deleted meanwhile: the save itself finds that out
                    }

                    stored = [reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)];
                    this._coinTransaction = reader.GetInt64(3);
                }

                await this.ForgetGrantsAppliedElsewhereAsync(account, cancellationToken).ConfigureAwait(false);
                var changes = CoinProperties.Select((name, i) => (Property: account.Property(name), Stored: stored[i]))
                    .Select(c => (c.Property, c.Stored, Before: (int)c.Property.OriginalValue!, Change: (long)(int)c.Property.CurrentValue! - (int)c.Property.OriginalValue!))
                    .ToList();
                if (changes.Any(c => c.Change != 0 && c.Stored + c.Change is < 0 or > int.MaxValue))
                {
                    // Another season spent them meanwhile. Nothing of this save is written, like in a season with its own database.
                    throw new DbUpdateConcurrencyException("The account doesn't have the coins any more which this save takes.");
                }

                foreach (var (property, now, before, _) in changes)
                {
                    // Read again: the game may have changed them since. That is written, too, as the row is locked.
                    var written = (int)property.CurrentValue!;
                    this._savedCoins.Add(new CoinChange(property, before, now, written));
                    SetCoins(property, now + ((long)written - before), now);
                }
            }
        }
        catch (NpgsqlException exception)
        {
            throw new DbUpdateException("The coins of the account couldn't be read for the save.", exception);
        }
    }

    /// <summary>After a commit without an answer: what it wrote isn't added again, when it did work.</summary>
    private async Task SettleUnansweredCoinsAsync(CancellationToken cancellationToken)
    {
        if (this._unansweredCoins is not { } unanswered)
        {
            return;
        }

        await using var command = this.CreateCoinCommand("SELECT txid_status(@transaction)");
        command.Parameters.Add(new NpgsqlParameter("transaction", unanswered.Transaction));
        switch (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string)
        {
            case "committed":
                foreach (var change in unanswered.Coins)
                {
                    SetCoins(change.Property, (int)change.Property.CurrentValue!, change.Written);
                }

                break;
            case "aborted":
                break;
            default:
                throw new DbUpdateException("It isn't known yet whether the last save of the coins worked.");
        }

        this._unansweredCoins = null;
    }

    private NpgsqlCommand CreateCoinCommand(string sql)
        => new(sql, (NpgsqlConnection)this.Database.GetDbConnection(), (NpgsqlTransaction?)this.Database.CurrentTransaction?.GetDbTransaction());

    /// <summary>One kind of coins of an account in a save.</summary>
    /// <param name="Property">The property.</param>
    /// <param name="Before">The balance this context read or saved last.</param>
    /// <param name="Stored">The balance in the database at the save.</param>
    /// <param name="Written">The balance as this save wrote it, without what other programs changed.</param>
    private sealed record CoinChange(PropertyEntry Property, int Before, int Stored, int Written);
}
