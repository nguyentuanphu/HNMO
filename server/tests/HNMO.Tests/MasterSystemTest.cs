// <copyright file="MasterSystemTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests the master level system.
/// </summary>
[TestFixture]
public class MasterSystemTest
{
    /// <summary>
    /// The master skill roots by their number. Like in the configuration, all skills of a root share the same instance.
    /// </summary>
    private readonly Dictionary<byte, MasterSkillRoot> _roots = [];

    private readonly int _skillIdRank1 = 1;
    private readonly int _skillIdRank2 = 2;
    private readonly int _skillIdRank3 = 3;

    private Player _player = null!;
    private Skill _skillRank1 = null!;
    private Skill _skillRank2 = null!;
    private Skill _skillRank3 = null!;
    private AddMasterPointAction _addAction = null!;

    /// <summary>
    /// Setups the test data.
    /// </summary>
    [SetUp]
    public async Task SetupAsync()
    {
        this._roots.Clear();
        this._player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var context = this._player.GameContext;
        this._skillRank1 = this.CreateSkill(1, 1, 1, null, this._player.SelectedCharacter!.CharacterClass!);
        this._skillRank2 = this.CreateSkill(2, 2, 1, null, this._player.SelectedCharacter!.CharacterClass!);
        this._skillRank3 = this.CreateSkill((short)this._skillIdRank3, 3, 1, null, this._player.SelectedCharacter!.CharacterClass!);
        this._skillRank3.MasterDefinition!.MinimumLevel = 10;
        context.Configuration.Skills.Add(this._skillRank1);
        context.Configuration.Skills.Add(this._skillRank2);
        context.Configuration.Skills.Add(this._skillRank3);
        this._addAction = new AddMasterPointAction();
    }

