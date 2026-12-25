// <copyright file="PlayerContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Account = HNMO.Persistence.EntityFramework.Model.Account;
using Character = HNMO.Persistence.EntityFramework.Model.Character;

/// <summary>Tests the context of the players with a real database.</summary>
[TestFixture]
public class PlayerContextTests
{
    private static readonly string PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
    private static readonly DateTime Now = new(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);

    private readonly Dictionary<string, Guid> _attributes = new()
    {
        ["Level"] = new("560931AD-0901-4342-B7F4-FD2E2FCC0563"),
        ["MasterLevel"] = new("70CD8C10-391A-4C51-9AA4-A854600E3A9F"),
        ["Resets"] = new("89A891A7-F9F9-4AB5-AF36-12056E53A5F7"),
    };

    private TestDatabase _database = null!;
    private CacheAwareRepositoryProvider _provider = null!;
    private CharacterClass _class = null!;
    private MiniGameDefinition _game = null!;
    private ItemDefinition _item = null!;

    /// <summary>Creates a database with the definitions.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDatabaseAsync()
    {
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await this._database.CreateHnmoTablesAsync().ConfigureAwait(false);
        var configuration = new GameConfiguration { Id = Guid.NewGuid() };
        this._class = new() { Id = Guid.NewGuid() };
        this._game = new() { Id = Guid.NewGuid() };
        configuration.RawCharacterClasses.Add(this._class);
        this._item = new() { Id = Guid.NewGuid() };
        configuration.RawMiniGameDefinitions.Add(this._game);
        configuration.RawItems.Add(this._item);
        foreach (var (name, id) in this._attributes)
        {
            configuration.RawAttributes.Add(new() { Id = id, Designation = name });
        }

        await using var context = new EntityDataContext(this._database.Options);
        context.Add(configuration);
        await context.SaveChangesAsync().ConfigureAwait(false);
        this._provider = new(() => new EntityDataContext(this._database.Options), () => new ConfigurationContext(this._database.Options));
    }

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        ItemTraceRegistry.ResetForTests();
        if (this._database is { } database)
        {
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>CTX-19: upper and lower case don't matter for a login, but the password has to be right.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginIsCheckedAsync()
    {
        var hero = this.CreateAccount("Hero", "First");
        hero.State = AccountState.GameMaster;
        await this.StoreAsync(hero).ConfigureAwait(false);
        using var context = this.CreateContext();
        Assert.That(await context.AuthenticateAsync("hERO", "secret").ConfigureAwait(false), Is.EqualTo(AccountState.GameMaster));
        Assert.That(await context.AuthenticateAsync("Hero", "Secret").ConfigureAwait(false), Is.Null);
        Assert.That(await context.AuthenticateAsync("Nobody", "secret").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetAccountByLoginNameAsync("hero", "wrong").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetAccountByLoginNameAsync("Nobody", "wrong").ConfigureAwait(false), Is.Null);
        Assert.That(context.Context.ChangeTracker.Entries(), Is.Empty);

        var account = await context.GetAccountByLoginNameAsync("hero", "secret").ConfigureAwait(false);
        Assert.That(account!.Characters.Single().CharacterClass, Is.SameAs(this._provider.LoadedGameConfiguration!.RawCharacterClasses.Single()));
        Assert.That(await context.GetAccountByLoginNameAsync("HERO").ConfigureAwait(false), Is.SameAs(account));
        Assert.That(await context.GetAccountByLoginNameAsync("Nobody").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetAccountIdByLoginNameAsync("HERO").ConfigureAwait(false), Is.EqualTo(hero.Id));
        Assert.That(await context.GetAccountIdByLoginNameAsync("Nobody").ConfigureAwait(false), Is.Null);
        account.State = AccountState.Banned;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(await context.AuthenticateAsync("Hero", "secret").ConfigureAwait(false), Is.EqualTo(AccountState.Banned));
    }

    /// <summary>CTX-19: to answer an unknown name takes as long as for an account.</summary>
    [Test]
    public void UnknownNamesHaveAHash()
    {
        Assert.That(PasswordVerificationDefaults.DummyBCryptHash, Does.StartWith("$2a$11$").And.Length.EqualTo(60));
        Assert.That(PasswordVerificationDefaults.DummyBCryptHash, Is.EqualTo(PasswordVerificationDefaults.DummyBCryptHash));
        Assert.That(BCrypt.Net.BCrypt.Verify(string.Empty, PasswordVerificationDefaults.DummyBCryptHash), Is.False);
    }

    /// <summary>CTX-19: names which differ only in upper and lower case are an error, but a person comes before bots and templates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SimilarLoginsAsync()
    {
        var (bot, template) = (this.CreateAccount("SOLO"), this.CreateAccount("solo"));
        (bot.IsBot, template.IsTemplate) = (true, true);
        var person = this.CreateAccount("Solo");
        var (firstBot, secondBot) = (this.CreateAccount("bot1"), this.CreateAccount("BOT1"));
        (firstBot.IsBot, secondBot.IsBot) = (true, true);
        await this.StoreAsync(this.CreateAccount("Hero"), this.CreateAccount("hero"), bot, template, person, firstBot, secondBot).ConfigureAwait(false);
        using var context = this.CreateContext();
        Assert.That(
            async () => await context.GetAccountByLoginNameAsync("Hero", "secret").ConfigureAwait(false),
            Throws.InstanceOf<AccountLoginCaseConflictException>().With.Property("MatchCount").EqualTo(2).And.Property("LoginName").EqualTo("Hero"));
        Assert.That(async () => await context.AuthenticateAsync("hero", "secret").ConfigureAwait(false), Throws.InstanceOf<AccountLoginCaseConflictException>());
        Assert.That(async () => await context.GetAccountIdByLoginNameAsync("bot1").ConfigureAwait(false), Throws.InstanceOf<AccountLoginCaseConflictException>());
        Assert.That(await context.GetAccountIdByLoginNameAsync("SOLO").ConfigureAwait(false), Is.EqualTo(person.Id));
    }

    /// <summary>Names are taken also in other letters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NamesAreFoundAsync()
    {
        var (person, bot, template) = (this.CreateAccount("Person", "Alpha", "Beta"), this.CreateAccount("Botty", "BotChar"), this.CreateAccount("Templ"));
        (bot.IsBot, template.IsTemplate) = (true, true);
        await this.StoreAsync(person, bot, template, this.CreateAccount("Other", "ALPHA")).ConfigureAwait(false);
        using var context = this.CreateContext();
        Assert.That(await context.AccountLoginNameExistsAsync("PERSON").ConfigureAwait(false), Is.True);
        Assert.That(await context.AccountLoginNameExistsAsync("BOTTY").ConfigureAwait(false), Is.True);
        Assert.That(await context.AccountLoginNameExistsAsync("PERSON", person.Id).ConfigureAwait(false), Is.False);
        Assert.That(await context.AccountLoginNameExistsAsync("PERSON", bot.Id).ConfigureAwait(false), Is.True);
        Assert.That(await context.CharacterNameExistsAsync("bETA").ConfigureAwait(false), Is.True);
        Assert.That(await context.CharacterNameExistsAsync("bETA", person.RawCharacters.Last().Id).ConfigureAwait(false), Is.False);
        Assert.That(await context.CharacterNameExistsAsync("Gamma").ConfigureAwait(false), Is.False);
        Assert.That(await context.AccountExistsIgnoreCaseAsync(" pERSON ").ConfigureAwait(false), Is.True);
        Assert.That(await context.AccountExistsIgnoreCaseAsync("Botty").ConfigureAwait(false), Is.False);
        Assert.That(await context.AccountExistsIgnoreCaseAsync("Templ").ConfigureAwait(false), Is.False);
        Assert.That((await context.GetAccountByCharacterNameAsync("Alpha").ConfigureAwait(false))!.LoginName, Is.EqualTo("Person"));
        Assert.That((await context.GetAccountByCharacterNameAsync("ALPHA").ConfigureAwait(false))!.LoginName, Is.EqualTo("Other"));
        Assert.That((await context.GetAccountByCharacterNameAsync("beta").ConfigureAwait(false))!.LoginName, Is.EqualTo("Person"));
        Assert.That(await context.GetAccountByCharacterNameAsync("Gamma").ConfigureAwait(false), Is.Null);
        Assert.That((await context.GetAccountsOrderedByLoginNameAsync(1, 2).ConfigureAwait(false)).Select(x => (x.LoginName, x.Characters.Count)), Is.EqualTo(new[] { ("Other", 1), ("Person", 2) }));
        Assert.That(await context.GetAccountsOrderedByLoginNameAsync(4, 2).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A letter gets the identifier of its receiver, and is found with it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LettersAreSentAsync()
    {
        await this.StoreAsync(this.CreateAccount("Person", "Alpha")).ConfigureAwait(false);
        Guid id;
        using (var context = this.CreateContext())
        {
            var header = context.CreateNew<HNMO.Interfaces.LetterHeader>();
            header.ReceiverName = "alpha";
            Assert.That(await context.CanSaveLetterAsync(header).ConfigureAwait(false), Is.False);
            header.ReceiverName = "Alpha";
            Assert.That(await context.CanSaveLetterAsync(header).ConfigureAwait(false), Is.True);
            Assert.That(await context.CanSaveLetterAsync(new HNMO.Interfaces.LetterHeader { ReceiverName = "Alpha" }).ConfigureAwait(false), Is.False);
            var body = context.CreateNew<HNMO.DataModel.Entities.LetterBody>();
            (body.Header, body.Message, body.SenderAppearance) = (header, "text", context.CreateNew<HNMO.DataModel.Entities.AppearanceData>());
            await context.SaveChangesAsync().ConfigureAwait(false);
            id = header.Id;
        }

        using var other = this.CreateContext();
        Assert.That(await other.GetLetterCountAsync("Alpha").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await other.GetLetterCountAsync("alpha").ConfigureAwait(false), Is.Zero);
        var account = await other.GetAccountByLoginNameAsync("Person").ConfigureAwait(false);
        var letter = await other.GetLetterBodyByHeaderIdAsync(id).ConfigureAwait(false);
        Assert.That((letter!.Message, letter.SenderAppearance is not null), Is.EqualTo(("text", true)));
        Assert.That(letter.Header, Is.SameAs(account!.Characters.Single().Letters.Single()));
        Assert.That(await other.GetLetterBodyByHeaderIdAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
        var repository = (LetterBodyRepository)this._provider.GetRepository(typeof(Model.LetterBody))!;
        Assert.That((await repository.GetBodyByHeaderIdAsync(id).ConfigureAwait(false))!.Id, Is.EqualTo(letter.Id));
        Assert.That((await ((AccountRepository)this._provider.GetRepository(typeof(Account))!).GetAccountByLoginNameAsync("person").ConfigureAwait(false))!.Id, Is.EqualTo(account.GetId()));
    }

    /// <summary>The ranking has only characters of persons, and each value counts after the ones before.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharactersAreRankedAsync()
    {
        var person = this.CreateAccount("Person");
        this.AddCharacter(person, "F", 1, 9, 400, 9, 1);
        this.AddCharacter(person, "E", 1, 9, 400, 9, 2);
        this.AddCharacter(person, "D", 1, 9, 400, 10, 0);
        this.AddCharacter(person, "C", 1, 9, 401, 0, 0);
        this.AddCharacter(person, "B", 1, 10, 1, 0, 0);
        this.AddCharacter(person, "A", 2, 0, 1, 0, 0);
        this.AddCharacter(person, "Master", 9, 9, 9, 9, 9).CharacterStatus = CharacterStatus.GameMaster;
        person.RawCharacters.Add(new() { Id = Guid.NewGuid(), Name = "Z", RawCharacterClass = this._class });
        var (bot, template) = (this.CreateAccount("Botty"), this.CreateAccount("Templ"));
        (bot.IsBot, template.IsTemplate) = (true, true);
        this.AddCharacter(bot, "Bot", 9, 9, 9, 9, 9);
        this.AddCharacter(template, "Template", 8, 7, 6, 9, 9);
        await this.StoreAsync(person, bot, template).ConfigureAwait(false);
        using var context = this.CreateContext();
        var ranking = await context.GetCharacterRankingAsync(10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => x.Name), Is.EqualTo(new[] { "A", "B", "C", "D", "E", "F", "Z" }));
        Assert.That((ranking[1], ranking[^1]), Is.EqualTo((new CharacterSummary("B", 1, 10, 1), new CharacterSummary("Z", 0, 0, 0))));
        Assert.That(await context.GetCharacterRankingAsync(2).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That(await context.GetCharacterSummaryAsync("Template").ConfigureAwait(false), Is.EqualTo(new CharacterSummary("Template", 8, 7, 6)));
        Assert.That(await context.GetCharacterSummaryAsync("Bot").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetCharacterSummaryAsync("a").ConfigureAwait(false), Is.Null);
    }

    /// <summary>The scores of the events are added, also above the largest number of a single one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventsAreRankedAsync()
    {
        var (person, bot, template) = (this.CreateAccount("Person", "A", "B", "C", "D"), this.CreateAccount("Botty", "Bot"), this.CreateAccount("Templ", "Template"));
        (bot.IsBot, template.IsTemplate) = (true, true);
        await this.StoreAsync(person, bot, template).ConfigureAwait(false);
        await using (var database = new EntityDataContext(this._database.Options))
        {
            var names = person.RawCharacters.Concat(bot.RawCharacters).Concat(template.RawCharacters).ToDictionary(x => x.Name, x => x.Id);
            foreach (var (name, score, days) in new[] { ("A", 5, 0), ("A", 5, 1), ("B", 6, 1), ("B", 4, 2), ("C", 6, 1), ("C", 4, 1), ("D", int.MaxValue, 1), ("D", int.MaxValue, 1), ("Bot", 99, 1), ("Template", 99, 1) })
            {
                database.Add(new MiniGameRankingEntry { Id = Guid.NewGuid(), CharacterId = names[name], MiniGameId = this._game.Id, Score = score, Timestamp = Now.AddDays(days) });
            }

            await database.SaveChangesAsync().ConfigureAwait(false);
        }

        using var context = this.CreateContext();
        var d = new MiniGameRankingSummary("D", 2L * int.MaxValue, int.MaxValue, 2);
        Assert.That(await context.GetMiniGameLeaderboardAsync([this._game.Id], null, 10).ConfigureAwait(false), Is.EqualTo(new[] { d, new("B", 10, 6, 2), new("C", 10, 6, 2), new("A", 10, 5, 2) }));
        Assert.That(await context.GetMiniGameLeaderboardAsync([this._game.Id], Now.AddDays(1), 3).ConfigureAwait(false), Is.EqualTo(new[] { d, new("B", 10, 6, 2), new("C", 10, 6, 2) }));
        Assert.That((await context.GetMiniGameLeaderboardAsync([this._game.Id], Now.AddDays(1), 9).ConfigureAwait(false))[^1], Is.EqualTo(new MiniGameRankingSummary("A", 5, 5, 1)));
        Assert.That(await context.GetMiniGameLeaderboardAsync([Guid.NewGuid()], null, 10).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>What waits in the shop has the unsaved changes of the context.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShopIsReadAsync()
    {
        var (account, other) = (this.CreateAccount("Person"), this.CreateAccount("Other"));
        await this.StoreAsync(account, other).ConfigureAwait(false);
        await using (var database = new EntityDataContext(this._database.Options))
        {
            for (var i = 0; i < 4; i++)
            {
                database.Add(new Model.CashShopStorageItem { Id = new(i + 1, 0, 0, new byte[8]), AccountId = i == 3 ? other.Id : account.Id, AddedAt = Now.AddDays(-i / 2) });
                database.Add(new Model.CashShopCoinGrant { Id = new(i + 1, 0, 0, new byte[8]), AccountId = i == 3 ? other.Id : account.Id, CreatedAt = Now.AddDays(-i / 2), AppliedAt = i == 1 ? Now : null });
            }

            database.AddRange(
                new Model.JewelBankBalance { Id = Guid.NewGuid(), AccountId = account.Id, JewelKey = "Bless", Count = 3 },
                new Model.JewelBankBalance { Id = Guid.NewGuid(), AccountId = account.Id, JewelKey = "Soul" },
                new Model.JewelBankBalance { Id = Guid.NewGuid(), AccountId = account.Id, JewelKey = "Life", Count = 1 },
                new Model.JewelBankBalance { Id = Guid.NewGuid(), AccountId = other.Id, JewelKey = "Chaos", Count = 1 });
            await database.SaveChangesAsync().ConfigureAwait(false);
        }

        using var context = this.CreateContext();
        var items = await context.GetCashShopStorageItemsAsync(account.Id).ConfigureAwait(false);
        Assert.That(items.Select(GetNumber), Is.EqualTo(new[] { 3, 1, 2 }));
        await context.DeleteAsync(items[1]).ConfigureAwait(false);
        Assert.That((await context.GetCashShopStorageItemsAsync(account.Id).ConfigureAwait(false)).Select(GetNumber), Is.EqualTo(new[] { 3, 2 }));

        var grants = await context.GetPendingCashShopCoinGrantsAsync(account.Id).ConfigureAwait(false);
        Assert.That(grants.Select(GetNumber), Is.EqualTo(new[] { 3, 1 }));
        grants[0].AppliedAt = Now;
        Assert.That((await context.GetPendingCashShopCoinGrantsAsync(account.Id).ConfigureAwait(false)).Select(GetNumber), Is.EqualTo(new[] { 1 }));
        Assert.That((await context.GetCashShopCoinHistoryAsync(account.Id, 0, 101).ConfigureAwait(false)).Select(GetNumber), Is.EqualTo(new[] { 2, 1, 3 }));
        Assert.That((await context.GetCashShopCoinHistoryAsync(account.Id, 1, 1).ConfigureAwait(false)).Select(GetNumber), Is.EqualTo(new[] { 1 }));
        Assert.That(async () => await context.GetCashShopCoinHistoryAsync(account.Id, -1, 1).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(async () => await context.GetCashShopCoinHistoryAsync(account.Id, 0, 0).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(async () => await context.GetCashShopCoinHistoryAsync(account.Id, 0, 102).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this._database.GetTextAsync("""SELECT count(*) FROM data."CashShopCoinGrant" WHERE "AppliedAt" IS NULL""").ConfigureAwait(false), Is.EqualTo("2"));

        var jewels = await context.GetJewelBankBalancesAsync(account.Id).ConfigureAwait(false);
        Assert.That((jewels.Count, jewels["bLESS"], jewels["Life"]), Is.EqualTo((2, 3, 1)));

        static int GetNumber(object item) => BitConverter.ToInt32(item.GetId().ToByteArray());
    }

    /// <summary>CTX-17: everything is stored together, and only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationIsStoredOnceAsync()
    {
        var account = this.CreateAccount("Person");
        await this.StoreAsync(account).ConfigureAwait(false);
        var first = new AssetOperationRequest { OperationId = Guid.NewGuid(), AccountId = account.Id, Kind = "deposit", PayloadHash = "hash", Source = "game", Detail = "{}", PendingKey = "key", PendingCount = 2, JewelDeltas = [new("Bless", 3, 3), new("Soul", 1, 9), new("soul", 1, 9)], FeatureState = new("bank", "row", """{"a":1}""", Now, Now.AddDays(1)) };
        var origins = new[] { CreateOrigin("first"), CreateOrigin("second") };
        var store = new OriginStore();
        ItemTraceRegistry.Configure(store);
        using var context = this.CreateContext();
        var loaded = (await context.GetAccountByLoginNameAsync("Person").ConfigureAwait(false))!;
        loaded.WCoinC = 5;
        Assert.That(await context.SaveChangesWithAssetOperationAsync(first, origins).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(context.HasChanges, Is.False);
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo("""5|1|Bless=3,Soul=1,soul=1|2|{"a": 1}/0"""));
        Assert.That(await this._database.GetTextAsync("SELECT string_agg(updated_at_utc || '/' || expires_at_utc, ',') FROM hnmo.player_feature_state").ConfigureAwait(false), Does.StartWith("2026-12-25").And.Contain("/2026-12-26"));
        Assert.That(store.Batches, Is.EqualTo(new[] { origins }), "They come after the operation.");
        var stored = (await context.GetAssetOperationAsync(first.OperationId).ConfigureAwait(false))!;
        Assert.That(stored, Is.EqualTo(new AssetOperationSummary(first.OperationId, "deposit", "game", "{}", "key", 2, stored.CreatedAt)));
        Assert.That(stored.CreatedAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
        Assert.That(await context.GetAssetOperationAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);

        var balances = await context.GetJewelBankBalancesAsync(account.Id).ConfigureAwait(false);
        Assert.That((balances.Count, balances["Bless"], balances["Soul"]), Is.EqualTo((2, 3, 2)));

        // A repetition doesn't store the other changes either.
        loaded.WCoinC = 6;
        Assert.That(await context.SaveChangesWithAssetOperationAsync(first, origins).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
        Assert.That(await context.SaveChangesWithAssetOperationAsync(first with { Kind = "other" }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));
        Assert.That(store.Batches, Has.Count.EqualTo(1));
        foreach (var other in new[] { first with { PayloadHash = "other" }, first with { AccountId = Guid.NewGuid() } })
        {
            Assert.That(await context.SaveChangesWithAssetOperationAsync(other).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Conflict));
        }

        var next = first with { OperationId = Guid.NewGuid(), Kind = "Deliver", PendingCount = -1, JewelDeltas = [], FeatureState = null };
        foreach (var other in new[]
                 {
                     next with { JewelDeltas = [new("Bless", -3, 3), new("Bless", -1, 3)] },
                     next with { JewelDeltas = [new("Bless", 1, 3)] },
                     next with { JewelDeltas = [new("bless", -1, 3)] },
                     next with { JewelDeltas = [new("Bless", int.MaxValue, int.MaxValue)] },
                     next with { DeliveredCount = 1 },
                     next with { DeliveredCount = 3, DeliveredOperationId = first.OperationId },
                 })
        {
            Assert.That(await context.SaveChangesWithAssetOperationAsync(other).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
        }

        Assert.That((context.HasChanges, await this.GetStateAsync().ConfigureAwait(false)), Is.EqualTo((true, """5|1|Bless=3,Soul=1,soul=1|2|{"a": 1}/0""")));
        next = next with { DeliveredCount = 2, DeliveredOperationId = first.OperationId, JewelDeltas = [new("Bless", -3, 0)], FeatureState = new("bank", "row", """{"a":2}""", Now) };
        Assert.That(await context.SaveChangesWithAssetOperationAsync(next).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo("""6|2|Bless=0,Soul=1,soul=1|0|{"a": 2}/0"""));

        Assert.That((await context.GetRecentAssetOperationsAsync(account.Id, 9).ConfigureAwait(false)).Select(x => x.Kind), Is.EqualTo(new[] { "Deliver", "deposit" }));
        Assert.That(await context.GetRecentAssetOperationsAsync(account.Id, 1).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That((await context.GetRecentAssetOperationsAsync(account.Id, 9, ["DEPOSIT"]).ConfigureAwait(false)).Single().Kind, Is.EqualTo("deposit"));
        Assert.That(await context.GetRecentAssetOperationsAsync(account.Id, 9, []).ConfigureAwait(false), Is.Empty);
        Assert.That(await context.GetRecentAssetOperationsAsync(Guid.NewGuid(), 9).ConfigureAwait(false), Is.Empty);
        Assert.That(async () => await context.GetRecentAssetOperationsAsync(account.Id, 0).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());

        context.BlockSaves();
        Assert.That(await context.SaveChangesWithAssetOperationAsync(first with { OperationId = Guid.NewGuid() }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));
    }

    /// <summary>CTX-17: an error at the end takes everything back, and the same context can save it later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorTakesEverythingBackAsync()
    {
        var account = this.CreateAccount("Person");
        await this.StoreAsync(account).ConfigureAwait(false);
        var request = new AssetOperationRequest { OperationId = Guid.NewGuid(), AccountId = account.Id, Kind = "deposit", JewelDeltas = [new("Bless", 3, 3)], FeatureState = new("bank", "row", "{}", Now) };
        using var context = this.CreateContext();
        var loaded = (await context.GetAccountByLoginNameAsync("Person").ConfigureAwait(false))!;
        loaded.WCoinC = 5;
        var created = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var store = new OriginStore();
        ItemTraceRegistry.Configure(store);
        Assert.That(async () => await context.SaveChangesWithAssetOperationAsync(request with { Kind = null! }, [CreateOrigin("x")]).ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>());
        Assert.That(async () => await context.SaveChangesWithAssetOperationAsync(request with { FeatureState = new("bank", "row", "no JSON", Now) }).ConfigureAwait(false), Throws.InstanceOf<DbException>());
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo("0|0|||"));
        Assert.That(store.Batches, Is.Empty);
        Assert.That(await context.SaveChangesWithItemOriginsAsync([CreateOrigin("x")]).ConfigureAwait(false), Is.True);
        Assert.That(await context.SaveChangesWithItemOriginsAsync([]).ConfigureAwait(false), Is.True);
        Assert.That(store.Batches.Single().Single().ItemName, Is.EqualTo("x"));
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo("5|0|||"));
        Assert.That(await this._database.GetTextAsync($"""SELECT count(*) FROM data."ItemStorage" WHERE "Id" = '{created.GetId()}'""").ConfigureAwait(false), Is.EqualTo("1"));
        Assert.That(context.HasChanges, Is.False);
        context.BlockSaves();
        Assert.That(await context.SaveChangesWithItemOriginsAsync([CreateOrigin("y")]).ConfigureAwait(false), Is.False);
        Assert.That(store.Batches, Has.Count.EqualTo(1));
    }

    /// <summary>With the login of the owner, the origins are stored by the same transaction. An item keeps its first origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnerStoresOriginsAsync()
    {
        using var context = new EntityFrameworkContext(new EntityDataContext(this._database.Options), this._provider, NullLogger<EntityFrameworkContext>.Instance);
        var origin = CreateOrigin("a\0b");
        context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        Assert.That(async () => await context.SaveChangesWithItemOriginsAsync([origin, CreateOrigin(null!)]).ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>());
        Assert.That(await GetAsync().ConfigureAwait(false), Is.EqualTo("0|"));
        Assert.That(await context.SaveChangesWithItemOriginsAsync([origin, origin with { ItemName = "other" }]).ConfigureAwait(false), Is.True);
        Assert.That(await GetAsync().ConfigureAwait(false), Is.EqualTo("1|ab:drop:1/2/3"));

        // Without origins, it's a usual save; a single one is stored like many. It also ends an open edit.
        Assert.That(await context.SaveChangesWithItemOriginsAsync([]).ConfigureAwait(false), Is.True);
        await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
        context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        Assert.That(await context.SaveChangesWithItemOriginsAsync([CreateOrigin("c")]).ConfigureAwait(false), Is.True);
        Assert.That(context.HasChanges, Is.False);
        Assert.That(await GetAsync().ConfigureAwait(false), Is.EqualTo("2|ab:drop:1/2/3,c:drop:1/2/3"));
        await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);

        Task<string?> GetAsync() => this._database.GetTextAsync(
            """SELECT concat((SELECT count(*) FROM data."ItemStorage"), '|', (SELECT string_agg(item_name || ':' || source_kind || ':' || concat_ws('/', item_group, item_number, item_level), ',' ORDER BY item_name) FROM hnmo.item_origin))""");
    }

    /// <summary>An item which was given away stays, if the trade is cancelled. The reward of a castle siege can be stored with the account.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CancelledTradeAsync()
    {
        var account = this.CreateAccount("Person", "Alpha");
        var item = new Model.Item { Id = Guid.NewGuid(), Level = 3 };
        var storage = new Model.ItemStorage { Id = Guid.NewGuid() };
        storage.RawItems.Add(item);
        account.RawVault = storage;
        await this.StoreAsync(account).ConfigureAwait(false);
        using (var context = this.CreateContext())
        {
            var vault = (await context.GetAccountByLoginNameAsync("Person").ConfigureAwait(false))!.Vault!;
            var given = vault.Items.Single();
            vault.Items.Remove(given);
            await context.DeleteAsync(given).ConfigureAwait(false);
            context.RestoreDeleted(given);
            vault.Items.Add(given);
            var reward = context.CreateNew<HNMO.DataModel.Entities.CastleSiegePendingReward>();
            (reward.CharacterId, reward.ItemDefinitionId) = (account.RawCharacters.Single().Id, this._item.Id);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using var other = this.CreateContext();
        Assert.That((await other.GetAccountByLoginNameAsync("Person").ConfigureAwait(false))!.Vault!.Items.Single().Level, Is.EqualTo(3));
        Assert.That(await other.GetAsync<HNMO.DataModel.Entities.CastleSiegePendingReward>().ConfigureAwait(false), Has.Exactly(1).Items);
    }

    /// <summary>The ranking of a mini game is stored in its own context, with the character and the game as they are.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RankingIsStoredAsync()
    {
        var account = this.CreateAccount("Person", "Alpha");
        await this.StoreAsync(account).ConfigureAwait(false);
        using (var context = Open())
        {
            var entry = context.CreateNew<HNMO.DataModel.Statistics.MiniGameRankingEntry>();
            (entry.Rank, entry.Score, entry.Timestamp) = (1, 10, Now);
            entry.Character = await context.GetByIdAsync<HNMO.DataModel.Entities.Character>(account.RawCharacters.Single().Id).ConfigureAwait(false);
            entry.MiniGame = await context.GetByIdAsync<HNMO.DataModel.Configuration.MiniGameDefinition>(this._game.Id).ConfigureAwait(false);
            Assert.That((entry.Character, entry.MiniGame), Is.Not.EqualTo(((HNMO.DataModel.Entities.Character?)null, (HNMO.DataModel.Configuration.MiniGameDefinition?)null)));
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        await using var database = new EntityDataContext(this._database.Options);
        var stored = await database.Set<MiniGameRankingEntry>().SingleAsync().ConfigureAwait(false);
        Assert.That((stored.Rank, stored.Score, stored.Timestamp, stored.CharacterId, stored.MiniGameId), Is.EqualTo((1, 10, (DateTime?)Now, (Guid?)account.RawCharacters.Single().Id, (Guid?)this._game.Id)));
        using var other = Open();
        Assert.That(await other.GetAsync<HNMO.DataModel.Statistics.MiniGameRankingEntry>().ConfigureAwait(false), Has.Exactly(1).Items);

        EntityFrameworkContext Open() => new(TypedContext.Create(typeof(MiniGameRankingEntry), this._database.Options), this._provider, NullLogger<EntityFrameworkContext>.Instance);
    }

    /// <summary>Two operations of one account at the same time wait for each other, so that no jewel is spent twice.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationsWaitForEachOtherAsync()
    {
        var account = this.CreateAccount("Person");
        await this.StoreAsync(account).ConfigureAwait(false);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            using var context = this.CreateContext();
            return await context.SaveChangesWithAssetOperationAsync(new() { OperationId = Guid.NewGuid(), AccountId = account.Id, JewelDeltas = [new("Bless", 2, 6)] }).ConfigureAwait(false);
        })).ConfigureAwait(false);
        Assert.That((results.Count(x => x is AssetCommitStatus.Committed), results.Count(x => x is AssetCommitStatus.Refused)), Is.EqualTo((3, 5)));
        var request = new AssetOperationRequest { OperationId = Guid.NewGuid(), AccountId = account.Id, JewelDeltas = [new("Bless", -1, 6)] };
        results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async i =>
        {
            using var context = this.CreateContext();
            return await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
        })).ConfigureAwait(false);
        Assert.That(results.Order(), Is.EqualTo(new[] { AssetCommitStatus.Committed, AssetCommitStatus.AlreadyCommitted, AssetCommitStatus.AlreadyCommitted, AssetCommitStatus.AlreadyCommitted }));
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo("0|4|Bless=5|0|"));
    }

    /// <summary>If the answer to the commit is lost, the changes stay open until somebody has found out that they were stored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LostAnswerAsync()
    {
        var account = this.CreateAccount("Person");
        await this.StoreAsync(account).ConfigureAwait(false);
        using var context = this.CreateContext(new LostAnswer());
        var loaded = (await context.GetByIdAsync<Account>(account.Id).ConfigureAwait(false))!;
        loaded.WCoinC = 5;
        var request = new AssetOperationRequest { OperationId = Guid.NewGuid(), AccountId = account.Id };
        LostAnswer.IsActive = true;
        Assert.That(async () => await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Throws.InstanceOf<TimeoutException>());
        LostAnswer.IsActive = false;
        Assert.That(context.HasChanges, Is.True);
        using var other = this.CreateContext();
        Assert.That(await other.GetAssetOperationAsync(request.OperationId).ConfigureAwait(false), Is.Not.Null);
        context.AcceptChangesOfCommittedOperation();
        Assert.That((context.HasChanges, loaded.WCoinC), Is.EqualTo((false, 5)));
    }

    /// <summary>A code links an account once. The user leaves an account which they had before.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountIsLinkedAsync()
    {
        var (first, second) = (this.CreateAccount("First"), this.CreateAccount("Second"));
        await this.StoreAsync(first, second).ConfigureAwait(false);
        await using (var database = new EntityDataContext(this._database.Options))
        {
            database.AddRange(
                new Model.AccountExternalLink { Id = Guid.NewGuid(), AccountId = first.Id, Provider = "chat", CodeHash = "one", CodeExpiresAt = Now, ExternalUserId = "old", CharacterName = "Alpha" },
                new Model.AccountExternalLink { Id = Guid.NewGuid(), AccountId = second.Id, Provider = "chat", CodeHash = "two", ExternalUserId = "user" },
                new Model.AccountExternalLink { Id = Guid.NewGuid(), AccountId = second.Id, Provider = "other", ExternalUserId = "user" });
            await database.SaveChangesAsync().ConfigureAwait(false);
        }

        using var context = this.CreateContext();
        Assert.That(await context.TryLinkAccountAsync("chat", "one", Now.AddSeconds(1), "user", "Name").ConfigureAwait(false), Is.Null);
        Assert.That(await context.TryLinkAccountAsync("chat", "two", Now, "user", "Name").ConfigureAwait(false), Is.Null);
        Assert.That(await context.TryLinkAccountAsync("other", "one", Now, "user", "Name").ConfigureAwait(false), Is.Null);
        using var blocked = this.CreateContext();
        blocked.BlockSaves();
        Assert.That(await blocked.TryLinkAccountAsync("chat", "one", Now, "user", "Name").ConfigureAwait(false), Is.Null);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var each = this.CreateContext();
            return await each.TryLinkAccountAsync("chat", "one", Now, "user", "Name").ConfigureAwait(false);
        })).ConfigureAwait(false);
        Assert.That(results.Where(x => x is not null), Is.EqualTo(new (Guid, string?, string?)?[] { (first.Id, "Alpha", "old") }));
        Assert.That(
            await this._database.GetTextAsync("""SELECT string_agg(concat_ws(':', "Provider", "ExternalUserId", "ExternalUserName", "CodeHash", "CodeExpiresAt"), ',' ORDER BY "Provider") FROM data."AccountExternalLink" """).ConfigureAwait(false),
            Is.EqualTo("chat:user:Name,other:user"));
    }

    /// <summary>A reader sees the same state until the end, although somebody else saves in between.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SnapshotStaysTheSameAsync()
    {
        await this.StoreAsync(this.CreateAccount("First")).ConfigureAwait(false);
        using var context = this.CreateContext();
        var counts = await context.InReadSnapshotAsync(async () =>
        {
            var before = await context.AccountLoginNameExistsAsync("Second").ConfigureAwait(false);
            var first = await context.GetAccountIdByLoginNameAsync("First").ConfigureAwait(false);
            await this.StoreAsync(this.CreateAccount("Second")).ConfigureAwait(false);
            return (before, first is not null, await context.InReadSnapshotAsync(() => context.AccountLoginNameExistsAsync("Second")).ConfigureAwait(false));
        }).ConfigureAwait(false);
        Assert.That(counts, Is.EqualTo((false, true, false)));
        Assert.That(await context.AccountLoginNameExistsAsync("Second").ConfigureAwait(false), Is.True);
    }

    private static ItemOriginRecord CreateOrigin(string name) => new(Guid.NewGuid(), "drop", string.Empty, null, null, null, null, Now, 1, 2, 3, name);

    private PlayerContext CreateContext(params IInterceptor[] interceptors)
        => new(new AccountContext(new DbContextOptionsBuilder(this._database.Options).AddInterceptors(interceptors).Options), this._provider, NullLogger<PlayerContext>.Instance);

    private Account CreateAccount(string loginName, params string[] characters)
    {
        var result = new Account { Id = Guid.NewGuid(), LoginName = loginName, PasswordHash = PasswordHash };
        foreach (var name in characters)
        {
            this.AddCharacter(result, name, 0, 0, 1, 0, 0);
        }

        return result;
    }

    private Character AddCharacter(Account account, string name, int resets, int masterLevel, int level, long masterExperience, long experience)
    {
        var result = new Character { Id = Guid.NewGuid(), Name = name, CharacterClassId = this._class.Id, MasterExperience = masterExperience, Experience = experience };
        foreach (var (attribute, value) in new[] { ("Resets", resets), ("MasterLevel", masterLevel), ("Level", level) })
        {
            result.RawAttributes.Add(new() { Id = Guid.NewGuid(), DefinitionId = this._attributes[attribute], Value = value });
        }

        account.RawCharacters.Add(result);
        return result;
    }

    private async Task StoreAsync(params Account[] accounts)
    {
        await using var context = new AccountContext(this._database.Options);
        foreach (var character in accounts.SelectMany(x => x.RawCharacters).Where(x => x.RawCharacterClass is not null))
        {
            (character.CharacterClassId, character.RawCharacterClass) = (this._class.Id, null!);
            character.CharacterClassId = this._class.Id;
        }

        context.AddRange(accounts);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private Task<string?> GetStateAsync() => this._database.GetTextAsync(
        """
        SELECT concat_ws('|', (SELECT "WCoinC" FROM data."Account"), (SELECT count(*) FROM data."AssetOperation"),
            coalesce((SELECT string_agg("JewelKey" || '=' || "Count", ',' ORDER BY "JewelKey" COLLATE "C") FROM data."JewelBankBalance"), ''),
            coalesce((SELECT sum("PendingCount")::text FROM data."AssetOperation"), ''),
            coalesce((SELECT payload_json::text || '/' || version FROM hnmo.player_feature_state), ''))
        """);

    /// <summary>Remembers the origins.</summary>
    private sealed class OriginStore : IItemTraceStore
    {
        public List<IReadOnlyList<ItemOriginRecord>> Batches { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            Assert.That((moves.Count, cancellationToken.CanBeCanceled), Is.EqualTo((0, false)));
            this.Batches.Add(origins);
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The database stores everything, but the answer doesn't arrive.</summary>
    private sealed class LostAnswer : DbTransactionInterceptor
    {
        public static bool IsActive { get; set; }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
            => IsActive ? throw new TimeoutException() : Task.CompletedTask;
    }
}
