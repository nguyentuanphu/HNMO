// <copyright file="CharacterRankingTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.EntityFrameworkCore;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests for the <see cref="IPlayerContext.GetCharacterRankingAsync"/>.
/// </summary>
[TestFixture]
public class CharacterRankingTest
{
    /// <summary>
    /// Tests that the query of the entity framework implementation can be translated to SQL.
    /// </summary>
    [Test]
    public void EntityFrameworkQueryIsTranslatable()
    {
        using var context = new AccountContext();

        var sql = PlayerContext.CreateCharacterRankingQuery(context.Set<Persistence.EntityFramework.Model.Account>(), Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10).ToQueryString();

        Assert.That(sql, Does.Contain("ORDER BY"));
    }

    /// <summary>
    /// Tests that the per-class character ranking query can be translated to SQL.
    /// </summary>
    [Test]
    public void EntityFrameworkByClassQueryIsTranslatable()
    {
        using var context = new AccountContext();

        var sql = PlayerContext.CreateCharacterRankingByClassQuery(
            context.Set<Persistence.EntityFramework.Model.Account>(),
            [Guid.NewGuid(), Guid.NewGuid()],
            Stats.Level.Id,
            Stats.MasterLevel.Id,
            Stats.Resets.Id,
            10).ToQueryString();

        Assert.That(sql, Does.Contain("WHERE"));
        Assert.That(sql, Does.Contain("ORDER BY"));
    }

    /// <summary>
    /// Tests that the character summaries-by-names query can be translated to SQL.
    /// </summary>
    [Test]
    public void EntityFrameworkSummariesByNamesQueryIsTranslatable()
    {
        using var context = new AccountContext();

        var sql = PlayerContext.CreateCharacterSummariesByNamesQuery(
            context.Set<Persistence.EntityFramework.Model.Account>(),
            ["Hero", "Wizard"],
            Stats.Level.Id,
            Stats.MasterLevel.Id,
            Stats.Resets.Id).ToQueryString();

        Assert.That(sql, Does.Contain("WHERE"));
    }

    /// <summary>
    /// Tests that the query of the accounts of characters can be translated to SQL.
    /// </summary>
    [Test]
    public void AccountIdsByCharacterNamesQueryIsTranslatable()
    {
        using var context = new AccountContext();

        var sql = PlayerContext.CreateAccountIdsByCharacterNamesQuery(context.Set<Persistence.EntityFramework.Model.Account>(), new[] { "Hero", "Elf" }).ToQueryString();

        Assert.That(sql, Does.Contain("JOIN"));
    }

    /// <summary>
    /// Tests that the characters are ranked by resets, master level and level,
    /// and that bots and game masters are not ranked.
    /// </summary>
    [Test]
    public async Task CharactersAreRankedAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using (var context = contextProvider.CreateNewPlayerContext(new GameConfiguration()))
        {
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.Name = "Blade Knight";
            AddAccount(context, characterClass, isBot: false, ("Normal", 400, 0, 0, CharacterStatus.Normal), ("Master", 400, 50, 0, CharacterStatus.Normal));
            AddAccount(context, characterClass, isBot: false, ("Reset", 100, 0, 1, CharacterStatus.Normal), ("GameMaster", 400, 200, 5, CharacterStatus.GameMaster));
            AddAccount(context, characterClass, isBot: true, ("Bot", 400, 200, 5, CharacterStatus.Normal));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using var queryContext = contextProvider.CreateNewPlayerContext(new GameConfiguration());
        var ranking = await queryContext.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10).ConfigureAwait(false);