    /// <summary>
    /// Tests if the adding of master points failes because of insufficient level up points.
    /// </summary>
    [Test]
    public async Task FailedInsufficientLevelUpPointsAsync()
    {
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter!.LearnedSkills, Is.Empty);
    }

    /// <summary>
    /// Tests if the adding of master points succeeds.
    /// </summary>
    [Test]
    public async Task SucceededAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 1;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Is.Not.Empty);
    }

    /// <summary>
    /// Tests if the adding of master points fails because of an insufficient reached skill rank.
    /// </summary>
    [Test]
    public async Task RankNotSufficientAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 1;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Is.Empty);
    }

    /// <summary>
    /// Tests if the adding of master points fails because the skill of the previous rank does not have the required level 10.
    /// </summary>
    [Test]
    public async Task PreviousRankTooLowLevelAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 9;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(1));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.First().Skill, Is.SameAs(this._skillRank1));
    }

    /// <summary>
    /// Tests if the adding of master points succeeds because the skill of the previous rank has the required level 10.
    /// </summary>
    [Test]
    public async Task PreviousRankEnoughLevelsAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(2));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank1), Is.True);
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank2), Is.True);
    }

    /// <summary>
    /// Tests if the adding of master points succeeds when a skill has a minium level of 10 and the character has enough master points.
    /// </summary>
    [Test]
    public async Task MinimumLevel10WithEnoughPointsAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.Last().Level = 10;
        this._player.SelectedCharacter.MasterLevelUpPoints = 10;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank3).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(3));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank3), Is.True);
    }

    /// <summary>
    /// Tests if the adding of master points succeeds when a skill has a minimum level of 10 and the character has not enough master points.
    /// </summary>
    [Test]
    public async Task MinimumLevel10WithoutEnoughPointsAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.Last().Level = 10;
        this._player.SelectedCharacter.MasterLevelUpPoints = 9;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank3).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(2));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank3), Is.False);
    }

    /// <summary>
    /// Tests if adding a point to a new skill results in the skill having level 1.
    /// </summary>
    [Test]
    public async Task AddedSkillGotLevelAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 1;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills.First().Level, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests if adding a point to a skill increases its level by one.
    /// </summary>
    [Test]
    public async Task AddLevelToLearnedSkillAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills.First().Level, Is.EqualTo(2));
    }

    /// <summary>
    /// Tests if adding a point to a new skill fails because the required skill is not learned yet.
    /// </summary>
    [Test]
    public async Task RequiredSkillNotLearnedAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;

        this._skillRank2.MasterDefinition!.RequiredMasterSkills.Add(this.CreateSkill(4, 1, 2, null, this._player.SelectedCharacter.CharacterClass!));
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(1));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank2), Is.False);
    }

    /// <summary>
    /// Tests if adding a point to a new skill not fails because the required skill has been learned.
    /// </summary>
    [Test]
    public async Task RequiredSkillLearnedAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;
        this._skillRank2.MasterDefinition!.RequiredMasterSkills.Add(this._skillRank1);
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills, Has.Count.EqualTo(2));
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank2), Is.True);
    }

    /// <summary>
    /// Tests if a required skill which the character class can't learn doesn't block learning.
    /// </summary>
    [Test]
    public async Task RequiredSkillOfOtherClassIgnoredAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 2;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 10;
        this._skillRank2.MasterDefinition!.RequiredMasterSkills.Add(this.CreateSkill(4, 1, 2, null, new CharacterClass()));
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills.Any(l => l.Skill == this._skillRank2), Is.True);
    }

    /// <summary>
    /// Tests if adding master points decreases the available master points.
    /// </summary>
    [Test]
    public async Task MasterLevelUpPointDecreasedWhenLearnedAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 1;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(0));
    }

    /// <summary>
    /// Tests if a failed adding of master points does not decrease the available master points.
    /// </summary>
    [Test]
    public async Task MasterLevelUpPointNotDecreasedWhenNotLearnedAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 1;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank2).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests if the adding of master points fails when the maximum level (20) of a skill has been reached.
    /// </summary>
    [Test]
    public async Task MasterLevelMaximumReachedAsync()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 3;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        this._player.SelectedCharacter.LearnedSkills.First().Level = 19;
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter.LearnedSkills.First().Level, Is.EqualTo(20));
        Assert.That(this._player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that master skills sharing a formula with different maximum levels compute both value and display value
    /// in both evaluation orders across Season 6.3, Season 9, and Arena (Classic 0.97d has no master skills).
    /// </summary>
    /// <param name="shortSkillFirst">Whether the 10-level skill is evaluated before the 20-level skill.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SharedFormulaWithDifferentMaximumLevelsEvaluatesBothOrdersAsync(bool shortSkillFirst)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var skill353 = config.Skills.First(s => s.Number == 353);
        var skill536 = config.Skills.First(s => s.Number == 536);

        var entry353 = new SkillEntry { Skill = skill353, Level = 10 };
        var entry536 = new SkillEntry { Skill = skill536, Level = 20 };

        // Also exercise a distinct formula string with 10-level vs 20-level bounds so the cache order is tested fresh.
        var freshFormula = $"({skill353.MasterDefinition!.ValueFormula}) + 0";
        var freshDef10 = new Mock<MasterSkillDefinition>();
        freshDef10.SetupAllProperties();
        freshDef10.Object.MaximumLevel = 10;
        freshDef10.Object.ValueFormula = freshFormula;
        freshDef10.Object.DisplayValueFormula = freshFormula;
        var freshSkill10 = new Mock<Skill>();
        freshSkill10.SetupAllProperties();
        freshSkill10.Object.MasterDefinition = freshDef10.Object;

        var freshDef20 = new Mock<MasterSkillDefinition>();
        freshDef20.SetupAllProperties();
        freshDef20.Object.MaximumLevel = 20;
        freshDef20.Object.ValueFormula = freshFormula;
        freshDef20.Object.DisplayValueFormula = freshFormula;
        var freshSkill20 = new Mock<Skill>();
        freshSkill20.SetupAllProperties();
        freshSkill20.Object.MasterDefinition = freshDef20.Object;

        var freshEntry10 = new SkillEntry { Skill = freshSkill10.Object, Level = 10 };
        var freshEntry20 = new SkillEntry { Skill = freshSkill20.Object, Level = 20 };

        if (shortSkillFirst)
        {
            Assert.That(entry353.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(entry353.CalculateDisplayValue(), Is.GreaterThan(0f));
            Assert.That(entry536.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(entry536.CalculateDisplayValue(), Is.GreaterThan(0f));

            Assert.That(freshEntry10.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry10.CalculateDisplayValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry20.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry20.CalculateDisplayValue(), Is.GreaterThan(0f));
        }
        else
        {
            Assert.That(entry536.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(entry536.CalculateDisplayValue(), Is.GreaterThan(0f));
            Assert.That(entry353.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(entry353.CalculateDisplayValue(), Is.GreaterThan(0f));

            Assert.That(freshEntry20.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry20.CalculateDisplayValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry10.CalculateValue(), Is.GreaterThan(0f));
            Assert.That(freshEntry10.CalculateDisplayValue(), Is.GreaterThan(0f));
        }
    }

    /// <summary>
    /// Verifies that a character with a master skill above level 10 enters the game and adding a point above level 10
    /// deducts from <see cref="Character.MasterLevelUpPoints"/> exactly once.
    /// </summary>
    [Test]
    public async Task CharacterWithMasterSkillAboveLevelTenAddsPointOnceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var skill353 = config.Skills.First(s => s.Number == 353);
        var skill536 = config.Skills.First(s => s.Number == 536);
        _ = new SkillEntry { Skill = skill353, Level = 10 }.CalculateValue();

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Skills.Add(skill536);
        player.SelectedCharacter!.CharacterClass = skill536.QualifiedCharacters.First();
        player.SelectedCharacter.MasterLevelUpPoints = 2;

        var entry = player.PersistenceContext.CreateNew<SkillEntry>();
        entry.Skill = skill536;
        entry.Level = 15;
        await player.SkillList!.AddLearnedSkillAsync(skill536).ConfigureAwait(false);
        var added = player.SkillList.GetSkill(536)!;
        added.Level = 15;

        await this._addAction.AddMasterPointAsync(player, 536).ConfigureAwait(false);

        Assert.That(added.Level, Is.EqualTo(16));
        Assert.That(player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(1));
        Assert.That(added.CalculateValue(), Is.GreaterThan(0f));
        Assert.That(added.CalculateDisplayValue(), Is.GreaterThan(0f));
    }

    /// <summary>
    /// Verifies that if an exception is thrown while adding a master point,
    /// both the skill level and <see cref="Character.MasterLevelUpPoints"/> remain unchanged.
    /// </summary>
    [Test]
    public void AddMasterPointLeavesLevelAndPointsUnchangedOnThrow()
    {
        this._player.SelectedCharacter!.MasterLevelUpPoints = 3;
        var throwingPowerUps = new Mock<ICollection<HNMO.DataModel.Attributes.PowerUpDefinition>>();
        throwingPowerUps.Setup(p => p.Count).Returns(1);
        throwingPowerUps.Setup(p => p.GetEnumerator()).Throws(new InvalidOperationException("power-up failure"));
        Mock.Get(this._skillRank1.MasterDefinition!).SetupGet(m => m.PassivePowerUps).Returns(throwingPowerUps.Object);

        Assert.ThrowsAsync<InvalidOperationException>(
            async () => await this._addAction.AddMasterPointAsync(this._player, (ushort)this._skillIdRank1).ConfigureAwait(false));

        Assert.That(this._player.SelectedCharacter.LearnedSkills.First().Level, Is.EqualTo(0));
        Assert.That(this._player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(3));
    }

    private MasterSkillRoot GetRoot(byte rootId)
    {
        if (!this._roots.TryGetValue(rootId, out var root))
        {
            root = new MasterSkillRoot();
            this._roots.Add(rootId, root);
        }

        return root;
    }

    private Skill CreateSkill(short id, byte rank, byte rootId, Skill? requiredSkill, CharacterClass charClass)
    {
        var masterDef = new Mock<MasterSkillDefinition>();
        masterDef.SetupAllProperties();
        masterDef.Object.Rank = rank;
        masterDef.Object.MaximumLevel = 20;
        masterDef.Object.MinimumLevel = 1;
        masterDef.Object.Root = this.GetRoot(rootId);
        masterDef.Setup(m => m.RequiredMasterSkills).Returns(new List<Skill>());
        if (requiredSkill != null)
        {
            masterDef.Object.RequiredMasterSkills.Add(requiredSkill);
        }

        var skill = new Mock<Skill>();
        skill.SetupAllProperties();
        skill.Object.Number = id;
        skill.Setup(s => s.QualifiedCharacters).Returns(new List<CharacterClass>());
        skill.Object.QualifiedCharacters.Add(charClass);
        skill.Object.MasterDefinition = masterDef.Object;

        return skill.Object;
    }
}