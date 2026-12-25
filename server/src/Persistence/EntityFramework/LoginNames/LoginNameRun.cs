// <copyright file="LoginNameRun.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.LoginNames;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.LoginNames;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Carries out the changes of login names which wait (<see cref="LoginRenameRequests"/>), before any season opens. All
/// databases and files of the save folder are changed; a change which was interrupted goes on, and one which fails is
/// taken back. Every step can run twice.
/// </summary>
/// <param name="connectionString">The connection string of the shared database.</param>
/// <param name="saveDirectory">The save folder.</param>
/// <param name="settingsFile">The host settings.</param>
/// <param name="logger">The logger.</param>
public sealed class LoginNameRun(string connectionString, string saveDirectory, string settingsFile, ILogger logger) : ILoginNameCheck
{
    /// <summary>The argument of the server program which starts it as its only task.</summary>
    public const string Argument = "--rename-login-names";

    /// <summary>The argument with the name of the backup which was made before.</summary>
    public const string BackupArgument = "--backup=";

    /// <summary>The longest name which the database keeps.</summary>
    private const int LongestName = 10;

    private static readonly LoginNameState[] OpenPayments =
    [
        new("itemMarket", new LoginNamePlace("PendingPurchases[].BuyerLogin"), new LoginNamePlace("PendingPurchases[].Listing.SellerLogin")),
        new("jewelBank", new LoginNamePlace("PendingWithdrawals[].LoginName")),
        new("playerStore.pendingSale", new LoginNamePlace("buyerLogin"), new LoginNamePlace("sellerLogin")),
    ];

    private readonly LoginNameFiles _files = new(saveDirectory, settingsFile);

    /// <summary>Gets or sets what is called before each step, for tests which stop there.</summary>
    internal Action<string>? BeforeStep { get; set; }

