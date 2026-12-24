// <copyright file="CrywolfPopulation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Hides the usual monsters and characters of the fortress, and brings them back.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="settings">The settings.</param>
/// <param name="getOccupation">Gets who has the fortress.</param>
internal sealed class CrywolfPopulation(GameContext gameContext, CrywolfEventDefinition settings, Func<CrywolfOccupationState> getOccupation)
{
    private readonly Lock _lock = new();
    private readonly HashSet<MonsterSpawnArea> _hidden = [];

    /// <summary>Hides whatever has to go now, and brings back the others.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The task.</returns>
    public async ValueTask RefreshAsync(GameMap map)
    {
        foreach (var npc in map.GetObjects().OfType<NonPlayerCharacter>().ToList())
        {
            await this.HideAsync(map, npc).ConfigureAwait(false);
        }

        List<MonsterSpawnArea> returning;
        lock (this._lock)
        {
            returning = [.. this._hidden.Where(x => !this.IsHidden(x))];
            this._hidden.ExceptWith(returning);
        }

        foreach (var area in returning)
        {
            await gameContext.MapInitializer.InitializeSpawnAsync(map, area, null).ConfigureAwait(false);
        }
    }

    /// <summary>Hides something if it has to go now.</summary>
    /// <param name="map">The map.</param>
    /// <param name="npc">The monster or the character.</param>
    /// <returns>The task.</returns>
    public async ValueTask HideAsync(GameMap map, NonPlayerCharacter npc)
    {
        if (!this.IsHidden(npc.SpawnArea))
        {
            return;
        }

        lock (this._lock)
        {
            this._hidden.Add(npc.SpawnArea);
        }

        // Also a dead monster doesn't come back any more.
        (npc as IDisposable)?.Dispose();
        await map.RemoveAsync(npc).ConfigureAwait(false);
    }

    /// <summary>Checks whether something is away.</summary>
    /// <remarks>Unconfirmed: guards, traps and what can be destroyed always stay.</remarks>
    private bool IsHidden(MonsterSpawnArea area)
        => area is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition: { } kind }
            && kind.ObjectKind switch
            {
                NpcObjectKind.Monster => getOccupation() == CrywolfOccupationState.War,
                NpcObjectKind.PassiveNpc => getOccupation() != CrywolfOccupationState.Peace
                    && kind.Number != settings.StatueNumber
                    && !settings.AltarNumbers.Contains(kind.Number)
                    && !settings.FortressNpcNumbers.Contains(kind.Number),
                _ => false,
            };
}
