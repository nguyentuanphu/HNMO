// <copyright file="BotProgressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how bots get better.</summary>
[TestFixture]
internal sealed class BotProgressTests
{
    private const string Name = "Aa";

    private PlayerWorld _world = null!;
    private BotManager _manager = null!;
    private BotConfiguration _settings = null!;
    private Model.CharacterClass _knight = null!;

    /// <summary>Makes a world with knights.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._manager = new();
        this._settings = new();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = this._settings });
        this._world.PlugInManager.RegisterPlugIn<ICharacterLevelUpPlugIn, BotSkillProgressionPlugIn>();
        var map = (Model.GameMapDefinition)this._world.FirstMap.Definition;
        map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 100, X2 = 101, Y1 = 100, Y2 = 101, IsSpawnGate = true });
        this._knight = this.AddClass(4);
        this._knight.NextGenerationClass = this.AddClass(6);
        this._knight.NextGenerationClass.NextGenerationClass = this.AddClass(7);
        this._knight.NextGenerationClass.NextGenerationClass.IsMasterClass = true;
    }

    /// <summary>All leave, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._manager.StopAllAsync().ConfigureAwait(false);
        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>All points are spent by the build, and what was spent before counts.</summary>
    /// <param name="strength">The strength before. The character begins with 20.</param>
    /// <param name="expected">Strength, agility, vitality and energy afterwards.</param>
    /// <returns>The task.</returns>
    [TestCase(20, "82 46 28 24")]
    [TestCase(82, "120 62 33 27")]
    [TestCase(420, "420 88 41 31")]
    public async Task PointsAsync(int strength, string expected)
    {
        var bot = await this.SpawnAsync(50, 100, (Stats.BaseStrength, strength)).ConfigureAwait(false);
        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        Assert.That(GetStats(bot), Is.EqualTo(expected));
        Assert.That(bot.SelectedCharacter!.LevelUpPoints, Is.Zero);
        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        Assert.That(GetStats(bot), Is.EqualTo(expected));
    }

    /// <summary>With resets, the vitality has a limit. Without any stat which can take more, points are left.</summary>
    /// <param name="hasResets">Whether there are resets.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task VitalityAsync(bool hasResets)
    {
        if (hasResets)
        {
            this.AddResets(new() { RequiredLevel = 400 });
        }

        var target = BotBuild.GetVitalityTarget(Name);
        var bot = await this.SpawnAsync(50, 100_000).ConfigureAwait(false);
        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Attributes![Stats.BaseVitality], hasResets ? Is.EqualTo(target) : Is.EqualTo(8020).Within(1));
        Assert.That(bot.SelectedCharacter!.LevelUpPoints, Is.Zero);
    }

    /// <summary>Items which it can wear 20 levels later come first, as far as the half of all points is enough.</summary>
    /// <param name="dropLevel">The level of the item.</param>
    /// <param name="isWanted">Whether it prepares for it.</param>
    /// <returns>The task.</returns>
    [TestCase(70, true)]
    [TestCase(71, false)]
    public async Task GearAsync(int dropLevel, bool isWanted)
    {
        this.AddItem(0, dropLevel, EquipmentSlots.LeftHandSlot, (Stats.TotalAgilityRequirementValue, 0), (Stats.TotalEnergyRequirementValue, 60));
        var bot = await this.SpawnAsync(50, 1000).ConfigureAwait(false);
        var need = this.GetEnergyNeed(dropLevel);
        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        Assert.That(bot.Attributes![Stats.BaseEnergy], isWanted ? Is.EqualTo(need).And.GreaterThan(70) : Is.EqualTo(60));
    }

    /// <summary>Skills of scrolls and orbs are learned when the character is strong enough.</summary>
    /// <param name="problem">What prevents it.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase("level")]
    [TestCase("class")]
    [TestCase("skill class")]
    [TestCase("weapon")]
    [TestCase("inactive")]
    [TestCase("summon")]
    public async Task SkillsAsync(string? problem)
    {
        var item = this.AddItem(12, 10, problem == "weapon" ? EquipmentSlots.LeftHandSlot : null, (Stats.Level, problem == "level" ? 51 : 50));
        item.IsActive = problem != "inactive";
        item.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 41, SkillType = problem == "summon" ? SkillType.SummonMonster : SkillType.AreaSkillAutomaticHits };
        if (problem == "class")
        {
            item.QualifiedCharacters.Clear();
        }

        if (problem is null or "skill class")
        {
            item.Skill.QualifiedCharacters.Add(problem is null ? this._knight : this._knight.NextGenerationClass!);
        }

        var bot = await this.SpawnAsync(50).ConfigureAwait(false);
        await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
        await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
        Assert.That(bot.SkillList!.Skills.Select(x => (int)x.Skill!.Number), Is.EqualTo(problem is null ? new[] { 41 } : []));
    }

    /// <summary>The second class comes with level 200 and the third one with level 400.</summary>
    /// <param name="classNumber">The class before.</param>
    /// <param name="level">The level.</param>
    /// <param name="expected">The class afterwards.</param>
    /// <param name="problem">What prevents it.</param>
    /// <returns>The task.</returns>
    [TestCase(4, 199, 4)]
    [TestCase(4, 200, 6)]
    [TestCase(4, 400, 6)]
    [TestCase(6, 399, 6)]
    [TestCase(6, 400, 7)]
    [TestCase(7, 400, 7)]
    [TestCase(6, 400, 6, "no master levels")]
    [TestCase(4, 200, 4, "inactive")]
    public async Task EvolveAsync(int classNumber, int level, int expected, string? problem = null)
    {
        if (problem == "no master levels")
        {
            this._world.Leveling = new(new(400, 0, 95));
        }

        this._knight.NextGenerationClass!.IsActive = problem != "inactive";
        this._knight.NextGenerationClass.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.BaseLeadership), 25, true) { Id = Guid.NewGuid() });
        var bot = await this.SpawnAsync(level, 0, classNumber).ConfigureAwait(false);
        var isNew = expected != classNumber;
        Assert.That(await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false), Is.EqualTo(isNew));
        Assert.That((bot.SelectedCharacter!.CharacterClass!.Number, bot.AwaitsMasterRestart), Is.EqualTo(((byte)expected, isNew)));
        Assert.That(await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false), Is.False, "It has to come again first.");
        if (isNew && classNumber == 4)
        {
            Assert.That(bot.SelectedCharacter.Attributes.Single(x => x.Definition == Stats.BaseLeadership).Value, Is.EqualTo(25));
            Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.True);
            bot = this._manager.Bots.Single();
            Assert.That((bot.SelectedCharacter!.CharacterClass!.Number, bot.AwaitsMasterRestart), Is.EqualTo(((byte)6, false)));
        }
    }

    /// <summary>Master points go into one skill until the next rank is open.</summary>
    /// <param name="points">The points.</param>
    /// <param name="expected">The skills with their levels.</param>
    /// <param name="left">The points which are left.</param>
    /// <returns>The task.</returns>
    [TestCase(0, "", 0)]
    [TestCase(3, "300:3", 0)]
    [TestCase(10, "300:10", 0)]
    [TestCase(12, "300:12", 0)]
    [TestCase(25, "300:20 301:5", 0)]
    [TestCase(70, "300:20 301:20 302:20", 10)]
    public async Task MasterPointsAsync(int points, string expected, int left)
    {
        var root = new Model.MasterSkillRoot { Id = Guid.NewGuid() };
        foreach (var (number, rank) in new[] { (302, 2), (301, 1), (300, 1) })
        {
            var skill = new Model.Skill
            {
                Id = Guid.NewGuid(),
                Number = (short)number,
                SkillType = SkillType.PassiveBoost,
                MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), MaximumLevel = 20, MinimumLevel = 1, Rank = (byte)rank, Root = root, ValueFormula = "level" },
            };
            skill.QualifiedCharacters.Add(this._knight.NextGenerationClass!.NextGenerationClass!);
            this._world.Configuration.Skills.Add(skill);
        }

        var bot = await this.SpawnAsync(400, 0, 7).ConfigureAwait(false);
        bot.SelectedCharacter!.MasterLevelUpPoints = points;
        await BotMasterHandler.TrySpendMasterPointsAsync(bot).ConfigureAwait(false);
        Assert.That(string.Join(' ', bot.SkillList!.Skills.OrderBy(x => x.Skill!.Number).Select(x => $"{x.Skill!.Number}:{x.Level}")), Is.EqualTo(expected));
        Assert.That(bot.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(left));
    }

    /// <summary>When a bot can reset.</summary>
    /// <param name="level">Its level.</param>
    /// <param name="problem">What is special.</param>
    /// <param name="isExpected">Whether it can.</param>
    /// <returns>The task.</returns>
    [TestCase(100, null, true)]
    [TestCase(99, null, false)]
    [TestCase(100, "no resets", false)]
    [TestCase(100, "limit", false)]
    [TestCase(100, "no limit", true)]
    [TestCase(100, "poor", false)]
    [TestCase(100, "rich", true)]
    [TestCase(100, "no item", false)]
    [TestCase(100, "item", true)]
    public async Task ResetAsync(int level, string? problem, bool isExpected)
    {
        var jewel = this.AddItem(14, 0, null);
        if (problem != "no resets")
        {
            this.AddResets(new()
            {
                RequiredLevel = 100,
                RequiredMoney = 100,
                MultiplyRequiredMoneyByResetCount = true,
                ResetLimit = problem switch { "limit" => 2, "no limit" => 0, _ => 3 },
                PointsPerReset = 100,
                MoveHome = false,
                LogOut = true,
                RequiredResetItem = problem is "no item" or "item" ? jewel : null,
                ItemCostTiers = problem is "no item" or "item" ? [new() { RequiredItemAmount = 1 }] : [],
            });
        }

        this._settings.BotsPayResetCosts = problem is "poor" or "rich" or "no item" or "item";
        var bot = await this.SpawnAsync(level, 0, (Stats.Resets, 2), (Stats.BaseStrength, 300)).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(problem == "poor" ? 299 : 300), Is.True);
        if (problem == "item")
        {
            Assert.That(await bot.Inventory!.AddItemAsync(20, ModelBuilder.Item(jewel)).ConfigureAwait(false), Is.True);
        }

        Assert.That(BotResetHandler.IsResetDue(bot), Is.EqualTo(isExpected));
        Assert.That(await BotResetHandler.TryResetAsync(bot).ConfigureAwait(false), Is.EqualTo(isExpected));
        Assert.That((bot.Attributes![Stats.Resets], bot.Attributes[Stats.Level]), Is.EqualTo(isExpected ? (3f, 1f) : (2f, (float)level)));
        Assert.That(bot.Money, Is.EqualTo(problem is "rich" or "item" ? 0 : problem == "poor" ? 299 : 300));
        Assert.That(bot.Inventory!.Items, Is.Empty);
        Assert.That(this._manager.Bots, Is.EqualTo(new[] { bot }), "It stays in the world.");
        if (isExpected)
        {
            await this.PassUntilAsync(() => bot.SelectedCharacter!.LevelUpPoints == 0, 2).ConfigureAwait(false);
            Assert.That(bot.Attributes[Stats.BaseStrength], Is.EqualTo(206));
        }
    }

    /// <summary>It resets some minutes after it's possible, and catches up with everything else by itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NavigatorAsync()
    {
        this.AddResets(new() { RequiredLevel = 100, RequiredMoney = 0, PointsPerReset = 100, MoveHome = false });
        var bot = await this.SpawnAsync(100, 100).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.SelectedCharacter!.LevelUpPoints == 0, 5).ConfigureAwait(false);
        Assert.That(GetStats(bot), Is.EqualTo("82 46 28 24"));
        this._world.Clock.Shift += TimeSpan.FromSeconds(50);
        await this.PassAsync(3).ConfigureAwait(false);
        Assert.That(bot.Attributes![Stats.Resets], Is.Zero);
        this._world.Clock.Shift += TimeSpan.FromSeconds(550);
        await this.PassUntilAsync(() => bot.Attributes[Stats.Resets] > 0, 5).ConfigureAwait(false);
        Assert.That((bot.Attributes[Stats.Resets], bot.Attributes[Stats.Level]), Is.EqualTo((1f, 1f)));
        await this.PassUntilAsync(() => GetStats(bot) == "82 46 28 24", 5).ConfigureAwait(false);
        bot.SelectedCharacter!.LevelUpPoints = 100;
        await new BotSkillProgressionPlugIn().CharacterLeveledUpAsync(bot).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.SelectedCharacter.LevelUpPoints == 0, 2).ConfigureAwait(false);
        this._world.Clock.Shift += TimeSpan.FromMinutes(20);
        await this.PassAsync(3).ConfigureAwait(false);
        Assert.That(bot.Attributes[Stats.Resets], Is.EqualTo(1), "Its level is too low.");
    }

    /// <summary>A new class comes first; the points wait until the bot has come again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CatchUpAsync()
    {
        var bot = await this.SpawnAsync(200, 100).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.AwaitsMasterRestart, 5).ConfigureAwait(false);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(bot.SelectedCharacter!.LevelUpPoints, Is.EqualTo(100));
        Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.True);
        bot = this._manager.Bots.Single();
        await this.PassUntilAsync(() => bot.SelectedCharacter!.LevelUpPoints == 0, 5).ConfigureAwait(false);
        Assert.That((GetStats(bot), bot.AwaitsMasterRestart), Is.EqualTo(("82 46 28 24", false)));
    }

    /// <summary>Players spend their points themselves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 10;
        await new BotSkillProgressionPlugIn().CharacterLeveledUpAsync(player).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));
    }

    private static string GetStats(BotPlayer bot)
        => string.Join(' ', new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy }.Select(x => (int)bot.Attributes![x]));

    private Model.CharacterClass AddClass(byte number)
    {
        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, IsActive = true, HomeMap = this._world.FirstMap.Definition };
        foreach (var (stat, value, canGrow) in new[] { (Stats.Level, 1, false), (Stats.Resets, 0, false), (Stats.BaseStrength, 20, true), (Stats.BaseAgility, 20, true), (Stats.BaseVitality, 20, true), (Stats.BaseEnergy, 20, true) })
        {
            result.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(stat), value, canGrow) { Id = Guid.NewGuid() });
        }

        result.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.Configuration.CharacterClasses.Add(result);
        return result;
    }

    private Model.ItemDefinition AddItem(int group, int dropLevel, int? slot, params (AttributeDefinition Attribute, int Value)[] requirements)
    {
        var result = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = (byte)group, Number = 1, DropLevel = (byte)dropLevel, DropsFromMonsters = true, IsActive = true, Width = 1, Height = 1, Durability = 1, MaximumItemLevel = 15 };
        if (slot is { } number)
        {
            result.ItemSlot = new Model.ItemSlotType { Id = Guid.NewGuid() };
            result.ItemSlot.ItemSlots.Add(number);
        }

        foreach (var (attribute, value) in requirements)
        {
            result.Requirements.Add(ModelBuilder.Requirement(attribute, value));
        }

        foreach (var characterClass in this._world.Configuration.CharacterClasses)
        {
            result.QualifiedCharacters.Add(characterClass);
        }

        this._world.Configuration.Items.Add(result);
        return result;
    }

    private void AddResets(ResetConfiguration settings)
        => this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ResetFeaturePlugIn { Configuration = settings });

    private int GetEnergyNeed(int dropLevel) => 20 + (int)Math.Ceiling(60 * dropLevel * 0.04);

    private Task<BotPlayer> SpawnAsync(int level, int points = 0, params (AttributeDefinition Attribute, float Value)[] values) => this.SpawnAsync(level, points, 4, values);

    private async Task<BotPlayer> SpawnAsync(int level, int points, int classNumber, params (AttributeDefinition Attribute, float Value)[] values)
    {
        using (var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.IsBot) = ("bot0001", "-", true);
            var characterClass = this._world.Configuration.CharacterClasses.Single(x => x.Number == classNumber && x != this._world.Class);
            var character = this._world.Character();
            (character.Name, character.CharacterClass, character.LevelUpPoints) = (Name, characterClass, points);
            foreach (var stat in characterClass.StatAttributes)
            {
                var value = stat.Attribute == Stats.Level ? level : values.Where(x => x.Attribute == stat.Attribute).Select(x => x.Value).DefaultIfEmpty(stat.BaseValue).First();
                character.Attributes.Add(new Model.StatAttribute(stat.Attribute!, value) { Id = Guid.NewGuid() });
            }

            account.Characters.Add(character);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await this._manager.SpawnBotAsync(this._world, "bot0001").ConfigureAwait(false), Is.True);
        return this._manager.Bots.Single();
    }

    private async Task PassAsync(double seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            this._world.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }
    }

    private async Task PassUntilAsync(Func<bool> isDone, double seconds)
    {
        for (var i = 0; i < seconds * 10 && !isDone(); i++)
        {
            this._world.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }

        Assert.That(isDone(), Is.True);
    }
}
