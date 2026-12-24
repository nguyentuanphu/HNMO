// <copyright file="BotProgressTestBase.cs" company="HNMO">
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

/// <summary>Lets a bot live in a world where time only passes when a test says so.</summary>
internal abstract class BotProgressTestBase
{
    /// <summary>The name of the bot.</summary>
    protected const string Name = "Aa";

    /// <summary>Gets the game.</summary>
    protected PlayerWorld World { get; private set; } = null!;

    /// <summary>Gets what knows the bots.</summary>
    protected BotManager Manager { get; private set; } = null!;

    /// <summary>Gets the settings of the bots.</summary>
    protected BotConfiguration Settings { get; private set; } = null!;

    /// <summary>Gets the class of the bots, which has two later ones.</summary>
    protected Model.CharacterClass Knight { get; private set; } = null!;

    /// <summary>Makes a world with knights.</summary>
    [SetUp]
    public void SetUp()
    {
        this.World = new();
        this.Manager = new();
        this.Settings = new();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = this.Settings });
        this.World.PlugInManager.RegisterPlugIn<ICharacterLevelUpPlugIn, BotSkillProgressionPlugIn>();
        var map = (Model.GameMapDefinition)this.World.FirstMap.Definition;
        map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 100, X2 = 101, Y1 = 100, Y2 = 101, IsSpawnGate = true });
        this.Knight = this.AddClass(4);
        this.Knight.NextGenerationClass = this.AddClass(6);
        this.Knight.NextGenerationClass.NextGenerationClass = this.AddClass(7);
        this.Knight.NextGenerationClass.NextGenerationClass.IsMasterClass = true;
    }

    /// <summary>All leave, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this.Manager.StopAllAsync().ConfigureAwait(false);
        this.World.Clock.Advance(10_000);
        Assert.That(() => this.World.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Adds a class.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The class.</returns>
    protected Model.CharacterClass AddClass(byte number)
    {
        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, IsActive = true, HomeMap = this.World.FirstMap.Definition };
        foreach (var (stat, value, canGrow) in new[] { (Stats.Level, 1, false), (Stats.Resets, 0, false), (Stats.BaseStrength, 20, true), (Stats.BaseAgility, 20, true), (Stats.BaseVitality, 20, true), (Stats.BaseEnergy, 20, true) })
        {
            result.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(stat), value, canGrow) { Id = Guid.NewGuid() });
        }

        result.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Configuration.CharacterClasses.Add(result);
        return result;
    }

    /// <summary>Adds a kind of item which all classes can use.</summary>
    /// <param name="group">The group.</param>
    /// <param name="dropLevel">The drop level.</param>
    /// <param name="slot">Where it's worn, if at all.</param>
    /// <param name="requirements">What it needs.</param>
    /// <returns>The kind of item.</returns>
    protected Model.ItemDefinition AddItem(int group, int dropLevel, int? slot, params (AttributeDefinition Attribute, int Value)[] requirements)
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

        foreach (var characterClass in this.World.Configuration.CharacterClasses)
        {
            result.QualifiedCharacters.Add(characterClass);
        }

        this.World.Configuration.Items.Add(result);
        return result;
    }

    /// <summary>Adds the feature of resets.</summary>
    /// <param name="settings">Its settings.</param>
    protected void AddResets(ResetConfiguration settings)
        => this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ResetFeaturePlugIn { Configuration = settings });

    /// <summary>Brings a knight into the world.</summary>
    /// <param name="level">Its level.</param>
    /// <param name="points">Its free points.</param>
    /// <param name="values">Its other values.</param>
    /// <returns>The bot.</returns>
    protected Task<BotPlayer> SpawnAsync(int level, int points = 0, params (AttributeDefinition Attribute, float Value)[] values) => this.SpawnAsync(level, points, 4, values);

    /// <summary>Brings a bot into the world.</summary>
    /// <param name="level">Its level.</param>
    /// <param name="points">Its free points.</param>
    /// <param name="classNumber">Its class.</param>
    /// <param name="values">Its other values.</param>
    /// <returns>The bot.</returns>
    protected async Task<BotPlayer> SpawnAsync(int level, int points, int classNumber, params (AttributeDefinition Attribute, float Value)[] values)
    {
        using (var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.IsBot) = ("bot0001", "-", true);
            var characterClass = this.World.Configuration.CharacterClasses.Single(x => x.Number == classNumber && x != this.World.Class);
            var character = this.World.Character();
            (character.Name, character.CharacterClass, character.LevelUpPoints) = (Name, characterClass, points);
            foreach (var stat in characterClass.StatAttributes)
            {
                var value = stat.Attribute == Stats.Level ? level : values.Where(x => x.Attribute == stat.Attribute).Select(x => x.Value).DefaultIfEmpty(stat.BaseValue).First();
                character.Attributes.Add(new Model.StatAttribute(stat.Attribute!, value) { Id = Guid.NewGuid() });
            }

            account.Characters.Add(character);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await this.Manager.SpawnBotAsync(this.World, "bot0001").ConfigureAwait(false), Is.True);
        return this.Manager.Bots.Single();
    }

    /// <summary>Lets time pass.</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>The task.</returns>
    protected async Task PassAsync(double seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            this.World.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }
    }

    /// <summary>Lets time pass until something has happened.</summary>
    /// <param name="isDone">Whether it has happened.</param>
    /// <param name="seconds">The longest time.</param>
    /// <returns>The task.</returns>
    protected async Task PassUntilAsync(Func<bool> isDone, double seconds)
    {
        for (var i = 0; i < seconds * 10 && !isDone(); i++)
        {
            this.World.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }

        Assert.That(isDone(), Is.True);
    }
}
