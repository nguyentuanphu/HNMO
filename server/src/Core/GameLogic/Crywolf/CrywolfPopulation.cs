// <copyright file="CrywolfPopulation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Takes the usual monsters out of the fortress during a fight and brings them back, and knows which characters are hidden.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="settings">The settings.</param>
/// <param name="getFortress">Gets how the fortress looks.</param>
/// <remarks>Unconfirmed: a hidden character stays on the map with an effect which hides it, and doesn't answer.</remarks>
internal sealed class CrywolfPopulation(GameContext gameContext, CrywolfEventDefinition settings, Func<CrywolfOccupationState> getFortress)
{
    private readonly Lock _lock = new();
    private readonly HashSet<MonsterSpawnArea> _removed = [];

    /// <summary>Takes away the monsters which have to go now, or brings them back.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The task.</returns>
    public async ValueTask RefreshAsync(GameMap map)
    {
        foreach (var npc in map.GetObjects().OfType<NonPlayerCharacter>().ToList())
        {
            await this.RemoveAsync(map, npc).ConfigureAwait(false);
        }

        List<MonsterSpawnArea> returning;
        lock (this._lock)
        {
            returning = [.. this._removed.Where(x => !this.HasToGo(x))];
            this._removed.ExceptWith(returning);
        }

        foreach (var area in returning)
        {
            await gameContext.MapInitializer.InitializeSpawnAsync(map, area, null).ConfigureAwait(false);
        }
    }

    /// <summary>Takes a monster away if it has to go now.</summary>
    /// <param name="map">The map.</param>
    /// <param name="npc">The monster.</param>
    /// <returns>The task.</returns>
    public async ValueTask RemoveAsync(GameMap map, NonPlayerCharacter npc)
    {
        if (!this.HasToGo(npc.SpawnArea))
        {
            return;
        }

        lock (this._lock)
        {
            this._removed.Add(npc.SpawnArea);
        }

        // Also a dead monster doesn't come back any more.
        (npc as IDisposable)?.Dispose();
        await map.RemoveAsync(npc).ConfigureAwait(false);
    }

    /// <summary>Determines whether a character is hidden while the fortress isn't at peace.</summary>
    /// <param name="npc">The character.</param>
    /// <returns><c>true</c> if it's hidden.</returns>
    /// <remarks>Guards, traps and what can be destroyed would hide, too, but the fortress has none.</remarks>
    public bool IsHidden(NonPlayerCharacter npc)
        => getFortress() != CrywolfOccupationState.Peace
            && npc.SpawnArea is { SpawnTrigger: SpawnTrigger.Automatic }
            && npc.Definition is { ObjectKind: NpcObjectKind.PassiveNpc, Number: var number }
            && number != settings.StatueNumber
            && !settings.AltarNumbers.Contains(number)
            && !settings.AlwaysVisibleNpcNumbers.Contains(number);

    private bool HasToGo(MonsterSpawnArea area)
        => getFortress() == CrywolfOccupationState.War && area is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.ObjectKind: NpcObjectKind.Monster };
}
