// <copyright file="CastleSiegeBattleTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A castle with its structures, a guild with an ally which has it, and two guilds which attack.</summary>
internal abstract class CastleSiegeBattleTestBase : CastleSiegeTestBase
{
    protected const uint Owner = 1;

    protected const uint Ally = 2;

    protected const uint Wolves = 3;

    protected const uint Bears = 4;

    protected static readonly Point GatePlace = new(90, 161);

    protected static readonly Point StatuePlace = new(95, 130);

    protected static readonly Point LeverPlace = new(90, 170);

    protected static readonly Point CrownPlace = new(176, 212);

    protected static readonly Point FirstSwitchPlace = new(150, 200);

    protected static readonly Point SecondSwitchPlace = new(160, 200);

    protected static readonly Point AttackMachinePlace = new(80, 90);

    protected static readonly Point DefenseMachinePlace = new(100, 190);

    protected CastleSiegeBattle Battle => this.Siege.Battle;

    [SetUp]
    public async Task SetUpBattleAsync()
    {
        this.Settings.NpcDefinitions.Clear();
        foreach (var (number, instance, place) in new[]
        {
            (CastleSiegeRules.GateNumber, 1, GatePlace), (CastleSiegeRules.GateNumber, 2, new(120, 161)), (CastleSiegeRules.StatueNumber, 1, StatuePlace),
            (CastleSiegeBattle.LeverNumber, 1, LeverPlace), (CastleSiegeBattle.CrownNumber, 1, CrownPlace),
            (CastleSiegeBattle.FirstSwitchNumber, 1, FirstSwitchPlace), (CastleSiegeBattle.SecondSwitchNumber, 1, SecondSwitchPlace),
            (CastleSiegeBattle.AttackMachineNumber, 1, AttackMachinePlace), (CastleSiegeBattle.DefenseMachineNumber, 1, DefenseMachinePlace),
        })
        {
            this.Settings.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = Npc(number), InstanceId = (byte)instance, SpawnX = place.X, SpawnY = place.Y });
        }

        this.World.Configuration.Monsters.Add(Npc(278));
        this.Settings.DefenseRespawnArea = Zone(74, 144);
        this.Settings.AttackRespawnArea = Zone(35, 11);
        this.Settings.AttackMachineZones.Add(Zone(100, 100));
        this.Settings.AttackMachineZones.Add(Zone(GatePlace.X, 159));
        this.Settings.DefenseMachineZones.Add(Zone(60, 60));
        this.Settings.CrownHoldTimeSeconds = 30;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(this.PlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerSpawnGateSelectionPlugIn>(this.PlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeLeverTalkPlugIn());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeMachineTalkPlugIn());
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        var ally = await this.AddGuildAsync("Ally", alliance: owner).ConfigureAwait(false);
        var wolves = await this.AddGuildAsync("Wolves").ConfigureAwait(false);
        var bears = await this.AddGuildAsync("Bears").ConfigureAwait(false);
        await this.StoreAsync((data, context) =>
        {
            (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id);
            foreach (var (guild, side, isMaster) in new[]
            {
                (owner, CastleSiegeJoinSide.Defense, true), (ally, CastleSiegeJoinSide.Defense, false),
                (wolves, CastleSiegeJoinSide.Attack1, true), (bears, CastleSiegeJoinSide.Attack2, true),
            })
            {
                var stored = context.CreateNew<CastleSiegeGuild>();
                (stored.GuildId, stored.GuildName, stored.Side, stored.IsAllianceMaster) = (guild.Id, guild.Name ?? string.Empty, side, isMaster);
                data.Guilds.Add(stored);
            }
        }).ConfigureAwait(false);
    }

    protected static CastleSiegeZoneDefinition Zone(byte x, byte y) => new Model.CastleSiegeZoneDefinition { Id = Guid.NewGuid(), X1 = x, X2 = x, Y1 = y, Y2 = y };

    protected Task BeginAsync() => this.GoToAsync(DayOfWeek.Saturday, "20:00");

    protected Task PrepareAsync() => this.GoToAsync(DayOfWeek.Saturday, "18:00");

    protected Task EndAsync() => this.GoToAsync(DayOfWeek.Saturday, "22:00");

    /// <summary>Lets seconds go by, one after the other.</summary>
    protected async Task TickAsync(int seconds = 1)
    {
        for (var i = 0; i < seconds; i++)
        {
            this.World.Clock.Shift += TimeSpan.FromSeconds(1);
            await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }
    }

    protected async Task<(Player Player, PlayerViews Views)> FightAsync(string name, uint guild, Point place, GuildPosition position = GuildPosition.GuildMaster)
    {
        var (player, views) = await this.ComeAsync(name, guild, position).ConfigureAwait(false);
        await GoAsync(player, this.Castle).ConfigureAwait(false);
        await player.MoveAsync(place).ConfigureAwait(false);
        views.TakeLog();
        return (player, views);
    }

    protected T Find<T>(short number, int index = 0)
        where T : NonPlayerCharacter => this.Battle.Npcs.OfType<T>().Where(x => x.Definition.Number == number).ElementAt(index);

    protected async Task TouchAsync(Player player, short number)
        => await new PlayerActions.TalkNpcAction().TalkToNpcAsync(player, this.Find<NonPlayerCharacter>(number)).ConfigureAwait(false);

    /// <summary>Closes the dialog of a player.</summary>
    protected static ValueTask CloseAsync(Player player) => new PlayerActions.CloseNpcDialogAction().CloseNpcDialogAsync(player);

    /// <summary>Hits a structure or a player.</summary>
    protected static ValueTask HitAsync(IAttackable target, Player attacker, uint damage) => target.TakeHitAsync(new(new(damage, 0, default)), attacker);
}
