// <copyright file="MasterTreeRealmTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;

/// <summary>
/// The master tree per realm: the Season 9 nodes (Cast Invincibility for Blade Master, Grand Master and High Elf; wing
/// absorption 321/374/409) only in the Season 9 realm, Cast Invincibility for no Dimension Master, Duel Master or Lord
/// Emperor, and the refund of points for nodes which a character's class can't learn any more.
/// </summary>
[TestFixture]
internal class MasterTreeRealmTest
{
    private const byte BladeMaster = 7;
    private const byte GrandMaster = 3;
    private const byte HighElf = 11;
    private const byte DuelMaster = 13;
    private const byte LordEmperor = 17;
    private const byte DimensionMaster = 23;

    private static readonly SkillNumber[] SeasonNineNodes =
    [
        SkillNumber.CastInvincibility,
        SkillNumber.WingofStormAbsPowUp,
        SkillNumber.EternalWingsAbsPowUp,
        SkillNumber.IllusionWingsAbsPowUp,
    ];

    /// <summary>A new Season 6.3 database has none of the Season 9 nodes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewSeasonSixDatabaseHasNoSeasonNineNodesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var number in SeasonNineNodes)
        {
            Assert.That(gameConfiguration.Skills.Any(s => s.Number == (short)number), Is.False, number.ToString());
        }

