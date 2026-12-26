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
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how bots get better.</summary>
[TestFixture]
internal sealed class BotProgressTests : BotProgressTestBase
{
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
            this.World.Leveling = new(new(400, 0, 95));
        }

        this.Knight.NextGenerationClass!.IsActive = problem != "inactive";
        this.Knight.NextGenerationClass.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.BaseLeadership), 25, true) { Id = Guid.NewGuid() });
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Inner, provider.Root) = (this.World.PersistenceContextProvider, provider);
        this.World.PersistenceContextProvider = proxy;
        var bot = await this.SpawnAsync(level, 0, classNumber).ConfigureAwait(false);
        var isNew = expected != classNumber;
        provider.Log.Clear();
        Assert.That(await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false), Is.EqualTo(isNew));
        Assert.That(provider.Log.Contains(nameof(IContext.SaveChangesAsync)), Is.EqualTo(isNew));
        Assert.That((bot.SelectedCharacter!.CharacterClass!.Number, bot.AwaitsMasterRestart), Is.EqualTo(((byte)expected, isNew)));
        Assert.That(await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false), Is.False, "It has to come again first.");
        using (var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var stored = (await context.GetAccountByLoginNameAsync("bot0001").ConfigureAwait(false))!.Characters.Single();
            Assert.That(stored.CharacterClass!.Number, Is.EqualTo(expected), "It's saved at once.");
        }

        if (isNew && classNumber == 4)
        {
            Assert.That(bot.SelectedCharacter.Attributes.Single(x => x.Definition == Stats.BaseLeadership).Value, Is.EqualTo(25));
            Assert.That(await this.Manager.RestartBotAsync(this.World, bot).ConfigureAwait(false), Is.True);
            bot = this.Manager.Bots.Single();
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
            skill.QualifiedCharacters.Add(this.Knight.NextGenerationClass!.NextGenerationClass!);
            this.World.Configuration.Skills.Add(skill);
        }

        var bot = await this.SpawnAsync(400, 0, 7).ConfigureAwait(false);
        bot.SelectedCharacter!.MasterLevelUpPoints = points;
        await BotMasterHandler.TrySpendMasterPointsAsync(bot).ConfigureAwait(false);
        Assert.That(string.Join(' ', bot.SkillList!.Skills.OrderBy(x => x.Skill!.Number).Select(x => $"{x.Skill!.Number}:{x.Level}")), Is.EqualTo(expected));
        Assert.That(bot.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(left));
    }

    /// <summary>A skill which has been begun comes first until it has ten levels, also if another one is of a lower rank.</summary>
    /// <param name="level">Its level before.</param>
    /// <param name="points">The points.</param>
    /// <param name="expected">The skills with their levels.</param>
    /// <returns>The task.</returns>
    [TestCase(1, 3, "302:4")]
    [TestCase(8, 3, "300:1 302:10")]
    [TestCase(10, 3, "300:3 302:10")]
    public async Task BegunSkillAsync(int level, int points, string expected)
    {
        var root = new Model.MasterSkillRoot { Id = Guid.NewGuid() };
        foreach (var number in new short[] { 300, 302 })
        {
            var skill = new Model.Skill
            {
                Id = Guid.NewGuid(),
                Number = number,
                SkillType = SkillType.PassiveBoost,
                MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), MaximumLevel = 20, MinimumLevel = 1, Rank = 1, Root = root, ValueFormula = "level" },
            };
            skill.QualifiedCharacters.Add(this.Knight.NextGenerationClass!.NextGenerationClass!);
            this.World.Configuration.Skills.Add(skill);
        }

        var bot = await this.SpawnAsync(400, 0, 7).ConfigureAwait(false);
        bot.SkillList!.Learn(this.World.Configuration.Skills.Single(x => x.Number == 302), level);
        bot.SelectedCharacter!.MasterLevelUpPoints = points;
        BotSkillProgressionPlugIn.CatchUpPendingProgress(bot);
        await this.PassUntilAsync(() => bot.SelectedCharacter.MasterLevelUpPoints == 0, 5).ConfigureAwait(false);
        Assert.That(string.Join(' ', bot.SkillList.Skills.OrderBy(x => x.Skill!.Number).Select(x => $"{x.Skill!.Number}:{x.Level}")), Is.EqualTo(expected));
    }

    /// <summary>A stat which begins above its limit can't take anything.</summary>
    /// <param name="maximum">The limit.</param>
    /// <param name="expected">What it can take.</param>
    [TestCase(10, 0)]
    [TestCase(20, 0)]
    [TestCase(25, 5)]
    public void Capacity(int maximum, int expected)
    {
        var attribute = new Model.AttributeDefinition { Id = Stats.BaseEnergy.Id, MaximumValue = maximum };
        Assert.That(BotProgression.GetCapacity(Name, new Model.StatAttributeDefinition(attribute, 20, true), true), Is.EqualTo(expected));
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
    [TestCase(100, "limit 1", false)]
    [TestCase(100, "no limit", true)]
    [TestCase(100, "poor", false)]
    [TestCase(100, "rich", true)]
    [TestCase(100, "no item", false)]
    [TestCase(100, "item", true)]
    [TestCase(100, "free without item", true)]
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
                ResetLimit = problem switch { "limit" => 2, "limit 1" => 1, "no limit" => 0, _ => 3 },
                PointsPerReset = 100,
                MoveHome = false,
                LogOut = true,
                RequiredResetItem = problem is "no item" or "item" or "free without item" ? jewel : null,
                ItemCostTiers = problem is "no item" or "item" or "free without item" ? [new() { RequiredItemAmount = 1 }] : [],
            });
        }

        this.Settings.BotsPayResetCosts = problem is "poor" or "rich" or "no item" or "item";
        var bot = await this.SpawnAsync(level, 0, (Stats.Resets, 2), (Stats.BaseStrength, 300)).ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(problem == "poor" ? 299 : 300), Is.True);
        if (problem == "item")
        {
            Assert.That(await bot.Inventory!.AddItemAsync(20, ModelBuilder.Item(jewel)).ConfigureAwait(false), Is.True);
        }

        Assert.That(BotResetHandler.IsResetDue(bot), Is.EqualTo(isExpected));
        Assert.That(await BotResetHandler.TryResetAsync(bot).ConfigureAwait(false), Is.EqualTo(isExpected));
        Assert.That((bot.Attributes![Stats.Resets], bot.Attributes[Stats.Level]), Is.EqualTo(isExpected ? (3f, 10f) : (2f, (float)level)));
        Assert.That(bot.Money, Is.EqualTo(problem is "rich" or "item" ? 0 : problem == "poor" ? 299 : 300));
        Assert.That(bot.Inventory!.Items, Is.Empty);
        Assert.That(this.Manager.Bots, Is.EqualTo(new[] { bot }), "It stays in the world.");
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
        this.World.Clock.Shift += TimeSpan.FromSeconds(50);
        await this.PassAsync(3).ConfigureAwait(false);
        Assert.That(bot.Attributes![Stats.Resets], Is.Zero);
        this.World.Clock.Shift += TimeSpan.FromSeconds(550);
        await this.PassUntilAsync(() => bot.Attributes[Stats.Resets] > 0, 5).ConfigureAwait(false);
        Assert.That((bot.Attributes[Stats.Resets], bot.Attributes[Stats.Level]), Is.EqualTo((1f, 10f)));
        await this.PassUntilAsync(() => GetStats(bot) == "82 46 28 24", 5).ConfigureAwait(false);
        bot.SelectedCharacter!.LevelUpPoints = 100;
        await new BotSkillProgressionPlugIn().CharacterLeveledUpAsync(bot).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.SelectedCharacter.LevelUpPoints == 0, 2).ConfigureAwait(false);
        this.World.Clock.Shift += TimeSpan.FromMinutes(20);
        await this.PassAsync(3).ConfigureAwait(false);
        Assert.That(bot.Attributes[Stats.Resets], Is.EqualTo(1), "Its level is too low.");
    }

    /// <summary>If a bot loses reset eligibility before its scheduled delay expires, the next eligibility starts a fresh delay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public Task ResetTimerClearsWhenNoLongerDueAsync()
    {
        return RunAsync().WaitAsync(TimeSpan.FromSeconds(20));

        async Task RunAsync()
        {
            this.Settings.BotsPayResetCosts = true;
            this.AddResets(new() { RequiredLevel = 100, RequiredMoney = 1000, PointsPerReset = 100, MoveHome = false });
            var bot = await this.SpawnAsync(100, 0).ConfigureAwait(false);
            Assert.That(bot.TryAddMoney(1000), Is.True);
            await this.PassAsync(5).ConfigureAwait(false);
            Assert.That(bot.TryRemoveMoney(1000), Is.True);
            await this.PassAsync(1).ConfigureAwait(false);
            this.World.Clock.Shift += TimeSpan.FromMinutes(15);
            Assert.That(bot.TryAddMoney(1000), Is.True);
            await this.PassAsync(5).ConfigureAwait(false);
            Assert.That(bot.Attributes![Stats.Resets], Is.Zero, "A fresh 60..600s timer must start instead of firing an old expired one.");
        }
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
        Assert.That(await this.Manager.RestartBotAsync(this.World, bot).ConfigureAwait(false), Is.True);
        bot = this.Manager.Bots.Single();
        await this.PassUntilAsync(() => bot.SelectedCharacter!.LevelUpPoints == 0, 5).ConfigureAwait(false);
        Assert.That((GetStats(bot), bot.AwaitsMasterRestart), Is.EqualTo(("82 46 28 24", false)));
    }

    /// <summary>Players spend their points themselves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerAsync()
    {
        var (player, _) = await this.World.EnterAsync().ConfigureAwait(false);
        await using var gone = player.ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 10;
        await new BotSkillProgressionPlugIn().CharacterLeveledUpAsync(player).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(10));
    }

    /// <summary>No point goes into a stat which the class doesn't have.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingStatAsync()
    {
        this.Knight.StatAttributes.Remove(this.Knight.StatAttributes.Single(x => x.Attribute == Stats.BaseEnergy));
        var bot = await this.SpawnAsync(50, 100).ConfigureAwait(false);
        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        Assert.That(new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality }.Sum(x => bot.Attributes![x]), Is.EqualTo(160));
        Assert.That((bot.Attributes![Stats.BaseEnergy], bot.SelectedCharacter!.LevelUpPoints), Is.EqualTo((0f, 0)));
    }

    private static string GetStats(BotPlayer bot)
        => string.Join(' ', new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy }.Select(x => (int)bot.Attributes![x]));

    private int GetEnergyNeed(int dropLevel) => 20 + (int)Math.Ceiling(60 * dropLevel * 0.04);
}