    /// <summary>Carries out everything that is open.</summary>
    /// <param name="backup">The name of the backup, or <c>null</c> when there is none; then nothing new is started.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the seasons may open: every account has one name everywhere.</returns>
    public async Task<bool> RunAsync(string? backup, CancellationToken cancellationToken)
    {
        IReadOnlyList<LoginRenameRequest> requests;
        try
        {
            requests = LoginRenameRequests.Read(saveDirectory);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The list of changed login names can't be read: {File}.", Path.Combine(saveDirectory, LoginRenameRequests.FileName));
            return false;
        }

        // What was interrupted comes first: a waiting one may ask for a name which it frees or takes.
        foreach (var request in requests.Where(static r => r.IsOpen).OrderBy(static r => r.State == LoginRenameState.Waiting ? 1 : 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await this.CarryOutAsync(request, backup, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public Task<(string Reason, string? Detail)?> CheckAsync(string oldName, string newName, CancellationToken cancellationToken)
        => this.FindObstacleAsync(oldName, newName, isStart: false, cancellationToken);

    private static bool HasOpenVipPayment(JsonNode json, string loginName)
    {
        bool IsOpen(string intents, string path, params string[] ended)
            => PropertyOf(json, intents) is JsonObject all
                && all.Any(i => path.Split('.').Aggregate(i.Value, PropertyOf)?.ToString().Equals(loginName, StringComparison.OrdinalIgnoreCase) is true
                    && !ended.Any(e => PropertyOf(json, e) switch
                    {
                        JsonObject keys => keys.ContainsKey(i.Key),
                        JsonArray ids => ids.Any(id => id?.ToString() == i.Key),
                        _ => false,
                    }));

        return IsOpen("walletIntents", "plan.loginName", "payments", "walletRefusals") || IsOpen("removalIntents", "loginName", "removedOperations");
    }

    private static JsonNode? PropertyOf(JsonNode? json, string name)
        => (json as JsonObject)?.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    private async Task<bool> CarryOutAsync(LoginRenameRequest request, string? backup, CancellationToken cancellationToken)
    {
        try
        {
            if (request.State == LoginRenameState.Waiting)
            {
                var found = backup is null ? (LoginRenameReason.NoBackup, null) : await this.FindObstacleAsync(request.OldName, request.NewName, isStart: true, cancellationToken).ConfigureAwait(false);
                if (found is { } obstacle)
                {
                    logger.LogWarning("The login name {Old} stays: {Reason} {Detail}", request.OldName, obstacle.Reason, obstacle.Detail);
                    this.Note(request with { State = LoginRenameState.Refused, EndedUtc = DateTime.UtcNow, Reason = obstacle.Reason, Detail = obstacle.Detail });
                    return true;
                }

                request = request with { State = LoginRenameState.Running, Backup = backup };
                this.Note(request);
            }

            if (request.State == LoginRenameState.Running)
            {
                try
                {
                    await this.ChangeAsync(request, isWayBack: false, cancellationToken).ConfigureAwait(false);
                    this.Note(request with { State = LoginRenameState.Done, EndedUtc = DateTime.UtcNow });
                    logger.LogInformation("The login name {Old} is {New} now, everywhere.", request.OldName, request.NewName);
                    return true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The login name {Old} couldn't be changed to {New}. Everything gets the old name again.", request.OldName, request.NewName);
                    request = request with { State = LoginRenameState.Undoing, Detail = ex.Message };
                    this.Note(request);
                }
            }

            await this.ChangeAsync(request, isWayBack: true, cancellationToken).ConfigureAwait(false);
            this.Note(request with { State = LoginRenameState.Refused, EndedUtc = DateTime.UtcNow, Reason = LoginRenameReason.Failed });
            logger.LogWarning("The account has its old login name {Old} again, everywhere.", request.OldName);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The change of the login name {Old} to {New} is neither done nor taken back. The next start goes on with it.", request.OldName, request.NewName);
            return false;
        }
    }

    private void Note(LoginRenameRequest request)
    {
        this.BeforeStep?.Invoke($"note {request.State}");
        LoginRenameRequests.Update(saveDirectory, request);
    }

    private async Task<(string Reason, string? Detail)?> FindObstacleAsync(string oldName, string newName, bool isStart, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName.Length > LongestName || newName != newName.Trim())
        {
            return (LoginRenameReason.NameInvalid, newName);
        }

        var where = string.Empty;
        try
        {
            var change = new LoginNameChange(oldName, newName);
            var databases = await this.FindDatabasesAsync(cancellationToken).ConfigureAwait(false);
            var isThere = false;
            foreach (var name in databases)
            {
                where = name;
                await using var connection = await this.OpenAsync(name, cancellationToken).ConfigureAwait(false);
                var database = new LoginNameDatabase(connection);
                if (await FindObstacleInAsync(database, change, databases, isStart, cancellationToken).ConfigureAwait(false) is { } obstacle)
                {
                    return (obstacle.Reason, $"{name}: {obstacle.Detail}".TrimEnd(' ', ':'));
                }

                isThere |= (await database.FindAccountsAsync(oldName, cancellationToken).ConfigureAwait(false)).Count > 0;
            }

            if (!isThere)
            {
                return (LoginRenameReason.NotFound, null);
            }

            where = "save";
            (string Reason, string? Detail)? inFiles = null;
            _ = this._files.Visit(
                (json, state) =>
                {
                    inFiles ??= FindObstacleIn(change, state, string.Empty, json, isStart);
                    return false;
                },
                write: false);
            return inFiles ?? (isStart && this._files.HasOpenPaymentReport(oldName) ? (LoginRenameReason.PaymentOpen, "topup-reports") : null);
        }
        catch (Exception ex) when (ex is NpgsqlException or IOException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            return (LoginRenameReason.CannotRead, $"{where}: {ex.Message}");
        }
    }

    private static async Task<(string Reason, string? Detail)?> FindObstacleInAsync(LoginNameDatabase database, LoginNameChange change, string[] databases, bool isStart, CancellationToken cancellationToken)
    {
        var accounts = await database.FindAccountsAsync(change.OldName, cancellationToken).ConfigureAwait(false);
        if (accounts.Count > 1)
        {
            return (LoginRenameReason.TwoSpellings, string.Join(", ", accounts.Select(static a => a.LoginName)));
        }

        if (accounts.Any(static a => !a.IsPlayer) || await database.IsBotSettingAsync(change.OldName, cancellationToken).ConfigureAwait(false))
        {
            return (LoginRenameReason.NotAPlayer, null);
        }

        if ((await database.FindAccountsAsync(change.NewName, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return (LoginRenameReason.NameTaken, null);
        }

        if (isStart && await database.CountOpenTransfersAsync(databases, cancellationToken).ConfigureAwait(false) is > 0 and var open)
        {
            return (LoginRenameReason.PaymentOpen, $"pg_prepared_xacts {open}");
        }

        if (await database.HasArenaAccountAsync(change.NewName, cancellationToken).ConfigureAwait(false))
        {
            return (LoginRenameReason.NameUsedBefore, "HnmoArenaAccount");
        }

        var back = change.Reverse();
        if ((await database.ReadReferencesAsync(change, cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => back.RenameReference(r) is not null) is { } reference)
        {
            return (LoginRenameReason.NameUsedBefore, reference);
        }

        foreach (var (state, key, json) in await database.ReadStatesAsync(change, cancellationToken).ConfigureAwait(false))
        {
            if (FindObstacleIn(change, state, key, json, isStart) is { } obstacle)
            {
                return obstacle;
            }
        }

        return null;
    }

    private static (string Reason, string? Detail)? FindObstacleIn(LoginNameChange change, LoginNameState state, string key, JsonNode? json, bool isStart)
    {
        var back = change.Reverse();
        if (state.Key == "accounts.softDelete" && back.HasNewName(key, state))
        {
            return (LoginRenameReason.NotAPlayer, state.Key);
        }

        if (change.HasNewName(key, state) || change.FindNewName(json, state).Count > 0)
        {
            return (LoginRenameReason.NameUsedBefore, state.Key);
        }

        var isOpen = isStart && json is not null
            && (state.Key == "vip" ? HasOpenVipPayment(json, change.OldName)
                : OpenPayments.FirstOrDefault(o => o.Key == state.Key) is { } payment && back.FindNewName(json, payment).Count > 0);
        return isOpen ? (LoginRenameReason.PaymentOpen, state.Key) : null;
    }

    private async Task ChangeAsync(LoginRenameRequest request, bool isWayBack, CancellationToken cancellationToken)
    {
        var databases = await this.FindDatabasesAsync(cancellationToken).ConfigureAwait(false);
        var isCharacter = false;
        var forward = new LoginNameChange(request.OldName, request.NewName);
        var backward = forward.Reverse();

        // The references first, from everywhere: the proof that goods were given is in another database than the coins, or
        // in another file, and a run which was interrupted has already changed a part of them.
        void Collect(JsonNode? json, LoginNameState state)
        {
            _ = forward.Rename(json?.DeepClone(), state);
            _ = backward.Rename(json?.DeepClone(), state);
        }

        foreach (var name in databases)
        {
            await using var connection = await this.OpenAsync(name, cancellationToken).ConfigureAwait(false);
            var database = new LoginNameDatabase(connection);
            isCharacter |= await database.HasCharacterAsync(request.OldName, cancellationToken).ConfigureAwait(false);
            foreach (var reference in await database.ReadReferencesAsync(forward, cancellationToken).ConfigureAwait(false))
            {
                _ = forward.RenameReference(reference);
                _ = backward.RenameReference(reference);
            }

            foreach (var (state, _, json) in await database.ReadStatesAsync(forward, cancellationToken).ConfigureAwait(false))
            {
                Collect(json, state);
            }
        }

        _ = this._files.Visit(
            (json, state) =>
            {
                Collect(json, state);
                return false;
            },
            write: false);
        var (ahead, behind) = isWayBack ? (backward, forward) : (forward, backward);
        var references = new Dictionary<string, string>(ahead.ChangedReferences, StringComparer.Ordinal);
        foreach (var (renamed, old) in behind.ChangedReferences)
        {
            references[old] = renamed;
        }

        var change = new LoginNameChange(request.OldName, request.NewName) { IsNameOfCharacter = isCharacter };
        change = isWayBack ? change.Reverse() : change;
        if (isWayBack)
        {
            await this.InTransactionAsync(databases[0], "release", d => d.ReleaseAsync(request.OldName, request.NewName, cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        foreach (var name in databases)
        {
            await this.InTransactionAsync(name, name, d => d.RenameAsync(change, references, cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        foreach (var file in this._files.Visit((json, state) => change.Rename(json, state), write: true, f => this.BeforeStep?.Invoke($"file {f}")))
        {
            logger.LogInformation("Login name changed in {File}.", file);
        }

        if (!isWayBack)
        {
            await this.InTransactionAsync(databases[0], "reserve", d => d.ReserveAsync(request.OldName, request.NewName, DateTime.UtcNow, cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        foreach (var kept in change.Kept)
        {
            logger.LogWarning("One place stays with the old login name, because the new one is there already: {Place}.", kept);
        }
    }

    private async Task InTransactionAsync(string databaseName, string step, Func<LoginNameDatabase, Task> work, CancellationToken cancellationToken)
    {
        await using var connection = await this.OpenAsync(databaseName, cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await work(new LoginNameDatabase(connection)).ConfigureAwait(false);
        this.BeforeStep?.Invoke($"commit {step}");
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Finds the databases which are there, whether their season is on or off; the shared one comes first.</summary>
    private async Task<string[]> FindDatabasesAsync(CancellationToken cancellationToken)
    {
        var shared = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        string[] names = [shared, .. HnmoSeasonInstance.AllSeasons.Select(s => HnmoSeasonInstance.DatabaseNameFor(s.Key, shared, splitSeasonSix: true))];
        await using var connection = await this.OpenAsync(shared, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT datname::text FROM pg_database WHERE datname = ANY(@names);";
        command.Parameters.AddWithValue("names", names);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var found = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            found.Add(reader.GetString(0));
        }

        return [.. names.Where(found.Contains).Distinct(StringComparer.Ordinal)];
    }

    private async Task<NpgsqlConnection> OpenAsync(string databaseName, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Database = databaseName, Pooling = false }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
