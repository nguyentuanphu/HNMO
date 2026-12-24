// <copyright file="CrywolfArmy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>The army of Balgass in one fight.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="settings">The settings.</param>
/// <param name="map">The fortress.</param>
/// <param name="fight">The fight.</param>
internal sealed class CrywolfArmy(GameContext gameContext, CrywolfEventDefinition settings, GameMap map, IEventStateProvider fight)
{
    /// <summary>The number of the effect with which its skills stun players.</summary>
    public const short StunEffect = 61;

    private readonly Dictionary<byte, CrywolfSquad> _squads = [];

    /// <summary>Gets or sets what it does.</summary>
    public CrywolfArmyStage Stage { get; set; }

    /// <summary>Lets all groups come.</summary>
    /// <returns>The task.</returns>
    public async ValueTask GatherAsync()
    {
        if (settings.MonsterSkills.Any(x => x.StunChance > 0) && gameContext.Configuration.MagicEffects.All(x => x.Number != StunEffect))
        {
            gameContext.LoggerFactory.CreateLogger<CrywolfArmy>().LogWarning("The army can't stun anybody without the effect {Number}.", StunEffect);
        }

        foreach (var group in settings.MonsterGroups)
        {
            var squad = new CrywolfSquad(group, settings.FollowLeaderDistance);
            this._squads[group.WaveNumber] = squad;
            foreach (var area in this.GetAreas(group.WaveNumber))
            {
                for (var i = 0; i < area.Quantity; i++)
                {
                    await this.AddAsync(squad, area).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Lets Balgass come.</summary>
    /// <returns>Balgass; <c>null</c> without a place for it.</returns>
    public async ValueTask<Monster?> CallBalgassAsync()
    {
        Monster? result = null;
        foreach (var area in this.GetAreas(settings.BalgassWaveNumber))
        {
            await gameContext.MapInitializer.InitializeMonsterAsync(map, area, fight, x => new BalgassIntelligence(x, settings, () => this.Stage), x => result = x).ConfigureAwait(false);
        }

        return result;
    }

    private List<MonsterSpawnArea> GetAreas(byte waveNumber)
        => [.. map.Definition.MonsterSpawns.Where(x => x.WaveNumber == waveNumber && x.SpawnTrigger is SpawnTrigger.OnceAtWaveStart or SpawnTrigger.AutomaticDuringWave)];

    /// <summary>Lets a leader bring back somebody of its group with one of its steps.</summary>
    private async ValueTask ReviveAsync(CrywolfSquad squad, Monster leader)
    {
        var now = gameContext.Clock.UtcNow;
        if (now >= squad.NextRevival
            && squad.TakeDeadMember() is { } area
            && await this.AddAsync(squad, area).ConfigureAwait(false) is { } member)
        {
            squad.NextRevival = now + settings.MemberReviveInterval;
            await map.NotifyAsync(
                leader,
                x => x.ShowAsync<ICrywolfEventViewPlugIn>(view => view.ShowMonsterSkillAsync(leader, member, settings.ReviveSkillNumber))).ConfigureAwait(false);
        }
    }

    private async ValueTask<Monster?> AddAsync(CrywolfSquad squad, MonsterSpawnArea area)
    {
        var ballista = settings.Ballistas.FirstOrDefault(x => (x.X, x.Y) == (area.X1, area.Y1) && (x.X, x.Y) == (area.X2, area.Y2));
        var role = area.MonsterDefinition?.Number == settings.DarkElfNumber ? CrywolfMonsterRole.Leader
            : ballista is not null ? CrywolfMonsterRole.Ballista
            : CrywolfMonsterRole.Soldier;
        Monster? result = null;
        await gameContext.MapInitializer.InitializeMonsterAsync(map, area, fight, Think, x => result = x).ConfigureAwait(false);
        if (result is not null)
        {
            squad.Add(role, area, result);
        }

        return result;

        INpcIntelligence Think(Monster monster) => role switch
        {
            CrywolfMonsterRole.Ballista => new CrywolfBallistaIntelligence(monster, settings, ballista!, () => this.Stage),
            CrywolfMonsterRole.Leader => new CrywolfLeaderIntelligence(monster, settings, () => this.Stage, GetDestination, x => this.ReviveAsync(squad, x)),
            _ => new CrywolfMonsterIntelligence(monster, settings, () => this.Stage, GetDestination),
        };

        Point? GetDestination(Monster monster) => squad.GetDestination(monster, role, this.Stage);
    }
}
