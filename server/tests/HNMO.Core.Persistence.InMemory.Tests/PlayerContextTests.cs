// <copyright file="PlayerContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;

/// <summary>Tests the accounts, characters and rankings in memory (section 5.4, INM-10 and INM-11).</summary>
[TestFixture]
internal class PlayerContextTests
{
    private static readonly Guid Level = new("560931AD-0901-4342-B7F4-FD2E2FCC0563");
    private static readonly Guid MasterLevel = new("70CD8C10-391A-4C51-9AA4-A854600E3A9F");
    private static readonly Guid Resets = new("89A891A7-F9F9-4AB5-AF36-12056E53A5F7");

    private readonly string _credential = Guid.NewGuid().ToString("N");
    private IPlayerContext _context = null!;

    /// <summary>Creates an empty context.</summary>
    [SetUp]
    public void SetUp() => this._context = new InMemoryPersistenceContextProvider().CreateNewPlayerContext(new GameConfiguration());

    /// <summary>Removes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>INM-10: Only the right credential of a known account gives its state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm10AuthenticationAsync()
    {
        this.CreateAccount("Alpha").State = AccountState.GameMaster;
        Assert.That(await this._context.AuthenticateAsync("Alpha", this._credential).ConfigureAwait(false), Is.EqualTo(AccountState.GameMaster));
        Assert.That(await this._context.AuthenticateAsync("ALPHA", this._credential).ConfigureAwait(false), Is.EqualTo(AccountState.GameMaster));
        Assert.That(await this._context.AuthenticateAsync("Alpha", this._credential + "x").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.AuthenticateAsync("GhostUser", this._credential).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Templates and bots aren't refused when somebody has their credential (section 5.4).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllKindsOfAccountsCanLogInAsync()
    {
        this.CreateAccount("template").IsTemplate = true;
        this.CreateAccount("bot").IsBot = true;
        Assert.That(await this._context.AuthenticateAsync("template", this._credential).ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await this._context.AuthenticateAsync("bot", this._credential).ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
    }

    /// <summary>INM-10: Two accounts whose names differ only in upper and lower case.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm10NamesInOtherLettersAsync()
    {
        var first = this.CreateAccount("Hero");
        var second = this.CreateAccount("hero");
        Assert.That(await this._context.AuthenticateAsync("Hero", this._credential).ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await this._context.AuthenticateAsync("HERO", this._credential).ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetAccountByLoginNameAsync("hero", this._credential).ConfigureAwait(false), Is.SameAs(second));
        Assert.That(await this._context.GetAccountByLoginNameAsync("HERO", this._credential).ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetAccountByLoginNameAsync("hero").ConfigureAwait(false), Is.SameAs(second));
        Assert.That(await this._context.GetAccountByLoginNameAsync("HERO").ConfigureAwait(false), Is.SameAs(first));
        Assert.That(await this._context.GetAccountIdByLoginNameAsync("hero").ConfigureAwait(false), Is.EqualTo(second.GetId()));
        Assert.That(await this._context.GetAccountIdByLoginNameAsync("HERO").ConfigureAwait(false), Is.EqualTo(first.GetId()));
        Assert.That(await this._context.GetAccountByLoginNameAsync("nobody").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetAccountIdByLoginNameAsync("nobody").ConfigureAwait(false), Is.Null);
    }

    /// <summary>All accounts can be looked through in parts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountsInPartsAsync()
    {
        foreach (var name in new[] { "c", "a", "B", "d" })
        {
            this.CreateAccount(name);
        }

        Assert.That(string.Join(' ', (await this._context.GetAccountsOrderedByLoginNameAsync(0, 3).ConfigureAwait(false)).Select(x => x.LoginName)), Is.EqualTo("B a c"));
        Assert.That(string.Join(' ', (await this._context.GetAccountsOrderedByLoginNameAsync(3, 3).ConfigureAwait(false)).Select(x => x.LoginName)), Is.EqualTo("d"));
        Assert.That(await this._context.GetAccountsOrderedByLoginNameAsync(4, 3).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The account of a character is found by its name; the exact name comes first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountOfCharacterAsync()
    {
        foreach (var name in new[] { "Hero", "hero" })
        {
            var character = this._context.CreateNew<Character>();
            character.Name = name;
            this.CreateAccount("of" + name).Characters.Add(character);
        }

        foreach (var (name, expected) in new[] { ("Hero", "ofHero"), ("hero", "ofhero"), ("HERO", "ofHero"), ("Her", null), (string.Empty, null) })
        {
            Assert.That((await this._context.GetAccountByCharacterNameAsync(name).ConfigureAwait(false))?.LoginName, Is.EqualTo(expected), name);
        }
    }

    /// <summary>Templates and bots don't count as accounts here, and spaces around the name are ignored.</summary>
    /// <param name="name">The name.</param>
    /// <param name="expected">The expected result.</param>
    /// <returns>The task.</returns>
    [TestCase("  alpha ", true)]
    [TestCase("Template", false)]
    [TestCase("Bot", false)]
    [TestCase("nobody", false)]
    public async Task AccountOfAPersonExistsAsync(string name, bool expected)
    {
        this.CreateAccount("Alpha");
        this.CreateAccount("Template").IsTemplate = true;
        this.CreateAccount("Bot").IsBot = true;
        Assert.That(await this._context.AccountExistsIgnoreCaseAsync(name).ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>A name is taken in upper and lower case, but not by the object itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NamesAreTakenInAllLettersAsync()
    {
        var account = this.CreateAccount("Alpha");
        var character = this.CreateCharacter(account, "Knight");
        Assert.That(await this._context.AccountLoginNameExistsAsync("ALPHA").ConfigureAwait(false), Is.True);
        Assert.That(await this._context.AccountLoginNameExistsAsync("ALPHA", account.GetId()).ConfigureAwait(false), Is.False);
        Assert.That(await this._context.AccountLoginNameExistsAsync("ALPHA", Guid.NewGuid()).ConfigureAwait(false), Is.True);
        Assert.That(await this._context.AccountLoginNameExistsAsync("Alph").ConfigureAwait(false), Is.False);
        Assert.That(await this._context.CharacterNameExistsAsync("knight").ConfigureAwait(false), Is.True);
        Assert.That(await this._context.CharacterNameExistsAsync("knight", character.Id).ConfigureAwait(false), Is.False);
        Assert.That(await this._context.CharacterNameExistsAsync("knights").ConfigureAwait(false), Is.False);
    }

    /// <summary>INM-11: the ranking of the characters. Two equal ones keep the order in which they were created.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm11CharacterRankingAsync()
    {
        this.CreateInm11Characters();
        var ranking = await this._context.GetCharacterRankingAsync(10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => x.Name), Is.EqualTo(new[] { "Beta", "Zeta", "Alpha" }));
        Assert.That((ranking[1].Resets, ranking[1].MasterLevel, ranking[1].Level), Is.EqualTo((5, 50, 400)));
        Assert.That((await this._context.GetCharacterRankingAsync(1).ConfigureAwait(false)).Select(x => x.Name), Is.EqualTo(new[] { "Beta" }));
    }

    /// <summary>Each value of the ranking counts only if the ones before it are equal.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RankingComparesOneValueAfterTheOtherAsync()
    {
        var account = this.CreateAccount("Alpha");
        this.CreateCharacter(account, "F", 1, 1, 1, 1, 1);
        this.CreateCharacter(account, "E", 1, 1, 1, 1, 2);
        this.CreateCharacter(account, "D", 1, 1, 1, 2, 0);
        this.CreateCharacter(account, "C", 1, 1, 2, 0, 0);
        this.CreateCharacter(account, "B", 1, 2, 0, 0, 0);
        this.CreateCharacter(account, "A", 2, 0, 0, 0, 0);
        this.CreateCharacter(account, "Banned", 9).CharacterStatus = CharacterStatus.Banned;
        this.CreateCharacter(account, "Master", 9).CharacterStatus = CharacterStatus.GameMaster;
        var ranking = await this._context.GetCharacterRankingAsync(10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => x.Name), Is.EqualTo(new[] { "A", "B", "C", "D", "E", "F" }));
    }

    /// <summary>The summary leaves out bots, but not templates, and needs the exact name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SummaryLeavesOutBotsOnlyAsync()
    {
        this.CreateInm11Characters();
        var summary = await this._context.GetCharacterSummaryAsync("TplTop").ConfigureAwait(false);
        Assert.That((summary!.Name, summary.Resets, summary.MasterLevel, summary.Level), Is.EqualTo(("TplTop", 99, 200, 400)));
        Assert.That(await this._context.GetCharacterSummaryAsync("BotTop").ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.GetCharacterSummaryAsync("zeta").ConfigureAwait(false), Is.Null);
    }

    /// <summary>INM-11: the ranking of an event.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm11LeaderboardAsync()
    {
        var characters = this.CreateInm11Characters();
        var castle = this._context.CreateNew<MiniGameDefinition>();
        var other = this._context.CreateNew<MiniGameDefinition>();
        this.CreateEntry(castle, characters["Alpha"], 1200);
        this.CreateEntry(castle, characters["Alpha"], 1800);
        this.CreateEntry(castle, characters["Beta"], 3000);
        this.CreateEntry(castle, characters["BotTop"], 99999);
        this.CreateEntry(castle, characters["TplTop"], 99999);
        this.CreateEntry(other, characters["Zeta"], 5000);
        var ranking = await this._context.GetMiniGameLeaderboardAsync([castle.GetId()], null, 10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => (x.CharacterName, x.TotalScore, x.BestScore, x.Runs)), Is.EqualTo(new[] { ("Beta", 3000L, 3000, 1), ("Alpha", 3000L, 1800, 2) }));
        ranking = await this._context.GetMiniGameLeaderboardAsync([castle.GetId(), other.GetId()], null, 1).ConfigureAwait(false);
        Assert.That(ranking.Single().CharacterName, Is.EqualTo("Zeta"));
    }

    /// <summary>Equal scores are ordered by the name, the sum may be larger than one score, and older entries can be left out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeaderboardHasATimeAndAnOrderOfNamesAsync()
    {
        var characters = this.CreateInm11Characters();
        var game = this._context.CreateNew<MiniGameDefinition>();
        var since = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        this.CreateEntry(game, characters["Zeta"], int.MaxValue, since);
        this.CreateEntry(game, characters["Zeta"], int.MaxValue, since);
        this.CreateEntry(game, characters["Alpha"], int.MaxValue, since);
        this.CreateEntry(game, characters["Alpha"], int.MaxValue, since.AddDays(1));
        this.CreateEntry(game, characters["Beta"], int.MaxValue, since.AddTicks(-1));
        this.CreateEntry(game, characters["Beta"], int.MaxValue);
        this.CreateEntry(game, null, 1, since);
        var ranking = await this._context.GetMiniGameLeaderboardAsync([game.GetId()], since, 10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => (x.CharacterName, x.TotalScore)), Is.EqualTo(new[] { ("Alpha", 2L * int.MaxValue), ("Zeta", 2L * int.MaxValue) }));
        Assert.That(await this._context.GetMiniGameLeaderboardAsync([game.GetId()], null, 10).ConfigureAwait(false), Has.Count.EqualTo(3));
    }

    /// <summary>Names with the same points are compared by their characters, so that capital letters come first.</summary>
    /// <remarks>Unconfirmed: the spec has only the order by the name.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeaderboardComparesCharactersOfNamesAsync()
    {
        var account = this.CreateAccount("person");
        var game = this._context.CreateNew<MiniGameDefinition>();
        foreach (var name in new[] { "a", "C", "b" })
        {
            this.CreateEntry(game, this.CreateCharacter(account, name), 5);
        }

        var ranking = await this._context.GetMiniGameLeaderboardAsync([game.GetId()], null, 10).ConfigureAwait(false);
        Assert.That(ranking.Select(x => x.CharacterName), Is.EqualTo(new[] { "C", "a", "b" }));
    }

    /// <summary>A letter can always be saved in memory, and its body is found by its header.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LettersAsync()
    {
        var body = this._context.CreateNew<LetterBody>();
        body.Header = this._context.CreateNew<Interfaces.LetterHeader>();
        this._context.CreateNew<LetterBody>();
        Assert.That(await this._context.CanSaveLetterAsync(body.Header).ConfigureAwait(false), Is.True);
        Assert.That(await this._context.GetLetterBodyByHeaderIdAsync(body.Header.Id).ConfigureAwait(false), Is.SameAs(body));
        Assert.That(await this._context.GetLetterBodyByHeaderIdAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
    }

    private Dictionary<string, Character> CreateInm11Characters()
    {
        var bot = this.CreateAccount("bots");
        bot.IsBot = true;
        var template = this.CreateAccount("templates");
        template.IsTemplate = true;
        var account = this.CreateAccount("person");
        return new[]
        {
            this.CreateCharacter(bot, "BotTop", 99, 200, 400, 0, 999999),
            this.CreateCharacter(template, "TplTop", 99, 200, 400, 0, 999999),
            this.CreateCharacter(account, "Zeta", 5, 50, 400, 0, 1000),
            this.CreateCharacter(account, "Alpha", 5, 50, 400, 0, 1000),
            this.CreateCharacter(account, "Beta", 6, 0, 1, 0, 0),
        }.ToDictionary(x => x.Name);
    }

    private Account CreateAccount(string name)
    {
        var account = this._context.CreateNew<Account>();
        account.LoginName = name;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(this._credential, 4);
        return account;
    }

    private Character CreateCharacter(Account account, string name, int resets = 0, int masterLevel = 0, int level = 1, long masterExperience = 0, long experience = 0)
    {
        var character = this._context.CreateNew<Character>();
        character.Name = name;
        character.MasterExperience = masterExperience;
        character.Experience = experience;
        foreach (var (id, value) in new[] { (Resets, resets), (MasterLevel, masterLevel), (Level, level) })
        {
            character.Attributes.Add(this._context.CreateNew<StatAttribute>(new AttributeDefinition(id, string.Empty, string.Empty), (float)value));
        }

        account.Characters.Add(character);
        return character;
    }

    private void CreateEntry(MiniGameDefinition game, Character? character, int score, DateTime? time = null)
    {
        var entry = this._context.CreateNew<MiniGameRankingEntry>();
        entry.MiniGame = game;
        entry.Character = character;
        entry.Score = score;
        entry.Timestamp = time;
    }
}
