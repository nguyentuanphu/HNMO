// <copyright file="CrywolfArmy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>The army of Balgass in one fight.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="settings">The settings.</param>
/// <param name="map">The fortress.</param>
/// <param name="fight">The fight.</param>
/// <remarks>
/// Unconfirmed: a soldier comes back next to its leader. Missing: how much damage a ballista does which isn't a monster itself; it's
/// only shown then.
/// </remarks>
internal sealed class CrywolfArmy(GameContext gameContext, CrywolfEventDefinition settings, GameMap map, IEventStateProvider fight)
{
    private readonly Dictionary<byte, CrywolfMonsterGroup> _groups = [];
    private DateTime _nextRevival;
    private DateTime _nextShot;

    /// <summary>Gets or sets what it does.</summary>
    public CrywolfArmyStage Stage { get; set; }

    private Point? Goal => map.GetObjects().OfType<NonPlayerCharacter>().FirstOrDefault(x => x.Definition.Number == settings.StatueNumber)?.Position;

    /// <summary>Lets all groups come.</summary>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    public async ValueTask GatherAsync(DateTime now)
    {
        this._nextRevival = now + settings.ReviveInterval;
        foreach (var area in this.GetAreas(settings.ArmyWaveNumbers.Contains))
        {
            for (var i = 0; i < area.Quantity; i++)
            {
                await this.AddAsync(area.WaveNumber, area, area).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Lets Balgass come.</summary>
    /// <returns>Balgass; <c>null</c> without a place for it.</returns>
    public async ValueTask<Monster?> CallBalgassAsync()
    {
        Monster? result = null;
        var goal = this.Goal;
        foreach (var area in this.GetAreas(x => x == settings.BalgassWaveNumber))
        {
            await gameContext.MapInitializer.InitializeMonsterAsync(map, area, fight, x => new BalgassIntelligence(x, settings, () => this.Stage, goal), x => result = x).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Lets the leaders bring back soldiers, and the ballistas shoot.</summary>
    /// <param name="now">The present time.</param>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync(DateTime now)
    {
        if (now >= this._nextRevival)
        {
            this._nextRevival = now + settings.ReviveInterval;
            foreach (var (number, group) in this._groups)
            {
                if (group.Leader is { } leader && group.TakeDeadSoldier() is { } area)
                {
                    await this.ReviveAsync(number, leader, area).ConfigureAwait(false);
                }
            }
        }

        if (this.Stage != CrywolfArmyStage.Wait && now >= this._nextShot)
        {
            this._nextShot = now + settings.BallistaInterval;
            foreach (var ballista in settings.Ballistas)
            {
                await this.ShootAsync(ballista).ConfigureAwait(false);
            }
        }
    }

    private List<MonsterSpawnArea> GetAreas(Func<byte, bool> isWanted)
        => [.. map.Definition.MonsterSpawns.Where(x => isWanted(x.WaveNumber) && x.SpawnTrigger is SpawnTrigger.OnceAtWaveStart or SpawnTrigger.AutomaticDuringWave)];

    private async ValueTask<Monster?> AddAsync(byte number, MonsterSpawnArea area, MonsterSpawnArea place)
    {
        if (!this._groups.TryGetValue(number, out var group))
        {
            this._groups.Add(number, group = new());
        }

        Monster? result = null;
        var goal = this.Goal;
        await gameContext.MapInitializer.InitializeMonsterAsync(map, place, fight, x => new CrywolfMonsterIntelligence(x, settings, () => this.Stage, goal), x => result = x).ConfigureAwait(false);
        if (result is not null)
        {
            group.Add(area.MonsterDefinition!.Number == settings.DarkElfNumber ? CrywolfMonsterRole.Leader : CrywolfMonsterRole.Soldier, area, result);
        }

        return result;
    }

    private async ValueTask ReviveAsync(byte number, Monster leader, MonsterSpawnArea area)
    {
        var position = map.Terrain.GetRandomCoordinate(leader.Position, settings.ReviveDistance);
        var place = new MonsterSpawnArea
        {
            MonsterDefinition = area.MonsterDefinition,
            GameMap = map.Definition,
            X1 = position.X,
            X2 = position.X,
            Y1 = position.Y,
            Y2 = position.Y,
            Quantity = 1,
            Direction = area.Direction,
            MaximumHealthOverride = area.MaximumHealthOverride,
            WaveNumber = area.WaveNumber,
            SpawnTrigger = SpawnTrigger.ManuallyForEvent,
        };
        if (await this.AddAsync(number, area, place).ConfigureAwait(false) is { } soldier)
        {
            await map.NotifyAsync(
                leader,
                x => x.ShowAsync<ICrywolfEventViewPlugIn>(view => view.ShowMonsterSkillAsync(leader, soldier, settings.ReviveSkillNumber))).ConfigureAwait(false);
        }
    }

    private async ValueTask ShootAsync(CrywolfBallista ballista)
    {
        var place = new Point(ballista.X, ballista.Y);
        if (map.GetObjects().OfType<NonPlayerCharacter>().FirstOrDefault(x => x.Position == place) is not { } npc)
        {
            return;
        }

        var target = new Point(this.Spread(ballista.TargetX), this.Spread(ballista.TargetY));
        foreach (var player in map.GetObjects().OfType<Player>().Where(x => NpcAttack.IsInRange(target, x.Position, settings.BallistaViewRange)).ToList())
        {
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowBallistaAttackAsync(npc, target));
            if (npc is Monster monster && player is { IsAlive: true, IsInSafezone: false } && NpcAttack.IsInRange(target, player.Position, settings.BallistaHitRange))
            {
                await player.RunLoggedAsync(() => monster.HitAsync(player)).ConfigureAwait(false);
            }
        }
    }

    private byte Spread(byte value) => (byte)Math.Clamp(value + Rand.NextInt(-settings.BallistaTargetSpread, settings.BallistaTargetSpread + 1), byte.MinValue, byte.MaxValue);
}
