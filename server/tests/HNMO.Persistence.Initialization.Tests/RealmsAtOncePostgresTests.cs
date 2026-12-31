// <copyright file="RealmsAtOncePostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Npgsql;

/// <summary>
/// Several seasons run at once, each as a process of its own (HNMO.RealmProbe) with the classes of the server, and with the
/// same accounts and characters: they earn and spend the shared coins, buy, give and use in the cash shop, trade and
/// change their guilds. Afterwards the databases have to show exactly what happened in the games. Also PostgreSQL runs
/// out of prepared transactions, and Season 6.3 runs without a database of its own.
/// Set <c>HNMO_TEST_POSTGRES</c> to run it, see <see cref="RealmPostgresTestBase"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class RealmsAtOncePostgresTests : RealmPostgresTestBase
{
    /// <summary>The seasons; the last one is another realm of the kind of Season 9.</summary>
    private static readonly string[] Seasons = ["s6", "s9", "classic", "realm4"];

    /// <summary>
    /// Everybody plays in all seasons at once, while grants are given on the website. All coins, items, Zen, purchases and
    /// guilds are what the games say, and nothing is left open in the database.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EverythingAtOnceIsKeptAsync()
    {
        const int rounds = 18;
        const int grants = 60;
        var random = new Random(20261229);
        await Task.WhenAll(Seasons.Select(name => this.StartAsync(name))).ConfigureAwait(false);
        await Task.WhenAll(this.RunningSeasons.Select((season, i) => season.AskAsync("load " + string.Join(' ', Logins.Skip(i * 2).Concat(Logins.Take(i * 2))), this.Timeout))).ConfigureAwait(false);
        var itemsBefore = new Dictionary<string, HashSet<string>>();
        foreach (var season in this.RunningSeasons)
        {
            itemsBefore.Add(season.Name, [.. await this.ReadAsync(season.Database, Items).ConfigureAwait(false)]);
        }

        var watch = Stopwatch.StartNew();
        var games = this.RunningSeasons.Select((season, i) => season.AskAsync($"play {random.Next()} {rounds}", this.Timeout)).ToList();
        for (var i = 0; i < grants; i++)
        {
            await this.ExecuteAsync(this.Shared, GrantSql(Logins[random.Next(Logins.Length - 1)], i)).ConfigureAwait(false);
        }

        var results = (await Task.WhenAll(games).ConfigureAwait(false)).Zip(this.RunningSeasons, (result, season) => (Season: season, Result: result)).ToList();
        watch.Stop();
        await this.RunningSeasons[0].AskAsync("settle", this.Timeout).ConfigureAwait(false);
        foreach (var (season, result) in results)
        {
            await TestContext.Progress.WriteLineAsync($"MEASURED {season.Name}: shop {Counts(result, "Shop")}; trades {Counts(result, "Trades")}; {result.GetProperty("Upkeeps")} rounds of saves and recoveries").ConfigureAwait(false);
        }

        await TestContext.Progress.WriteLineAsync($"MEASURED {this.RunningSeasons.Count} seasons in {watch.Elapsed.TotalSeconds:0.0} s, {grants} grants").ConfigureAwait(false);

        // It proves only something if it really happened.
        Assert.Multiple(() =>
        {
            foreach (var (season, result) in results)
            {
                Assert.That(result.GetProperty("Errors").EnumerateArray().Select(e => e.GetString()), Is.Empty, season.Name);
                Assert.That(result.GetProperty("Saved").EnumerateObject().Where(p => !p.Value.GetBoolean()).Select(p => p.Name), Is.Empty, season.Name);
                Assert.That(Count(result, "Trades", "Success"), Is.GreaterThan(rounds), season.Name);
                Assert.That(Count(result, "Trades", "items"), Is.GreaterThan(rounds), season.Name);
                Assert.That(Count(result, "Shop", "buy Success"), Is.Positive, season.Name);
                Assert.That(Count(result, "Shop", "gift Success"), Is.Positive, season.Name);
                Assert.That(Count(result, "Shop", "use Success"), Is.Positive, season.Name);
            }
        });
        Assert.That(await this.ReadAsync(this.Shared, """SELECT count(*)::text FROM data."CashShopCoinGrant" WHERE "AppliedAt" IS NOT NULL AND "Reference" LIKE 'probe:%'""").ConfigureAwait(false), Is.EqualTo(new[] { grants.ToString(CultureInfo.InvariantCulture) }));

        // Two seasons tried to spend the same coins, which are enough for one purchase.
        Assert.That(results.Sum(r => Count(r.Result, "Paid", PoorLogin)), Is.EqualTo(Price));
        Assert.That(await this.CoinsAsync(PoorLogin).ConfigureAwait(false), Is.EqualTo(PoorCoins - Price));
        Assert.That(await this.FindGameProblemsAsync(results, itemsBefore).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindCoinProblemsAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// All prepared transactions of the server are in use: a purchase is refused with an answer and costs nothing, coins
    /// which were earned stay with the player, and both work again when there is room.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithoutRoomForAPreparedTransactionNothingIsLostAsync()
    {
        var season = await this.StartAsync("s9").ConfigureAwait(false);
        await season.AskAsync("load test0 test1", this.Timeout).ConfigureAwait(false);
        var used = 0;
        try
        {
            while (true)
            {
                await this.ExecuteAsync(this.Shared, $"BEGIN; PREPARE TRANSACTION 'full:{used}'").ConfigureAwait(false);
                used++;
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.OutOfMemory)
        {
            Assert.That(used, Is.Positive);
        }

        var refused = await season.AskAsync("buy test0", this.Timeout).ConfigureAwait(false);
        var earned = await season.AskAsync("earn test1 5", this.Timeout).ConfigureAwait(false);
        Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins));
        Assert.That(await this.CoinsAsync("test1").ConfigureAwait(false), Is.EqualTo(StartCoins));
        for (var i = 0; i < used; i++)
        {
            await this.ExecuteAsync(this.Shared, $"ROLLBACK PREPARED 'full:{i}'").ConfigureAwait(false);
        }

        Assert.That(refused.ToString(), Is.EqualTo($$"""{"result":"SaveFailed","error":null,"price":{{Price}},"coins":{{StartCoins}}}"""));
        Assert.That(Saved(earned), Is.Not.EqualTo("True"));
        Assert.That(earned.GetProperty("coins").GetInt32(), Is.EqualTo(StartCoins + 5));

        // The next save writes the earned coins, and nothing of the refused purchase.
        foreach (var login in new[] { "test0", "test1" })
        {
            Assert.That(Saved(await season.AskAsync($"earn {login} 0", this.Timeout).ConfigureAwait(false)), Is.EqualTo("True"));
        }

        Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins));
        Assert.That(await this.CoinsAsync("test1").ConfigureAwait(false), Is.EqualTo(StartCoins + 5));
        Assert.That(await this.ReadAsync(season.Database, """SELECT count(*)::text FROM data."CashShopStorageItem" """).ConfigureAwait(false), Is.EqualTo(new[] { "0" }));
        Assert.That((await season.AskAsync("buy test0", this.Timeout).ConfigureAwait(false)).GetProperty("result").GetString(), Is.EqualTo("Success"));
        Assert.That(await this.FindCoinProblemsAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Season 6.3 without a database of its own: the shared database is the one of its world. Its coin changes are saved
    /// at once with the rest, without a prepared transaction, which would wait for itself there, and later saves go on.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASeasonInTheSharedDatabaseSavesItsCoinsAtOnceAsync()
    {
        var season = await this.StartAsync("s6-shared").ConfigureAwait(false);
        await season.AskAsync("load test0 test1", this.Timeout).ConfigureAwait(false);
        for (var i = 1; i <= 3; i++)
        {
            var saved = await season.AskAsync("earn test0 5", this.Timeout).ConfigureAwait(false);
            Assert.That(Saved(saved), Is.EqualTo("True"));
            Assert.That(saved.GetProperty("milliseconds").GetInt64(), Is.LessThan(4000), "less than the wait for a lock");
            Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins + (5 * i)));
            Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
        }

        Assert.That((await season.AskAsync("buy test0", this.Timeout).ConfigureAwait(false)).GetProperty("result").GetString(), Is.EqualTo("Success"));
        Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins + 15 - Price));
        Assert.That(Saved(await season.AskAsync("earn test0 1", this.Timeout).ConfigureAwait(false)), Is.EqualTo("True"));
        Assert.That(await this.ReadAsync(this.Shared, """SELECT count(*)::text FROM data."CashShopStorageItem" """).ConfigureAwait(false), Is.EqualTo(new[] { "1" }));
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A price which is raised while the shop is open isn't taken: the purchase is refused, and after opening the shop again it costs the new price.</summary>
    /// <param name="name">The season.</param>
    /// <returns>A task.</returns>
    [TestCase("s6-shared")]
    [TestCase("s6")]
    public async Task ARaisedPriceIsNotTakenAsync(string name)
    {
        var season = await this.StartAsync(name).ConfigureAwait(false);
        await season.AskAsync("load test0", this.Timeout).ConfigureAwait(false);
        var answers = await season.AskAsync("buy-after-raise test0", this.Timeout).ConfigureAwait(false);
        Assert.That(answers.GetProperty("first").ToString(), Is.EqualTo($$"""{"result":"NotForSale","error":null,"price":{{Price + 1}},"coins":{{StartCoins}}}"""));
        Assert.That(answers.GetProperty("second").ToString(), Is.EqualTo($$"""{"result":"Success","error":null,"price":{{Price + 1}},"coins":{{StartCoins - Price - 1}}}"""));
        Assert.That(await this.CoinsAsync("test0").ConfigureAwait(false), Is.EqualTo(StartCoins - Price - 1));
        Assert.That(await this.ReadAsync(season.Database, """SELECT count(*)::text FROM data."CashShopStorageItem" """).ConfigureAwait(false), Is.EqualTo(new[] { "1" }));
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The negative controls: what the other tests look for is found when it's there.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheChecksFindWhatIsWrongAsync()
    {
        await Task.WhenAll(this.StartAsync("s9"), this.StartAsync("classic")).ConfigureAwait(false);
        await Task.WhenAll(this.RunningSeasons.Select(season => season.AskAsync("load " + string.Join(' ', Logins), this.Timeout))).ConfigureAwait(false);
        var items = new Dictionary<string, HashSet<string>>();
        foreach (var season in this.RunningSeasons)
        {
            items.Add(season.Name, [.. await this.ReadAsync(season.Database, Items).ConfigureAwait(false)]);
        }

        var results = (await Task.WhenAll(this.RunningSeasons.Select(season => season.AskAsync("play 1 6", this.Timeout))).ConfigureAwait(false)).Zip(this.RunningSeasons, (result, season) => (Season: season, Result: result)).ToList();
        Assert.That(await this.FindGameProblemsAsync(results, items).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindCoinProblemsAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.Empty);

        var database = this.RunningSeasons[0].Database;
        await this.ExecuteAsync(this.Shared, """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 1 WHERE "LoginName" = 'test3'""").ConfigureAwait(false);
        Assert.That(await this.FindCoinProblemsAsync().ConfigureAwait(false), Has.Count.EqualTo(1).And.Some.StartsWith("test3: "));

        foreach (var (sql, problem) in new[]
        {
            ("""UPDATE data."ItemStorage" SET "Money" = "Money" + 1 WHERE "Id" = (SELECT "InventoryId" FROM data."Character" WHERE "Name" = 'NAME')""", "Zen"),
            ("""DELETE FROM data."Item" WHERE "Id" = (SELECT i."Id" FROM data."Item" i JOIN data."Character" c ON c."InventoryId" = i."ItemStorageId" WHERE c."Name" = 'NAME' LIMIT 1)""", "items"),
            ("""DELETE FROM data."CashShopStorageItem" WHERE "Id" = (SELECT "Id" FROM data."CashShopStorageItem" LIMIT 1)""", "purchases"),
            ("""UPDATE guild."Guild" SET "Score" = "Score" - 1 WHERE "Name" = 'Probe1'""", "guilds"),
            ("""DELETE FROM guild."GuildMember" WHERE "Id" = (SELECT "Id" FROM guild."GuildMember" LIMIT 1)""", "guilds"),
        })
        {
            var before = await this.FindGameProblemsAsync(results, items).ConfigureAwait(false);
            await this.ExecuteAsync(database, sql.Replace("NAME", results[0].Result.GetProperty("Money").EnumerateObject().First().Name, StringComparison.Ordinal)).ConfigureAwait(false);
            var after = await this.FindGameProblemsAsync(results, items).ConfigureAwait(false);
            Assert.That(after.Except(before), Has.Some.Contains(problem), sql);
        }

        await this.ExecuteAsync(this.Shared, "BEGIN; PREPARE TRANSACTION 'left:1'").ConfigureAwait(false);
        await using var open = new NpgsqlConnection(this.ConnectionString(database));
        await open.OpenAsync(this.Timeout).ConfigureAwait(false);
        await using var begin = new NpgsqlCommand("BEGIN; SELECT 1", open);
        await begin.ExecuteNonQueryAsync(this.Timeout).ConfigureAwait(false);
        Assert.That(await this.FindLeftoversAsync().ConfigureAwait(false), Is.EquivalentTo(new[] { "prepared: left:1", "idle in transaction: SELECT 1" }));
    }

    private static string GrantSql(string login, int number) => $"""
        INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "CoinType", "CreatedAt", "Reason", "Reference")
            SELECT gen_random_uuid(), "Id", 7, {(int)HNMO.DataModel.Configuration.CashShopCoinType.WCoinC}, now(), 'test', 'probe:{number}' FROM data."Account" WHERE "LoginName" = '{login}'
        """;

    private static int Count(JsonElement result, string property, string key) => result.GetProperty(property).TryGetProperty(key, out var count) ? count.GetInt32() : 0;

    private static string Counts(JsonElement result, string property) => string.Join(", ", result.GetProperty(property).EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name} {p.Value}"));

    /// <summary>Compares each season's database with what happened in its game, and the receipts of all with the coins which were earned and paid.</summary>
    private async Task<IReadOnlyList<string>> FindGameProblemsAsync(IReadOnlyList<(RealmProcess Season, JsonElement Result)> results, IReadOnlyDictionary<string, HashSet<string>> itemsBefore)
    {
        var problems = new List<string>();
        var changes = new Dictionary<string, int>();
        foreach (var (season, result) in results)
        {
            void Compare(string what, IEnumerable<string> expected, IEnumerable<string> actual)
            {
                var (missing, unexpected) = (expected.Except(actual).ToList(), actual.Except(expected).ToList());
                if (missing.Count + unexpected.Count > 0)
                {
                    problems.Add($"{season.Name}: {what}: missing [{string.Join("; ", missing)}], unexpected [{string.Join("; ", unexpected)}]");
                }
            }

            Task<IReadOnlyList<string>> Read(string sql) => this.ReadAsync(season.Database, sql);
            foreach (var (property, sign) in new[] { ("Earned", 1), ("Paid", -1) })
            {
                foreach (var entry in result.GetProperty(property).EnumerateObject())
                {
                    changes[entry.Name] = changes.GetValueOrDefault(entry.Name) + (sign * entry.Value.GetInt32());
                }
            }

            var bought = Count(result, "Shop", "buy Success") + Count(result, "Shop", "gift Success");
            var used = Count(result, "Shop", "use Success");
            var paid = result.GetProperty("Paid").EnumerateObject().Sum(p => p.Value.GetInt32());
            Compare("purchases (waiting, receipts, paid)", [$"{bought - used} {bought} {-paid}"], await Read("""SELECT (SELECT count(*) FROM data."CashShopStorageItem") || ' ' || count(*) || ' ' || coalesce(sum("Amount"), 0) FROM data."CashShopCoinGrant" WHERE "Reference" LIKE 'cashshop:%'""").ConfigureAwait(false));

            // What the players have in the game is what is saved, and all Zen and items are still there, once.
            var names = string.Join(',', result.GetProperty("Money").EnumerateObject().Select(p => $"'{p.Name}'"));
            Compare("Zen", result.GetProperty("Money").EnumerateObject().Select(p => $"{p.Name} {p.Value}"), await Read($"""SELECT c."Name" || ' ' || s."Money" FROM data."Character" c JOIN data."ItemStorage" s ON s."Id" = c."InventoryId" WHERE c."Name" IN ({names})""").ConfigureAwait(false));
            Compare("sum of all Zen", await Read("""SELECT (count(*) * 1000000)::text FROM data."ItemStorage" """).ConfigureAwait(false), await Read("""SELECT sum("Money"::bigint)::text FROM data."ItemStorage" """).ConfigureAwait(false));
            Compare("items", result.GetProperty("Items").EnumerateObject().SelectMany(p => p.Value.EnumerateArray().Select(id => $"{p.Name} {id}")), await Read($"""SELECT c."Name" || ' ' || i."Id" FROM data."Character" c JOIN data."Item" i ON i."ItemStorageId" = c."InventoryId" WHERE c."Name" IN ({names})""").ConfigureAwait(false));
            var items = await Read(Items).ConfigureAwait(false);
            Compare("items which were there", itemsBefore[season.Name].Except(items), []);
            Compare("number of new items", [$"{used}"], [$"{items.Count - itemsBefore[season.Name].Count}"]);
            Compare("guilds", result.GetProperty("Guilds").EnumerateArray().Select(g => g.GetString()!), await Read("""
                SELECT g."Name" || ' ' || g."Score" || ': ' || string_agg(c."Name" || ' ' || m."Status", ', ' ORDER BY c."Name" COLLATE "C")
                FROM guild."Guild" g JOIN guild."GuildMember" m ON m."GuildId" = g."Id" JOIN data."Character" c ON c."Id" = m."Id" GROUP BY g."Id"
                """).ConfigureAwait(false));
        }

        var saved = await this.ReadChangesAsync().ConfigureAwait(false);
        problems.AddRange(Logins.Where(login => changes.GetValueOrDefault(login) != saved.GetValueOrDefault(login)).Select(login => $"{login}: the games changed {changes.GetValueOrDefault(login)} coins, their receipts {saved.GetValueOrDefault(login)}"));
        return problems;
    }
}