        // The Season 6.3 nodes of the same rank stay.
        Assert.That(Skill(gameConfiguration, SkillNumber.ArmorSetBonusInc).MasterDefinition, Is.Not.Null);
        Assert.That(Skill(gameConfiguration, SkillNumber.CastInvincibilityFistMaster).MasterDefinition, Is.Not.Null);
    }

    /// <summary>A new Season 9 database gets the Season 9 nodes for exactly the suite's classes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewSeasonNineDatabaseHasTheSeasonNineNodesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var update = new SeasonNineMasterTreeUpdatePlugIn(() => true);
        Assert.That(update.RunsOnNewDatabase, Is.True);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertSeasonNineNodes(gameConfiguration);
    }

    /// <summary>On a Season 6.3 instance the Season 9 update does nothing and doesn't run for a new database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineUpdateDoesNothingOnSeasonSixAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var update = new SeasonNineMasterTreeUpdatePlugIn(() => false);
        Assert.That(update.RunsOnNewDatabase, Is.False);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(gameConfiguration.Skills.Any(s => s.Number == (short)SkillNumber.CastInvincibility), Is.False);
    }

    /// <summary>An existing Season 6.3 database (with the old shared tree) loses the Season 9 nodes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExistingSeasonSixDatabaseLosesTheSeasonNineNodesAsync()
    {
        var (context, gameConfiguration) = await CreateOldSharedTreeAsync().ConfigureAwait(false);
        using var _ = context;

        await new MasterTreeRealmUpdatePlugIn(() => false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await new SeasonNineMasterTreeUpdatePlugIn(() => false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        foreach (var number in SeasonNineNodes)
        {
            Assert.That(Skill(gameConfiguration, number).QualifiedCharacters, Is.Empty, number.ToString());
        }
    }

    /// <summary>An existing Season 9 database keeps the Season 9 nodes, but Cast Invincibility only for the suite's classes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExistingSeasonNineDatabaseKeepsTheSeasonNineNodesAsync()
    {
        var (context, gameConfiguration) = await CreateOldSharedTreeAsync().ConfigureAwait(false);
        using var _ = context;

        await new MasterTreeRealmUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(Classes(gameConfiguration, SkillNumber.CastInvincibility), Is.EquivalentTo(new[] { BladeMaster, GrandMaster, HighElf }));
        await new SeasonNineMasterTreeUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertSeasonNineNodes(gameConfiguration);
    }

    /// <summary>
    /// A character who learned a node his class can't learn any more gets its points back when he enters the game;
    /// his other master skills stay.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnlearnableNodesAreRefundedAsync()
    {
        var (context, gameConfiguration) = await CreateOldSharedTreeAsync().ConfigureAwait(false);
        using var _ = context;
        await new MasterTreeRealmUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        var character = context.CreateNew<Character>();
        character.CharacterClass = gameConfiguration.CharacterClasses.First(c => c.Number == DimensionMaster);
        character.MasterLevelUpPoints = 3;
        character.LearnedSkills.Add(Entry(context, gameConfiguration, SkillNumber.CastInvincibility, 15));
        character.LearnedSkills.Add(Entry(context, gameConfiguration, SkillNumber.DefenseSuccessRateInc, 20));

        var (skills, points) = await UnlearnableMasterSkills.RefundAsync(character, context).ConfigureAwait(false);

        Assert.That(skills, Is.EqualTo(new[] { (short)SkillNumber.CastInvincibility }));
        Assert.That(points, Is.EqualTo(15));
        Assert.That(character.MasterLevelUpPoints, Is.EqualTo(18));
        Assert.That(character.LearnedSkills.Select(s => s.Skill!.Number), Is.EqualTo(new[] { (short)SkillNumber.DefenseSuccessRateInc }));

        // A Blade Master keeps it, and a second run gives nothing more.
        var bladeMaster = context.CreateNew<Character>();
        bladeMaster.CharacterClass = gameConfiguration.CharacterClasses.First(c => c.Number == BladeMaster);
        bladeMaster.LearnedSkills.Add(Entry(context, gameConfiguration, SkillNumber.CastInvincibility, 15));
        Assert.That((await UnlearnableMasterSkills.RefundAsync(bladeMaster, context).ConfigureAwait(false)).RefundedPoints, Is.Zero);
        Assert.That((await UnlearnableMasterSkills.RefundAsync(character, context).ConfigureAwait(false)).RefundedPoints, Is.Zero);
        Assert.That(bladeMaster.LearnedSkills, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Creates a Season 6 database with the tree HNMO had before: the Season 9 nodes for all their former classes.
    /// </summary>
    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateOldSharedTreeAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        new SkillsInitializer(context, gameConfiguration).AddSeasonNineMasterPassives();
        var castInvincibility = Skill(gameConfiguration, SkillNumber.CastInvincibility);
        foreach (var number in new[] { DimensionMaster, DuelMaster, LordEmperor })
        {
            castInvincibility.QualifiedCharacters.Add(gameConfiguration.CharacterClasses.First(c => c.Number == number));
        }

        return (context, gameConfiguration);
    }

    private static void AssertSeasonNineNodes(GameConfiguration gameConfiguration)
    {
        Assert.That(Classes(gameConfiguration, SkillNumber.CastInvincibility), Is.EquivalentTo(new[] { BladeMaster, GrandMaster, HighElf }));
        Assert.That(Classes(gameConfiguration, SkillNumber.WingofStormAbsPowUp), Is.EquivalentTo(new[] { BladeMaster }));
        Assert.That(Classes(gameConfiguration, SkillNumber.EternalWingsAbsPowUp), Is.EquivalentTo(new[] { GrandMaster }));
        Assert.That(Classes(gameConfiguration, SkillNumber.IllusionWingsAbsPowUp), Is.EquivalentTo(new[] { HighElf }));

        var castInvincibility = Skill(gameConfiguration, SkillNumber.CastInvincibility).MasterDefinition!;
        Assert.That(castInvincibility.Rank, Is.EqualTo(6));
        Assert.That(castInvincibility.MaximumLevel, Is.EqualTo(20));
        Assert.That(castInvincibility.RequiredMasterSkills.Select(s => s.Number), Is.EqualTo(new[] { (short)SkillNumber.DefenseSuccessRateInc }));
        foreach (var number in SeasonNineNodes)
        {
            var definition = Skill(gameConfiguration, number).MasterDefinition!;
            Assert.That(definition.PassivePowerUps, Has.Count.EqualTo(1), number.ToString());
            Assert.That(gameConfiguration.Skills.Count(s => s.Number == (short)number), Is.EqualTo(1), number.ToString());
            Assert.That(new SkillEntry { Skill = Skill(gameConfiguration, number), Level = 20 }.CalculateValue(), Is.EqualTo(0.0334f).Within(0.0001f), number.ToString());
        }

        Assert.That(Skill(gameConfiguration, SkillNumber.WingofStormAbsPowUp).MasterDefinition!.Rank, Is.EqualTo(8));
    }

    private static SkillEntry Entry(IContext context, GameConfiguration gameConfiguration, SkillNumber number, int level)
    {
        var entry = context.CreateNew<SkillEntry>();
        entry.Skill = Skill(gameConfiguration, number);
        entry.Level = level;
        return entry;
    }

    private static Skill Skill(GameConfiguration gameConfiguration, SkillNumber number)
        => gameConfiguration.Skills.First(s => s.Number == (short)number);

    private static byte[] Classes(GameConfiguration gameConfiguration, SkillNumber number)
        => Skill(gameConfiguration, number).QualifiedCharacters.Select(c => c.Number).ToArray();
}