        Assert.That(ranking.Select(entry => entry.Name), Is.EqualTo(new[] { "Reset", "Master", "Normal" }));
        Assert.That(ranking[1], Is.EqualTo(new CharacterSummary("Master", "Blade Knight", 400, 50, 0)));
    }

    /// <summary>
    /// Tests that the summary of a character is found by its name.
    /// </summary>
    [Test]
    public async Task CharacterSummaryIsFoundAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using (var context = contextProvider.CreateNewPlayerContext(new GameConfiguration()))
        {
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.Name = "Dark Wizard";
            AddAccount(context, characterClass, isBot: false, ("Wizard", 250, 0, 2, CharacterStatus.Normal));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using var queryContext = contextProvider.CreateNewPlayerContext(new GameConfiguration());

        Assert.That(
            await queryContext.GetCharacterSummaryAsync("Wizard", Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false),
            Is.EqualTo(new CharacterSummary("Wizard", "Dark Wizard", 250, 0, 2)));
        Assert.That(await queryContext.GetCharacterSummaryAsync("Unknown", Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Tests that the summary query of the entity framework implementation can be translated to SQL.
    /// </summary>
    [Test]
    public void EntityFrameworkSummaryQueryIsTranslatable()
    {
        using var context = new AccountContext();

        var sql = PlayerContext.CreateCharacterSummaryQuery(context.Set<Persistence.EntityFramework.Model.Character>().Where(c => c.Name == "Wizard"), Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ToQueryString();

        Assert.That(sql, Does.Contain("WHERE"));
    }

    /// <summary>
    /// Tests that per-class rankings include evolutions in the requested class family while excluding other classes, bots, and GMs.
    /// </summary>
    [Test]
    public async Task CharactersAreRankedByClassAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        Guid dkId;
        Guid bkId;
        using (var context = contextProvider.CreateNewPlayerContext(new GameConfiguration()))
        {
            var dk = context.CreateNew<CharacterClass>();
            dk.Name = "Dark Knight";
            var bk = context.CreateNew<CharacterClass>();
            bk.Name = "Blade Knight";
            var dw = context.CreateNew<CharacterClass>();
            dw.Name = "Dark Wizard";
            dkId = dk.GetId();
            bkId = bk.GetId();

            AddAccount(context, dk, isBot: false, ("StarterDK", 300, 0, 1, CharacterStatus.Normal));
            AddAccount(context, bk, isBot: false, ("TopBK", 400, 50, 2, CharacterStatus.Normal), ("GmBK", 400, 200, 9, CharacterStatus.GameMaster));
            AddAccount(context, bk, isBot: true, ("BotBK", 400, 200, 9, CharacterStatus.Normal));
            AddAccount(context, dw, isBot: false, ("TopDW", 400, 99, 5, CharacterStatus.Normal));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using var queryContext = contextProvider.CreateNewPlayerContext(new GameConfiguration());
        var knightRanking = await queryContext.GetCharacterRankingsByClassAsync([dkId, bkId], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10).ConfigureAwait(false);

        Assert.That(knightRanking.Select(e => e.Name), Is.EqualTo(new[] { "TopBK", "StarterDK" }));
        Assert.That(knightRanking[0].CharacterClassName, Is.EqualTo("Blade Knight"));
        Assert.That(knightRanking[1].CharacterClassName, Is.EqualTo("Dark Knight"));
    }

    /// <summary>
    /// Tests that batch lookup by name returns active normal characters and excludes bots and deleted characters.
    /// </summary>
    [Test]
    public async Task CharacterSummariesByNamesExcludesBotsAndDeletedAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using (var context = contextProvider.CreateNewPlayerContext(new GameConfiguration()))
        {
            var elf = context.CreateNew<CharacterClass>();
            elf.Name = "Fairy Elf";
            AddAccount(context, elf, isBot: false, ("ElfHero", 350, 10, 3, CharacterStatus.Normal), ("BannedElf", 400, 0, 5, CharacterStatus.Banned));
            AddAccount(context, elf, isBot: true, ("BotElf", 400, 0, 9, CharacterStatus.Normal));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using var queryContext = contextProvider.CreateNewPlayerContext(new GameConfiguration());
        var found = await queryContext.GetCharacterSummariesByNamesAsync(["elfhero", "BannedElf", "BotElf", "Missing"], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false);

        Assert.That(found.ContainsKey("ElfHero"), Is.True);
        Assert.That(found["ElfHero"], Is.EqualTo(new CharacterSummary("ElfHero", "Fairy Elf", 350, 10, 3)));
        Assert.That(found.ContainsKey("BannedElf"), Is.False);
        Assert.That(found.ContainsKey("BotElf"), Is.False);
        Assert.That(found.ContainsKey("Missing"), Is.False);
    }

    private static void AddAccount(IContext context, CharacterClass characterClass, bool isBot, params (string Name, int Level, int MasterLevel, int Resets, CharacterStatus Status)[] characters)
    {
        var account = context.CreateNew<Account>();
        account.LoginName = Guid.NewGuid().ToString("N")[..10];
        account.IsBot = isBot;
        foreach (var (name, level, masterLevel, resets, status) in characters)
        {
            var character = context.CreateNew<Character>();
            character.Name = name;
            character.CharacterClass = characterClass;
            character.CharacterStatus = status;
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, level));
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.MasterLevel, masterLevel));
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Resets, resets));
            account.Characters.Add(character);
        }
    }
}
