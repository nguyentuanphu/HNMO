// <copyright file="ActionTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Base class for the tests of what a player does with items and NPCs.</summary>
internal abstract class ActionTestBase
{
    /// <summary>The first slot of the bag.</summary>
    protected const byte Bag = 12;

    /// <summary>Gets the world.</summary>
    protected PlayerWorld World { get; private set; } = null!;

    /// <summary>Gets the restrictions.</summary>
    protected TestRestrictions Restrictions { get; private set; } = null!;

    /// <summary>Gets the player.</summary>
    protected Player Player { get; private protected set; } = null!;

    /// <summary>Gets what the client of the player is told.</summary>
    protected PlayerViews Views { get; private protected set; } = null!;

    /// <summary>Sets the money of the player.</summary>
    protected int Money
    {
        set => this.Player.Inventory!.ItemStorage.Money = value;
    }

    /// <summary>Makes a player with its number and name.</summary>
    [SetUp]
    public async Task SetUpPlayerAsync()
    {
        this.World = new() { Restrictions = this.Restrictions = new() };
        (this.Player, this.Views) = await this.EnterAsync().ConfigureAwait(false);
    }

    /// <summary>Lets the player leave. No error was logged.</summary>
    [TearDown]
    public async Task TearDownPlayerAsync()
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Lets a monster kill the player.</summary>
    /// <returns>The task.</returns>
    protected async Task KillAsync()
    {
        await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this.Player.IsAlive, Is.False);
        this.Views.TakeLog();
    }

    /// <summary>Makes a player with 500 of money.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The player and what its client is told.</returns>
    protected Task<(Player Player, PlayerViews Views)> EnterAsync(string name = "A")
    {
        var character = this.World.Character();
        character.Name = name;
        character.Inventory!.Money = 500;
        return this.World.EnterAsync(character);
    }

    /// <summary>Makes a player whose saves can fail.</summary>
    /// <returns>The player, what its client is told, and what logs and saves its data.</returns>
    protected async Task<(Player Player, PlayerViews Views, FailingProvider Provider)> EnterWithProviderAsync()
    {
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        var (player, views) = await this.EnterAsync("B").ConfigureAwait(false);
        return (player, views, provider);
    }

    /// <summary>Puts such a player in the place of the first one.</summary>
    /// <returns>What logs and saves its data.</returns>
    protected async Task<FailingProvider> ReplacePlayerAsync()
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        (this.Player, this.Views, var provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        return provider;
    }

    /// <summary>Puts a player with one more part of the bag in the place of the first one.</summary>
    /// <returns>The task.</returns>
    protected async Task ExtendInventoryAsync()
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        var character = this.World.Character();
        character.InventoryExtensions = 1;
        (this.Player, this.Views) = await this.World.EnterAsync(character).ConfigureAwait(false);
    }

    /// <summary>Uses up all numbers for things on the ground.</summary>
    /// <returns>The task.</returns>
    protected async Task FillGroundAsync()
    {
        for (var i = 0; i < 512; i++)
        {
            await this.World.FirstMap.AddAsync(new DroppedMoney(1, new(200, 200), this.World.FirstMap, TimeSpan.FromHours(1), null, this.World.Clock)).ConfigureAwait(false);
        }
    }

    /// <summary>Makes a kind of item which the class of the player can wear.</summary>
    /// <param name="slots">The slots where it can be worn; none for an item which can't be worn.</param>
    /// <returns>The kind of item.</returns>
    protected Model.ItemDefinition Kind(params int[] slots)
    {
        var result = ModelBuilder.Definition(slots);
        (result.Width, result.Height, result.Name) = (1, 1, "thing");
        result.QualifiedCharacters.Add(this.World.Class);
        return result;
    }

    /// <summary>Puts an item into a storage of the player.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="definition">The kind of item; a potion by default.</param>
    /// <param name="durability">The durability or amount.</param>
    /// <param name="storage">The storage; the inventory by default.</param>
    /// <returns>The item.</returns>
    protected async Task<Model.Item> AddAsync(byte slot, ItemDefinition? definition = null, double durability = 1, IStorage? storage = null)
    {
        var item = ModelBuilder.Item(definition ?? this.Kind());
        item.Durability = durability;
        Assert.That(await (storage ?? this.Player.Inventory!).AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        this.Views.TakeLog();
        return item;
    }

    /// <summary>Makes an NPC next to the player.</summary>
    /// <param name="window">Its window.</param>
    /// <param name="number">Its number.</param>
    /// <param name="x">Its column.</param>
    /// <returns>The NPC.</returns>
    protected NonPlayerCharacter Npc(NpcWindow window, short number = 7, byte x = 101)
        => new(new Model.MonsterSpawnArea(), new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = window, Number = number, Designation = "Smith" }, this.World.FirstMap)
        {
            Position = new Point(x, 100),
        };

    /// <summary>Talks to a new NPC.</summary>
    /// <param name="window">Its window.</param>
    /// <returns>The NPC.</returns>
    protected async Task<NonPlayerCharacter> TalkAsync(NpcWindow window)
    {
        var npc = this.Npc(window);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        Assert.That((this.Player.OpenedNpc, this.Player.PlayerState.CurrentState), Is.EqualTo((npc, PlayerState.NpcDialogOpened)));
        this.Views.TakeLog();
        return npc;
    }

    /// <summary>Closes the current NPC dialog and advances the manual clock through any delayed crafting save.</summary>
    /// <returns>The task.</returns>
    protected async Task CloseDialogWithClockAsync()
    {
        var closing = new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).AsTask();
        for (var i = 0; i < 20 && !closing.IsCompleted; i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
            this.World.Clock.Advance(1000);
        }

        await closing.ConfigureAwait(false);
    }
}
