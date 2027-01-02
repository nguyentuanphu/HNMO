// <copyright file="EveryUsableItemTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Every item of a new world which isn't worn is used once: it does something, or the player reads why it doesn't.
/// </summary>
/// <remarks>The season of a server is read once per process: with <c>HNMO_SEASON=s9</c> the same tests check Season 9.</remarks>
[TestFixture]
[NonParallelizable]
public class EveryUsableItemTest
{
    private const byte ItemSlot = 20;

    /// <summary>The worlds: Season 6.3 (or Season 9, see the remarks) and Classic 0.97d.</summary>
    public enum World
    {
        /// <summary>The world of the season the tests run with.</summary>
        Main,

        /// <summary>The Classic 0.97d world.</summary>
        Classic,
    }

    /// <summary>The player who uses the item, and the state of the item.</summary>
    public enum Situation
    {
        /// <summary>A high level character.</summary>
        Strong,

        /// <summary>A character with level 1.</summary>
        Beginner,

        /// <summary>The same item was used right before.</summary>
        Again,

        /// <summary>The item has no uses left.</summary>
        UsedUp,
    }

    /// <summary>Whatever the player does with an item, the item works or a message tells why not.</summary>
    /// <param name="world">The world.</param>
    /// <param name="situation">The situation.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoItemStaysSilentAsync([Values] World world, [Values] Situation situation)
    {
        await using var context = await CreateGameAsync(world).ConfigureAwait(false);
        var silent = new List<string>();
        var used = 0;
        foreach (var definition in context.Configuration.Items.Where(IsUsedFromTheBag).OrderBy(d => d.Group).ThenBy(d => d.Number).ToList())
        {
            for (byte level = 0; level <= Math.Min(definition.MaximumItemLevel, (byte)15); level++)
            {
                var name = $"{definition.Group}:{definition.Number}+{level} {definition.Name}";
                var player = await CreatePlayerAsync(context, situation != Situation.Beginner).ConfigureAwait(false);
                if (situation == Situation.Strong && definition.Skill is not null)
                {
                    player.SelectedCharacter!.CharacterClass = definition.QualifiedCharacters.First();
                }

                var result = await UseAsync(player, definition, level, situation == Situation.UsedUp ? (byte)0 : (byte)1).ConfigureAwait(false);
                if (situation == Situation.Again)
                {
                    // A use which moves the player to another map ends when the client has loaded the map.
                    await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

                    // Potions have a cooldown, which the player sees at the potion itself.
                    result = await UseAsync(player, definition, level, 1).ConfigureAwait(false);
                    if (result.IsSilent && player.PotionCooldownUntil > DateTime.UtcNow)
                    {
                        continue;
                    }
                }

                used += result.IsUsed ? 1 : 0;
                TestContext.Out.WriteLine($"{name}: {result.Text}");
                if (result.IsSilent)
                {
                    silent.Add(name);
                }
            }
        }

        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}/{situation}: {used} used, {silent.Count} silent");
        Assert.That(silent, Is.Empty, string.Join('\n', silent));
    }

    /// <summary>Every item with an effect puts exactly this effect on the player.</summary>
    /// <param name="world">The world.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryItemWithAnEffectGivesItAsync([Values] World world)
    {
        await using var context = await CreateGameAsync(world).ConfigureAwait(false);
        var faults = new List<string>();
        var items = context.Configuration.Items.Where(d => d.ConsumeEffect is not null && IsUsedFromTheBag(d)).ToList();
        foreach (var definition in items)
        {
            var isForMasters = definition.ConsumeEffect!.PowerUpDefinitions.Any(p => p.TargetAttribute == Stats.MasterExperienceRate);
            var player = await CreatePlayerAsync(context, true, isForMasters).ConfigureAwait(false);
            var result = await UseAsync(player, definition, 0, 1).ConfigureAwait(false);
            if (!result.IsUsed || !player.MagicEffectList.TryGetEffect(definition.ConsumeEffect!.Number, out _))
            {
                faults.Add($"{definition.Group}:{definition.Number} {definition.Name}: {result.Text}");
            }
        }

        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}: {items.Count} items with an effect");
        Assert.That(items, Is.Not.Empty);
        Assert.That(faults, Is.Empty, string.Join('\n', faults));
    }

    /// <summary>A seal which only raises the kind of experience the character doesn't gain is kept, and the player reads why.</summary>
    /// <param name="number">The number of the seal in group 13.</param>
    /// <param name="isMaster">Whether the character gains master experience.</param>
    /// <param name="isUsed">Whether the seal is used.</param>
    /// <returns>The task.</returns>
    [TestCase(43, false, true)]
    [TestCase(43, true, false)]
    [TestCase(93, false, false)]
    [TestCase(93, true, true)]
    [TestCase(94, false, true, Description = "It also raises the item drops.")]
    [TestCase(94, true, true)]
    public async Task SealIsNotWastedAsync(short number, bool isMaster, bool isUsed)
    {
        await using var context = await CreateGameAsync(World.Main).ConfigureAwait(false);
        var player = await CreatePlayerAsync(context, true, isMaster).ConfigureAwait(false);
        var definition = context.Configuration.Items.Single(d => d.Group == 13 && d.Number == number);
        var result = await UseAsync(player, definition, 0, 1).ConfigureAwait(false);
        Assert.That(result.IsUsed, Is.EqualTo(isUsed), result.Text);
        Assert.That(result.IsSilent, Is.False);
        Assert.That(player.Inventory!.GetItem(ItemSlot), isUsed ? Is.Null : Is.Not.Null);
        Assert.That(player.MagicEffectList.TryGetEffect(definition.ConsumeEffect!.Number, out _), Is.EqualTo(isUsed));
    }

    /// <summary>The Potion of Bless and the Potion of Soul, which the players mix for the Castle Siege, give their effect.</summary>
    /// <param name="level">The level of the item.</param>
    /// <param name="effectNumber">The number of the effect.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 10)]
    [TestCase(1, 11)]
    public async Task SiegePotionGivesItsEffectAsync(byte level, short effectNumber)
    {
        await using var context = await CreateGameAsync(World.Main).ConfigureAwait(false);
        if (context.Configuration.Items.FirstOrDefault(d => d.Group == 14 && d.Number == 7 && d.IsActive) is not { } potion)
        {
            Assert.Ignore("This season has no siege potions.");
            return;
        }

        var player = await CreatePlayerAsync(context, true).ConfigureAwait(false);
        var result = await UseAsync(player, potion, level, 10).ConfigureAwait(false);
        Assert.That(result.IsUsed, Is.True, result.Text);
        Assert.That(player.MagicEffectList.TryGetEffect(effectNumber, out _), Is.True);
    }

    private static bool IsUsedFromTheBag(ItemDefinition definition) => definition.IsActive && (definition.ItemSlot is null || definition.ConsumeEffect is not null);

    private static async Task<Result> UseAsync(Player player, ItemDefinition definition, byte level, byte durability)
    {
        var item = new Item { Definition = definition, Level = level, Durability = durability };
        if (player.Inventory!.GetItem(ItemSlot) is { } rest)
        {
            await player.Inventory.RemoveItemAsync(rest).ConfigureAwait(false);
        }

        await player.Inventory.AddItemAsync(ItemSlot, item).ConfigureAwait(false);
        if (player.Inventory.GetItem(ItemSlot) != item)
        {
            return new Result(false, true, "not in the bag");
        }

        var messages = Invocations<IShowMessagePlugIn>(player);
        var fruits = Invocations<IFruitConsumptionResponsePlugIn>(player);
        var removed = Invocations<IItemRemovedPlugIn>(player);
        var changed = Invocations<IItemDurabilityChangedPlugIn>(player);
        messages.Clear();
        fruits.Clear();
        removed.Clear();
        changed.Clear();
        await new ItemConsumeAction().HandleConsumeRequestAsync(player, ItemSlot, 0, FruitUsage.AddPoints).ConfigureAwait(false);
        var isUsed = removed.Count > 0 || changed.Count > 0;
        var text = string.Join(" | ", messages.Select(m => m.Arguments[0]).Concat(fruits.Select(f => f.Arguments[0])));
        return new Result(isUsed, !isUsed && text.Length == 0, isUsed ? $"used {text}" : text.Length == 0 ? "SILENT" : text);
    }

    private static IInvocationList Invocations<T>(Player player)
        where T : class, IViewPlugIn => Mock.Get(player.ViewPlugIns.GetPlugIn<T>()!).Invocations;

    private static async Task<Player> CreatePlayerAsync(GameContext context, bool isStrong, bool isMaster = false)
    {
        var character = PlayerTestHelper.CreateCharacter(context);
        if (isStrong)
        {
            foreach (var (attribute, value) in new[] { (Stats.Level, 400f), (Stats.MasterLevel, 200f), (Stats.BaseStrength, 5000f), (Stats.BaseAgility, 5000f), (Stats.BaseVitality, 5000f), (Stats.BaseEnergy, 5000f) })
            {
                character.Attributes.First(a => a.Definition == attribute).Value = value;
            }
        }

        if (isMaster)
        {
            character.CharacterClass!.IsMasterClass = true;
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(context, character).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        player.IsAlive = true;
        var definition = context.Configuration.Maps.First(m => m.Number == 0);
        player.CurrentMap = await context.GetMapAsync(0).ConfigureAwait(false);
        player.Position = definition.ExitGates.FirstOrDefault(g => g.IsSpawnGate) is { } gate ? new Point(gate.X1, gate.Y1) : new Point(130, 130);
        return player;
    }

    private static async Task<GameContext> CreateGameAsync(World world)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = world == World.Classic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        configuration.RecoveryInterval = int.MaxValue;
        foreach (var map in configuration.Maps)
        {
            map.MonsterSpawns.Clear();
        }

        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(configuration, provider, maps, new NullLoggerFactory(), new PlugInManager([.. configuration.PlugInConfigurations], new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;
        return context;
    }

    private sealed record Result(bool IsUsed, bool IsSilent, string Text);
}
