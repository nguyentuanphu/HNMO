// <copyright file="LoginNameDatabase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.LoginNames;

using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence.LoginNames;
using Npgsql;

/// <summary>The places with login names in one database, inside of one transaction.</summary>
/// <param name="connection">The open connection.</param>
internal sealed class LoginNameDatabase(NpgsqlConnection connection)
{
    /// <summary>The state which keeps the names of deleted accounts, so nobody gets what is left under them.</summary>
    internal const string TombstoneFeature = "accounts.purgedTombstones";

    /// <summary>The columns of own tables which have the login name of an owner. The items in them say who holds them, too.</summary>
    private static readonly (string Table, string Column)[] OwnerColumns =
    [
        ("hnmo.item_auctions", "seller_login"),
        ("hnmo.item_auctions", "highest_bidder_login"),
        ("hnmo.item_auction_bids", "bidder_login"),
        ("hnmo.item_auction_deliveries", "recipient_login"),
        ("hnmo.item_auction_payouts", "recipient_login"),
    ];

    private static readonly string[] TablesWithHeldItems = ["hnmo.item_auctions", "hnmo.item_auction_deliveries"];

    /// <summary>Gets the accounts with a name, whatever its large and small letters.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The accounts.</returns>
    public async Task<IReadOnlyList<(Guid Id, string LoginName, bool IsPlayer)>> FindAccountsAsync(string loginName, CancellationToken cancellationToken)
        => await this.HasTableAsync("data.\"Account\"", cancellationToken).ConfigureAwait(false)
            ? await this.ReadAsync(
                "SELECT \"Id\", \"LoginName\", NOT (\"IsBot\" OR \"IsTemplate\") FROM data.\"Account\" WHERE lower(\"LoginName\") = lower(@a);",
                static r => (r.GetGuid(0), r.GetString(1), r.GetBoolean(2)),
                cancellationToken,
                loginName).ConfigureAwait(false)
            : [];

    /// <summary>Tells whether a character has a name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if one has.</returns>
    public async Task<bool> HasCharacterAsync(string name, CancellationToken cancellationToken)
        => await this.HasTableAsync("data.\"Character\"", cancellationToken).ConfigureAwait(false)
            && (await this.ReadAsync("SELECT 1 FROM data.\"Character\" WHERE lower(\"Name\") = lower(@a) LIMIT 1;", static _ => true, cancellationToken, name).ConfigureAwait(false)).Count > 0;

    /// <summary>Tells whether the bots of the first test have an account with this name in their settings.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if so.</returns>
    public async Task<bool> IsBotSettingAsync(string loginName, CancellationToken cancellationToken)
    {
        var settings = new List<string>();
        if (await this.HasTableAsync("config.\"PlugInConfiguration\"", cancellationToken).ConfigureAwait(false))
        {
            settings.AddRange(await this.ReadAsync("SELECT \"CustomConfiguration\" FROM config.\"PlugInConfiguration\" WHERE \"CustomConfiguration\" ILIKE '%ProofOfConceptAccounts%';", static r => r.GetString(0), cancellationToken).ConfigureAwait(false));
        }

        if (await this.HasTableAsync("hnmo.shared_plugin_setting", cancellationToken).ConfigureAwait(false))
        {
            settings.AddRange(await this.ReadAsync("SELECT custom_configuration FROM hnmo.shared_plugin_setting WHERE custom_configuration ILIKE '%ProofOfConceptAccounts%';", static r => r.GetString(0), cancellationToken).ConfigureAwait(false));
        }

        return settings
            .SelectMany(static s => (JsonNode.Parse(s) as JsonObject)?.Where(static p => p.Key.Equals("ProofOfConceptAccounts", StringComparison.OrdinalIgnoreCase)) ?? [])
            .Any(p => p.Value?.ToString().Split(',', StringSplitOptions.TrimEntries).Contains(loginName, StringComparer.OrdinalIgnoreCase) is true);
    }

    /// <summary>Counts the transfers of coins which wait for their second step.</summary>
    /// <param name="databases">The databases.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number.</returns>
    public async Task<long> CountOpenTransfersAsync(string[] databases, CancellationToken cancellationToken)
        => (await this.ReadAsync("SELECT count(*) FROM pg_prepared_xacts WHERE database = ANY(@a);", static r => r.GetInt64(0), cancellationToken, (object)databases).ConfigureAwait(false))[0];

