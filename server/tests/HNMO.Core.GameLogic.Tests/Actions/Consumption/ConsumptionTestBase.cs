// <copyright file="ConsumptionTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Consumption;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Lets a player use items.</summary>
internal abstract class ConsumptionTestBase : ActionTestBase
{
    /// <summary>The slot of the item on which another one is used.</summary>
    protected const byte Target = 20;

    /// <summary>Gets the draws.</summary>
    protected ScriptedRandomSource Random { get; private set; } = new();

    /// <summary>Lets the game know all handlers.</summary>
    [SetUp]
    public void RegisterHandlers()
    {
        foreach (var type in typeof(ItemConsumeAction).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(IItemConsumeHandlerPlugIn))))
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint((IItemConsumeHandlerPlugIn)Activator.CreateInstance(type)!);
        }
    }

    /// <summary>Puts a player with other values and draws in the place of the first one.</summary>
    /// <param name="script">The draws.</param>
    /// <param name="stats">The values.</param>
    /// <returns>The task.</returns>
    protected async Task EnterAsync(double[] script, params (AttributeDefinition Attribute, float Value)[] stats)
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Random = this.Random = new(script);
        var character = this.World.Character();
        foreach (var (attribute, value) in stats)
        {
            if (character.Attributes.FirstOrDefault(x => x.Definition == attribute) is { } known)
            {
                character.Attributes.Remove(known);
            }

            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        (this.Player, this.Views) = await this.World.EnterAsync(character).ConfigureAwait(false);
    }

    /// <summary>Makes a kind of item which can be used.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <returns>The kind of item.</returns>
    protected Model.ItemDefinition Usable(byte group, short number)
    {
        var result = this.Kind();
        (result.Group, result.Number) = (group, number);
        return result;
    }

    /// <summary>Uses an item.</summary>
    /// <param name="slot">Its slot.</param>
    /// <param name="target">The slot of the item on which it's used.</param>
    /// <param name="usage">What a fruit has to do.</param>
    /// <returns>What the client was told.</returns>
    protected async Task<string[]> UseAsync(byte slot = Bag, byte target = Target, FruitUsage usage = FruitUsage.Undefined)
    {
        await new ItemConsumeAction().HandleConsumeRequestAsync(this.Player, slot, target, usage).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    /// <summary>Gets the item in a slot.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The item.</returns>
    protected Item? At(byte slot) => this.Player.Inventory!.GetItem(slot);
}
