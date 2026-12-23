// <copyright file="CraftingTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Lets a player combine items at an NPC.</summary>
internal abstract class CraftingTestBase : ActionTestBase
{
    /// <summary>The number of the recipe.</summary>
    protected const byte Number = 3;

    /// <summary>Gets the draws.</summary>
    protected ScriptedRandomSource Random { get; private set; } = new();

    /// <summary>Gets the NPC.</summary>
    protected NonPlayerCharacter Machine { get; private set; } = null!;

    /// <summary>Gets the settings of the recipe.</summary>
    protected Model.SimpleCraftingSettings Settings { get; private set; } = null!;

    /// <summary>Gets the recipe.</summary>
    protected Model.ItemCrafting Recipe { get; private set; } = null!;

    /// <summary>Gets the window of the NPC.</summary>
    protected IStorage Window => this.Player.TemporaryStorage!;

    /// <summary>Gets the items which are left in the window, by slot.</summary>
    protected IReadOnlyList<Item> Left => [.. this.Window.Items.OrderBy(x => x.ItemSlot)];

    /// <summary>Gets the name of the class for the recipe.</summary>
    protected virtual string HandlerName => typeof(SimpleItemCraftingHandler).FullName!;

    /// <summary>Makes a recipe which always succeeds and changes nothing.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpRecipeAsync()
    {
        this.Settings = new() { Id = Guid.NewGuid(), SuccessPercent = 100 };
        this.Recipe = new() { Id = Guid.NewGuid(), Number = Number, ItemCraftingHandlerClassName = this.HandlerName, SimpleCraftingSettings = this.Settings };
        await this.OpenAsync().ConfigureAwait(false);
    }

    /// <summary>Lets another class work on the recipe.</summary>
    /// <typeparam name="T">The class.</typeparam>
    /// <param name="hasSettings">Whether the recipe has settings.</param>
    protected void Use<T>(bool hasSettings = true)
        where T : IItemCraftingHandler
    {
        this.Recipe.ItemCraftingHandlerClassName = typeof(T).FullName!;
        this.Recipe.SimpleCraftingSettings = hasSettings ? this.Settings : null;
    }

    /// <summary>Adds a kind of item to those of the realm.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="slots">The slots where it can be worn.</param>
    /// <returns>The kind of item.</returns>
    protected Model.ItemDefinition Known(byte group, short number, params int[] slots)
    {
        var result = this.Kind(group, number, slots);
        this.World.Configuration.Items.Add(result);
        return result;
    }

    /// <summary>Lets another player open the window.</summary>
    /// <param name="script">The draws.</param>
    /// <returns>The task.</returns>
    protected async Task OpenAsync(params double[] script)
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Random = this.Random = new(script);
        (this.Player, this.Views) = await this.EnterAsync().ConfigureAwait(false);
        this.Machine = await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        this.Machine.Definition.ItemCraftings.Add(this.Recipe);
    }

    /// <summary>Adds an item which the recipe requires.</summary>
    /// <param name="kind">The kind of item; <c>null</c> for any.</param>
    /// <param name="change">Changes the other values. Without it one item without a level is needed, which disappears.</param>
    /// <returns>The required item.</returns>
    protected Model.ItemCraftingRequiredItem Require(ItemDefinition? kind, Action<Model.ItemCraftingRequiredItem>? change = null)
    {
        var result = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
        if (kind is not null)
        {
            result.PossibleItems.Add(kind);
        }

        change?.Invoke(result);
        this.Settings.RequiredItems.Add(result);
        return result;
    }

    /// <summary>Adds a result of the recipe.</summary>
    /// <param name="kind">The kind of the new item; <c>null</c> if another one changes.</param>
    /// <param name="change">Changes the other values.</param>
    protected void Give(ItemDefinition? kind, Action<Model.ItemCraftingResultItem>? change = null)
    {
        var result = new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = kind };
        change?.Invoke(result);
        this.Settings.ResultItems.Add(result);
    }

    /// <summary>Puts an item into the window.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="definition">The kind of item.</param>
    /// <param name="level">The level.</param>
    /// <param name="durability">The durability or amount.</param>
    /// <param name="options">The options with their levels.</param>
    /// <returns>The item.</returns>
    protected async Task<Model.Item> PutAsync(byte slot, ItemDefinition definition, byte level = 0, double durability = 1, params (IncreasableItemOption Option, int Level)[] options)
    {
        var item = ModelBuilder.Item(definition, level, options);
        item.Durability = durability;
        Assert.That(await this.Window.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    /// <summary>Makes a kind of item which the machine works with.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="slots">The slots where it can be worn; none for an item which can't be worn.</param>
    /// <returns>The kind of item.</returns>
    protected Model.ItemDefinition Kind(byte group, short number, params int[] slots)
    {
        var result = this.Kind(slots);
        (result.Group, result.Number, result.Value) = (group, number, 0);
        return result;
    }

    /// <summary>Combines the items.</summary>
    /// <param name="number">The number of the recipe.</param>
    /// <param name="socket">The socket.</param>
    /// <returns>What the client was told.</returns>
    protected async Task<string[]> MixAsync(byte number = Number, byte socket = 0)
    {
        this.Views.TakeLog();
        await new ItemCraftAction().MixItemsAsync(this.Player, number, socket).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    /// <summary>Checks what combining the items costs and how good the chance is, without doing it.</summary>
    /// <returns>What the client was told.</returns>
    protected async Task<string> PreviewAsync()
    {
        this.Views.TakeLog();
        await new ItemCraftAction().ShowCraftingPreviewAsync(this.Player).ConfigureAwait(false);
        return this.Views.TakeLog().Single();
    }
}
