// <copyright file="ShowBotsOnRankingsPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;

/// <summary>
/// PostgreSQL integration tests for <see cref="Persistence.IPlayerContext.GetCharacterRankingAsync(Guid, Guid, Guid, int, bool, CancellationToken)"/>,
/// <see cref="Persistence.IPlayerContext.GetCharacterRankingsByClassAsync(IReadOnlyCollection{Guid}, Guid, Guid, Guid, int, bool, CancellationToken)"/>,
/// and <see cref="Persistence.IPlayerContext.ReadCharacterRankingOwnersAsync"/>.
/// Set <c>HNMO_TEST_POSTGRES</c> to run.
/// </summary>
[TestFixture]
internal sealed class ShowBotsOnRankingsPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// Verifies PostgreSQL ranking queries toggle bots cleanly while always excluding templates, game masters, and bot owners in <see cref="Persistence.IPlayerContext.ReadRankingOwnersAsync"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PostgresRankingQueriesToggleBotsCorrectlyAsync()
    {
        var charClass = this.Configuration.CharacterClasses.First();
        var classId = charClass.GetId();

        using (var seed = this.ContextProvider.CreateNewPlayerContext(this.Configuration))
        {
            this.CreateTestCharacter(seed, "rk_real", "RkReal", charClass, isBot: false, level: 350, masterLevel: 10, resets: 2, CharacterStatus.Normal);
            this.CreateTestCharacter(seed, "rk_bot", "RkBot", charClass, isBot: true, level: 400, masterLevel: 50, resets: 8, CharacterStatus.Normal);
            this.CreateTestCharacter(seed, "rk_gm", "RkGm", charClass, isBot: false, level: 400, masterLevel: 200, resets: 20, CharacterStatus.GameMaster);
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var seeded = new HashSet<string>(StringComparer.Ordinal) { "RkReal", "RkBot", "RkGm" };
        using var query = this.ContextProvider.CreateNewPlayerContext(this.Configuration);

        var overallOff = await query.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 50, includeBots: false).ConfigureAwait(false);
        Assert.That(overallOff.Select(r => r.Name).Where(seeded.Contains), Is.EqualTo(new[] { "RkReal" }));

        var overallOn = await query.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 50, includeBots: true).ConfigureAwait(false);
        Assert.That(overallOn.Select(r => r.Name).Where(seeded.Contains), Is.EqualTo(new[] { "RkBot", "RkReal" }));

        var classOff = await query.GetCharacterRankingsByClassAsync([classId], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 50, includeBots: false).ConfigureAwait(false);
        Assert.That(classOff.Select(r => r.Name).Where(seeded.Contains), Is.EqualTo(new[] { "RkReal" }));

        var classOn = await query.GetCharacterRankingsByClassAsync([classId], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 50, includeBots: true).ConfigureAwait(false);
        Assert.That(classOn.Select(r => r.Name).Where(seeded.Contains), Is.EqualTo(new[] { "RkBot", "RkReal" }));

        var nonBotOwners = await query.ReadRankingOwnersAsync(["RkBot", "RkReal"]).ConfigureAwait(false);
        Assert.That(nonBotOwners.Select(o => o.Character), Is.EqualTo(new[] { "RkReal" }));

        var boardOwners = await query.ReadCharacterRankingOwnersAsync(["RkBot", "RkReal"], includeBots: true).ConfigureAwait(false);
        Assert.That(boardOwners.Select(o => o.Character), Is.EquivalentTo(new[] { "RkBot", "RkReal" }));
    }

    private void CreateTestCharacter(
        Persistence.IPlayerContext context,
        string loginName,
        string charName,
        HNMO.DataModel.Configuration.CharacterClass characterClass,
        bool isBot,
        int level,
        int masterLevel,
        int resets,
        CharacterStatus status)
    {
        var account = context.CreateNew<Account>();
        account.LoginName = loginName;
        account.IsBot = isBot;
        account.State = AccountState.Normal;
        var character = context.CreateNew<Character>();
        character.Name = charName;
        character.CharacterClass = characterClass;
        character.CharacterStatus = status;
        character.Attributes.Add(context.CreateNew<StatAttribute>(Stats.Level, level));
        character.Attributes.Add(context.CreateNew<StatAttribute>(Stats.MasterLevel, masterLevel));
        character.Attributes.Add(context.CreateNew<StatAttribute>(Stats.Resets, resets));
        account.Characters.Add(character);
    }
}
