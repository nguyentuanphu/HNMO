// <copyright file="GensTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Gens;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;

/// <summary>A world with the gens, and a player with level 50.</summary>
internal abstract class GensTestBase : ActionTestBase
{
    /// <summary>Gets the actions.</summary>
    protected GensActions Actions { get; } = new();

    /// <summary>Gets the settings.</summary>
    protected GensConfiguration Settings { get; private set; } = null!;

    /// <summary>Gets all stored members.</summary>
    protected IReadOnlyList<GensMember> Stored => this.Read<GensMember>();

    /// <summary>Switches the gens on.</summary>
    [SetUp]
    public void SetUpGens()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        this.Settings = GensRegister.GetSettings(this.World)!;
        this.Settings.BattleZoneMapNumbers = [this.World.FirstMap.Definition.Number];
        SetLevel(this.Player, 50);
        this.World.Players.Add(this.Player);
        this.Views.TakeLog();
    }

    protected static void SetLevel(Player player, int level)
        => player.Attributes!.AddElement(new SimpleElement(level - player.Attributes[Stats.Level], AggregateType.AddRaw), Stats.Level);

    protected IReadOnlyList<T> Read<T>()
        where T : class
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(T), false);
        return [.. context.GetAsync<T>().AsTask().GetAwaiter().GetResult()];
    }

    /// <summary>Adds a player who belongs to a gens.</summary>
    protected async Task<(Player Player, PlayerViews Views)> EnterMemberAsync(GensType gens, int contribution = 100, byte rank = 14)
    {
        var (player, views) = await this.EnterAsync("B").ConfigureAwait(false);
        SetLevel(player, 50);
        this.World.Players.Add(player);
        await this.SetMemberAsync(player, gens, contribution, rank).ConfigureAwait(false);
        views.TakeLog();
        this.Views.TakeLog();
        return (player, views);
    }

    protected async Task SetMemberAsync(Player player, GensType gens, int contribution = 100, byte rank = 14)
    {
        await GensRegister.Get(this.World).JoinAsync(player, gens).ConfigureAwait(false);
        await GensRegister.Get(this.World).ChangeAsync(player, x => (x.Contribution, x.Rank) = (contribution, rank)).ConfigureAwait(false);
        Assert.That((player.GensMember?.Gens, player.GensMember?.Contribution), Is.EqualTo((gens, contribution)));
    }

    protected async Task TalkToAsync(short npcNumber)
    {
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, this.Npc(NpcWindow.NpcDialog, npcNumber)).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc?.Definition.Number, Is.EqualTo(npcNumber));
        this.Views.TakeLog();
    }
}
