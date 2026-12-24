// <copyright file="RaklionTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A world with the hatchery of Raklion.</summary>
internal abstract class RaklionTestBase : MiniGameRunTestBase
{
    /// <summary>The number of Selupan.</summary>
    protected const short Selupan = 459;

    /// <summary>The number of an egg.</summary>
    protected const short Egg = 460;

    /// <summary>The number of a monster which Selupan calls.</summary>
    protected const short Summoned = 457;

    /// <summary>Gets the plug-in.</summary>
    protected RaklionPlugIn PlugIn { get; private set; } = null!;

    /// <summary>Gets the settings.</summary>
    protected RaklionEventDefinition Settings => this.PlugIn.Configuration!;

    /// <summary>Gets the event.</summary>
    protected RaklionContext Event => RaklionPlugIn.GetContext(this.Game)!;

    /// <summary>Makes the hatchery and the map before it.</summary>
    [SetUp]
    public void SetUpRaklion()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.EventMap.Number = 58;
        this.World.SecondMap.Definition.Number = 57;
        this.World.Configuration.Maps.Add(this.EventMap);
        if (!this.World.Configuration.Maps.Contains(this.World.SecondMap.Definition))
        {
            this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        }

        this.PlugIn = new() { Configuration = (RaklionEventDefinition)new RaklionPlugIn().CreateDefaultConfig() };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(this.PlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectRemovedFromMapPlugIn>(this.PlugIn);
    }

    /// <summary>Lets the eggs, Selupan and its helpers appear in the event.</summary>
    /// <param name="eggs">The number of eggs.</param>
    protected void AddSpawns(short eggs = 15)
    {
        this.Spawn(Egg, SpawnTrigger.OnceAtWaveStart, 1, eggs);
        this.Spawn(Selupan, SpawnTrigger.OnceAtWaveStart, 2);
        this.Spawn(Summoned, SpawnTrigger.OnceAtWaveStart, 3, 2);
    }

    /// <summary>Lets the event go on.</summary>
    /// <param name="seconds">The time which passes before.</param>
    /// <returns>The task.</returns>
    protected async Task UpdateAsync(double seconds = 0)
    {
        this.World.Clock.Advance(seconds * 1000);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
    }

    /// <summary>Lets a player enter the hatchery.</summary>
    /// <param name="name">The name.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <returns>The player and what it's told.</returns>
    protected async Task<(Player Player, PlayerViews Views)> ComeAsync(string name = "Tester", byte x = 20, byte y = 20)
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = x, X2 = x, Y1 = y, Y2 = y }).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition, Is.SameAs(this.EventMap));
        return (player, (PlayerViews)player.ViewPlugIns);
    }
}