    /// <summary>Reads the rows of the states which have one of two names in them.</summary>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows.</returns>
    public async Task<IReadOnlyList<(LoginNameState State, string Key, JsonNode? Json)>> ReadStatesAsync(LoginNameChange change, CancellationToken cancellationToken)
    {
        if (!await this.HasTableAsync("hnmo.player_feature_state", cancellationToken).ConfigureAwait(false))
        {
            return [];
        }

        var states = LoginNameStates.All
            .Where(static s => s.HasHashedRowKey || s.RowKey is not null || s.Places.Any(static p => p.Use != LoginNameUse.History))
            .ToDictionary(static s => s.Key, StringComparer.Ordinal);
        var rows = await this.ReadAsync(
            """
            SELECT feature, scope_id, payload_json::text FROM hnmo.player_feature_state
            WHERE feature = ANY(@a)
              AND (feature = ANY(@b) OR position(lower(@c) in lower(scope_id || payload_json::text)) > 0 OR position(lower(@d) in lower(scope_id || payload_json::text)) > 0)
            ORDER BY feature, scope_id;
            """,
            static r => (r.GetString(0), r.GetString(1), r.GetString(2)),
            cancellationToken,
            states.Keys.ToArray(),
            states.Values.Where(static s => s.HasHashedRowKey).Select(static s => s.Key).ToArray(),
            InJson(change.OldName),
            InJson(change.NewName)).ConfigureAwait(false);
        return [.. rows.Select(r => (states[r.Item1], r.Item2, JsonNode.Parse(r.Item3)))];
    }

    /// <summary>Reads the references of coins which have one of two names in them.</summary>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The references.</returns>
    public async Task<IReadOnlyList<string>> ReadReferencesAsync(LoginNameChange change, CancellationToken cancellationToken)
        => await this.HasTableAsync("data.\"CashShopCoinGrant\"", cancellationToken).ConfigureAwait(false)
            ? await this.ReadAsync(
                "SELECT \"Reference\" FROM data.\"CashShopCoinGrant\" WHERE position(lower(@a) in lower(\"Reference\")) > 0 OR position(lower(@b) in lower(\"Reference\")) > 0;",
                static r => r.GetString(0),
                cancellationToken,
                change.OldName,
                change.NewName).ConfigureAwait(false)
            : [];

    /// <summary>Tells whether the arena knows a name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if so.</returns>
    public async Task<bool> HasArenaAccountAsync(string loginName, CancellationToken cancellationToken)
        => await this.HasTableAsync("data.\"HnmoArenaAccount\"", cancellationToken).ConfigureAwait(false)
            && (await this.ReadAsync("SELECT 1 FROM data.\"HnmoArenaAccount\" WHERE lower(\"Login\") = lower(@a);", static _ => true, cancellationToken, loginName).ConfigureAwait(false)).Count > 0;

