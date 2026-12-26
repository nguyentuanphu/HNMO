// <copyright file="ClassicMonsterAndNewCharacterDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.Initialization.PlugIns.CharacterCreated;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for the lightning resistance of the monsters and the gifts of new characters on Classic 0.97d databases.
/// </summary>
[TestFixture]
public class ClassicMonsterAndNewCharacterDataTest
{
    private const short Phoenix = 77;
    private const short Shadow = 36;
    private const short Gorgon = 18;
    private const short GoldenTitan = 53;
    private const short WhiteWizard = 135;

    /// <summary>
    /// A new Classic database has no monster with water resistance; the values are the lightning resistances.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewClassicDatabaseIsCorrectAsync()
    {
        var (_, configuration) = await CreateAsync().ConfigureAwait(false);

        Assert.That(
            configuration.Monsters.Where(m => !float.IsNaN(MonsterValueChange.Get(m, MonsterValue.WaterResistance))).Select(m => m.Number),
            Is.Empty);
        Assert.That(Lightning(configuration, Phoenix), Is.EqualTo(35));
        Assert.That(Lightning(configuration, Shadow), Is.EqualTo(3));
        Assert.That(Monster(configuration, Gorgon).RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(150)));
        Assert.That(Monster(configuration, Phoenix).RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(150)));
        Assert.That(Monster(configuration, GoldenTitan).RespawnDelay, Is.EqualTo(TimeSpan.FromMinutes(10)));
        Assert.That(IsActive(configuration, typeof(AddManaRaysForMagicGladiator)), Is.False);
        Assert.That(IsActive(configuration, typeof(LearnSkillsByLevelPlugIn)), Is.False);
        Assert.That(AreGoldenMonstersActive(configuration), Is.True);
        Assert.That(configuration.Monsters.Single(m => m.Number == WhiteWizard).IsActive, Is.False, "other monsters without a known version stay off");
    }

    /// <summary>
    /// The updates correct an existing Classic database; what the host changed is kept, and a second run changes nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdatesCorrectAnExistingDatabaseAsync()
    {
        var (provider, configuration) = await CreateAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        foreach (var change in LightningResistanceUpdatePlugIn097d.WaterResistances)
        {
            if (configuration.Monsters.FirstOrDefault(m => m.Number == change.Monster) is { } monster)
            {
                MonsterValueChange.Set(monster, MonsterValue.LightningResistance, float.NaN, context, configuration);
                MonsterValueChange.Set(monster, MonsterValue.WaterResistance, change.Old, context, configuration);
            }
        }

        const short changedByHost = 38;
        const short lightningByHost = 39;
        MonsterValueChange.Set(Monster(configuration, changedByHost), MonsterValue.WaterResistance, 99, context, configuration);
        MonsterValueChange.Set(Monster(configuration, lightningByHost), MonsterValue.LightningResistance, 77, context, configuration);
        configuration.PlugInConfigurations.Single(c => c.TypeId == typeof(AddManaRaysForMagicGladiator).GUID).IsActive = true;
        var learnByLevel = PlugInOf(configuration, typeof(LearnSkillsByLevelPlugIn));
        learnByLevel.IsActive = true;
        foreach (var monster in configuration.Monsters.Where(m => m.Number is 78 or >= 80 and <= 83))
        {
            monster.IsActive = false;
        }

        for (var i = 0; i < 2; i++)
        {
            await new LightningResistanceUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new NewerSkillsUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new GoldenMonstersUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        Assert.That(learnByLevel.IsActive, Is.False);
        Assert.That(AreGoldenMonstersActive(configuration), Is.True);

        Assert.That(Lightning(configuration, Phoenix), Is.EqualTo(35));
        Assert.That(MonsterValueChange.Get(Monster(configuration, Phoenix), MonsterValue.WaterResistance), Is.NaN);
        Assert.That(MonsterValueChange.Get(Monster(configuration, changedByHost), MonsterValue.WaterResistance), Is.EqualTo(99));
        Assert.That(Lightning(configuration, changedByHost), Is.NaN);
        Assert.That(Lightning(configuration, lightningByHost), Is.EqualTo(77));
        Assert.That(IsActive(configuration, typeof(AddManaRaysForMagicGladiator)), Is.False);
    }

    /// <summary>
    /// Gorgon and Dark Phoenix get their respawn time in an existing database, but not where the host changed it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RespawnTimesAreCorrectedAsync()
    {
        var (provider, configuration) = await CreateAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        Monster(configuration, Gorgon).RespawnDelay = TimeSpan.FromSeconds(10);
        Monster(configuration, Phoenix).RespawnDelay = TimeSpan.FromSeconds(60);

        await new RespawnUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(Monster(configuration, Gorgon).RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(150)));
        Assert.That(Monster(configuration, Phoenix).RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(60)), "changed by the host");
        Assert.That(new RespawnUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
    }

    /// <summary>
    /// A database without a saved configuration of the plug-in gets one, because a plug-in without configuration is active.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingPlugInConfigurationIsAddedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();

        await new NewerSkillsUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(configuration.PlugInConfigurations, Has.Count.EqualTo(2));
        Assert.That(IsActive(configuration, typeof(AddManaRaysForMagicGladiator)), Is.False);
        Assert.That(IsActive(configuration, typeof(LearnSkillsByLevelPlugIn)), Is.False);
    }

    /// <summary>
    /// The skills by level are only switched off while the list is still the default one, also when the admin panel saved it with
    /// its reference markers; a list the host changed is kept.
    /// </summary>
    /// <param name="hostChanged">Whether the host changed the list.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SkillsByLevelOfTheHostAreKeptAsync(bool hostChanged)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var plugInConfiguration = context.CreateNew<PlugInConfiguration>();
        plugInConfiguration.TypeId = typeof(LearnSkillsByLevelPlugIn).GUID;
        plugInConfiguration.IsActive = true;
        var settings = LearnSkillsByLevelPlugInConfiguration.CreateDefault();
        if (hostChanged)
        {
            settings.Skills.First().MinimumLevel = 90;
        }

        plugInConfiguration.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(
            settings,
            new System.Text.Json.JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.Preserve });
        Assert.That(plugInConfiguration.CustomConfiguration, Does.Contain("$values"));
        configuration.PlugInConfigurations.Add(plugInConfiguration);

        await new NewerSkillsUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(plugInConfiguration.IsActive, Is.EqualTo(hostChanged));
    }

    /// <summary>
    /// No skill which is newer than Classic is given: not to new characters and not by the trial quests, in a new database and
    /// in an existing one. The quests stay, and a skill the host put there is kept.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewerSkillsAreNotGivenAsync()
    {
        Type[] gifts = [typeof(AddCrescentMoonSlashForDarkKnight), typeof(AddStarfallForFairyElf), typeof(AddSpiralSlashForMagicGladiator)];
        var (provider, configuration) = await CreateAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var quests = configuration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup).ToList();
        AssertNothingIsGiven();

        var trials = HnmoTrialQuestsInitializer.Trials.Select(t => configuration.Skills.Single(s => s.Number == (short)t.Skill)).ToList();
        foreach (var quest in quests)
        {
            quest.MinimumCharacterLevel = HnmoSkillsInitializer.LevelOfSkillD;
            AddSkill(quest, trials[0]);
        }

        foreach (var gift in gifts)
        {
            PlugInOf(configuration, gift).IsActive = true;
        }

        var ofTheHost = quests[0];
        ofTheHost.Rewards.Single().SkillReward = configuration.Skills.First(s => !trials.Contains(s));
        for (var i = 0; i < 2; i++)
        {
            await new TrialQuestsUpdatePlugIn097d().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        Assert.That(ofTheHost.Rewards, Has.Count.EqualTo(1));
        Assert.That(ofTheHost.MinimumCharacterLevel, Is.EqualTo(HnmoSkillsInitializer.LevelOfSkillD));
        quests.Remove(ofTheHost);
        AssertNothingIsGiven();

        void AssertNothingIsGiven()
        {
            Assert.That(gifts.Select(g => IsActive(configuration, g)), Is.All.False);
            Assert.That(quests, Is.Not.Empty);
            Assert.That(quests.SelectMany(q => q.Rewards), Is.Empty);
            Assert.That(quests.Select(q => q.MinimumCharacterLevel), Is.All.GreaterThan(1000));
        }

        void AddSkill(QuestDefinition quest, Skill skill)
        {
            var reward = context.CreateNew<QuestReward>();
            reward.RewardType = QuestRewardType.Skill;
            reward.Value = 1;
            reward.SkillReward = skill;
            quest.Rewards.Add(reward);
        }
    }

    /// <summary>
    /// The updates are for Classic only.
    /// </summary>
    [Test]
    public void TheUpdatesAreForClassic()
    {
        Assert.That(new LightningResistanceUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
        Assert.That(new GoldenMonstersUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
        Assert.That(new NewerSkillsUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
        Assert.That(new TrialQuestsUpdatePlugIn097d().DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
    }

    private static MonsterDefinition Monster(GameConfiguration configuration, short number) => configuration.Monsters.Single(m => m.Number == number);

    private static float Lightning(GameConfiguration configuration, short number) => MonsterValueChange.Get(Monster(configuration, number), MonsterValue.LightningResistance);


    private static PlugInConfiguration PlugInOf(GameConfiguration configuration, Type type) => configuration.PlugInConfigurations.Single(c => c.TypeId == type.GUID);

    private static bool IsActive(GameConfiguration configuration, Type type) => PlugInOf(configuration, type).IsActive;

    private static bool AreGoldenMonstersActive(GameConfiguration configuration) => new short[] { 78, 80, 81, 82, 83 }.All(n => Monster(configuration, n).IsActive);

    private static async Task<(InMemoryPersistenceContextProvider Provider, GameConfiguration Configuration)> CreateAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        return (provider, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