    /// <summary>Changes the name everywhere in this database. Once more changes nothing.</summary>
    /// <param name="change">The change.</param>
    /// <param name="references">The references which change, from all databases and files.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task RenameAsync(LoginNameChange change, IReadOnlyDictionary<string, string> references, CancellationToken cancellationToken)
    {
        // The spelling of the account itself comes first, in case a state has the name in two.
        var rows = await this.ReadStatesAsync(change, cancellationToken).ConfigureAwait(false);
        foreach (var (state, key, json) in rows.OrderBy(r => r.Key.Contains(change.OldName, StringComparison.Ordinal) ? 0 : 1))
        {
            await this.RenameStateAsync(change, state, key, json, cancellationToken).ConfigureAwait(false);
        }

        await this.RenameReferencesAsync(change, references, cancellationToken).ConfigureAwait(false);
        await this.RenameWaitingRewardsAsync(change, cancellationToken).ConfigureAwait(false);
        await this.RenameAuctionsAsync(change, cancellationToken).ConfigureAwait(false);
        if (await this.HasTableAsync("data.\"HnmoArenaAccount\"", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync("UPDATE data.\"HnmoArenaAccount\" SET \"Login\" = lower(@b) WHERE lower(\"Login\") = lower(@a);", cancellationToken, change.OldName, change.NewName).ConfigureAwait(false);
        }

        // Who is online, and who is just signing in: nobody is, before the seasons open.
        foreach (var (table, column) in new[] { ("data.\"HnmoOnlinePlayer\"", "\"Login\""), ("data.\"HnmoArenaGuildMember\"", "\"Login\""), ("data.\"HnmoLicensedLogin\"", "\"Login\""), ("data.\"HnmoSeasonLogin\"", "\"Login\""), ("public.hnmo_login_ticket", "login_name") })
        {
            if (await this.HasTableAsync(table, cancellationToken).ConfigureAwait(false))
            {
                await this.RunAsync($"DELETE FROM {table} WHERE lower({column}) = lower(@a);", cancellationToken, change.OldName).ConfigureAwait(false);
            }
        }

        // Last, by the unique index: with the new name already there, nothing of the above counts.
        if (await this.HasTableAsync("data.\"Account\"", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync("UPDATE data.\"Account\" SET \"LoginName\" = @b WHERE lower(\"LoginName\") = lower(@a);", cancellationToken, change.OldName, change.NewName).ConfigureAwait(false);
        }
    }

    /// <summary>Keeps the old name for good: nobody can take it and get what is left under it.</summary>
    /// <param name="oldName">The old name.</param>
    /// <param name="newName">The new name.</param>
    /// <param name="utcNow">The time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task ReserveAsync(string oldName, string newName, DateTime utcNow, CancellationToken cancellationToken)
        => this.RunAsync(
            """
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc)
            VALUES (@a, @b, @c::jsonb, @d) ON CONFLICT (feature, scope_id) DO NOTHING;
            """,
            cancellationToken,
            TombstoneFeature,
            oldName.ToLowerInvariant(),
            new JsonObject { ["loginName"] = oldName.ToLowerInvariant(), ["purgedAtUtc"] = utcNow, ["renamedTo"] = newName }.ToJsonString(),
            utcNow);

    /// <summary>Lets go of a name which <see cref="ReserveAsync"/> kept.</summary>
    /// <param name="oldName">The old name.</param>
    /// <param name="newName">The new name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task ReleaseAsync(string oldName, string newName, CancellationToken cancellationToken)
    {
        if (await this.HasTableAsync("hnmo.player_feature_state", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync(
                "DELETE FROM hnmo.player_feature_state WHERE feature = @a AND scope_id = @b AND payload_json ->> 'renamedTo' = @c;",
                cancellationToken,
                TombstoneFeature,
                oldName.ToLowerInvariant(),
                newName).ConfigureAwait(false);
        }
    }

    /// <summary>The id under which the goods of a gift code are given, the same as in the game.</summary>
    private static Guid GoodsId(string reference) => new(SHA256.HashData(Encoding.UTF8.GetBytes("giftcode:goods:" + reference)).AsSpan(0, 16));

    /// <summary>A name as PostgreSQL writes it in JSON.</summary>
    private static string InJson(string name) => JsonEncodedText.Encode(name, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

    private async Task RenameStateAsync(LoginNameChange change, LoginNameState state, string key, JsonNode? json, CancellationToken cancellationToken)
    {
        var isChanged = change.Rename(json, state);
        var newKey = change.RenameRowKey(key, state);
        if (newKey is not null)
        {
            if (state.RowKey?.Use == LoginNameUse.Disposable)
            {
                await this.RunAsync("DELETE FROM hnmo.player_feature_state WHERE feature = @a AND scope_id = @b;", cancellationToken, state.Key, newKey).ConfigureAwait(false);
            }

            var moved = await this.RunAsync(
                """
                UPDATE hnmo.player_feature_state SET scope_id = @c, version = version + 1
                WHERE feature = @a AND scope_id = @b AND NOT EXISTS (SELECT 1 FROM hnmo.player_feature_state WHERE feature = @a AND scope_id = @c);
                """,
                cancellationToken,
                state.Key,
                key,
                newKey).ConfigureAwait(false);
            if (moved > 0)
            {
                key = newKey;
            }
            else
            {
                change.Keep($"{state.Key}: {key}");
                return;
            }
        }

        if (isChanged)
        {
            await this.RunAsync(
                "UPDATE hnmo.player_feature_state SET payload_json = @c::jsonb, version = version + 1 WHERE feature = @a AND scope_id = @b;",
                cancellationToken,
                state.Key,
                key,
                json!.ToJsonString()).ConfigureAwait(false);
        }
    }

    private async Task RenameReferencesAsync(LoginNameChange change, IReadOnlyDictionary<string, string> references, CancellationToken cancellationToken)
    {
        var (old, renamed) = (references.Keys.ToArray(), references.Values.ToArray());
        if (await this.HasTableAsync("data.\"CashShopCoinGrant\"", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync(
                "UPDATE data.\"CashShopCoinGrant\" g SET \"Reference\" = c.new FROM unnest(@a, @b) AS c(old, new) WHERE g.\"Reference\" = c.old;",
                cancellationToken,
                old,
                renamed).ConfigureAwait(false);

            // The proof of a VIP purchase; the game compares its name letter by letter.
            await this.RunAsync(
                "UPDATE data.\"CashShopCoinGrant\" SET \"Reason\" = replace(\"Reason\", @a, @b) WHERE \"Reference\" LIKE 'vip%' AND position(@a in \"Reason\") > 0;",
                cancellationToken,
                LoginProperty(change.OldName.ToUpperInvariant()),
                LoginProperty(change.NewName.ToUpperInvariant())).ConfigureAwait(false);
        }

        if (await this.HasTableAsync("data.\"AssetOperation\"", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync(
                "UPDATE data.\"AssetOperation\" o SET \"Id\" = c.new FROM unnest(@a, @b) AS c(old, new) WHERE o.\"Id\" = c.old;",
                cancellationToken,
                old.Select(GoodsId).ToArray(),
                renamed.Select(GoodsId).ToArray()).ConfigureAwait(false);
        }
    }

    private async Task RenameWaitingRewardsAsync(LoginNameChange change, CancellationToken cancellationToken)
    {
        if (await this.HasTableAsync("data.\"AssetOperation\"", cancellationToken).ConfigureAwait(false))
        {
            await this.RunAsync(
                "UPDATE data.\"AssetOperation\" SET \"Detail\" = replace(\"Detail\", @a, @b) WHERE \"PendingCount\" > 0 AND position(@a in \"Detail\") > 0;",
                cancellationToken,
                LoginProperty(change.OldName),
                LoginProperty(change.NewName)).ConfigureAwait(false);
        }
    }

    private async Task RenameAuctionsAsync(LoginNameChange change, CancellationToken cancellationToken)
    {
        foreach (var (table, column) in OwnerColumns)
        {
            if (await this.HasTableAsync(table, cancellationToken).ConfigureAwait(false))
            {
                await this.RunAsync($"UPDATE {table} SET {column} = @b WHERE lower({column}) = lower(@a);", cancellationToken, change.OldName, change.NewName).ConfigureAwait(false);
            }
        }

        foreach (var table in TablesWithHeldItems)
        {
            if (await this.HasTableAsync(table, cancellationToken).ConfigureAwait(false))
            {
                await this.RunAsync(
                    $"UPDATE {table} SET item_json = jsonb_set(item_json, '{{heldByLogin}}', to_jsonb(@b::text)) WHERE lower(item_json ->> 'heldByLogin') = lower(@a);",
                    cancellationToken,
                    change.OldName,
                    change.NewName).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The login name as the game writes it into a text with JSON.</summary>
    private static string LoginProperty(string name) => $"\"LoginName\":\"{JsonEncodedText.Encode(name)}\"";

    private async Task<bool> HasTableAsync(string table, CancellationToken cancellationToken)
        => (await this.ReadAsync("SELECT to_regclass(@a) IS NOT NULL;", static r => r.GetBoolean(0), cancellationToken, table).ConfigureAwait(false))[0];

    private async Task<List<T>> ReadAsync<T>(string sql, Func<NpgsqlDataReader, T> read, CancellationToken cancellationToken, params object[] values)
    {
        await using var command = this.Create(sql, values);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(read(reader));
        }

        return result;
    }

    private async Task<int> RunAsync(string sql, CancellationToken cancellationToken, params object[] values)
    {
        await using var command = this.Create(sql, values);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The values are <c>@a</c>, <c>@b</c> and so on.</summary>
    private NpgsqlCommand Create(string sql, object[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 600;
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue(((char)('a' + i)).ToString(), values[i]);
        }

        return command;
    }
}
