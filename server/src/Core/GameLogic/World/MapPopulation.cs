// <copyright file="MapPopulation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.Persistence;

/// <summary>Those who are always on a map. If the areas in which they appear change, they change at once.</summary>
/// <param name="map">The map.</param>
/// <param name="gameContext">The running game.</param>
/// <param name="mediator">Tells about the changes.</param>
/// <param name="spawnAsync">Brings everybody of an area to the map, and puts them into the list.</param>
/// <remarks>Missing: an area which is moved to another map doesn't appear there before the next start.</remarks>
internal sealed class MapPopulation(GameMap map, GameContext gameContext, IConfigurationChangeMediator mediator, Func<MonsterSpawnArea, List<NonPlayerCharacter>, ValueTask> spawnAsync) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, List<NonPlayerCharacter>> _npcs = [];
    private readonly Dictionary<Guid, IDisposable> _registrations = [];
    private bool _isDisposed;

    /// <summary>Brings everybody to the map, and looks for changes from now on.</summary>
    /// <returns>The task.</returns>
    public ValueTask StartAsync()
        => this.RunAsync(async () =>
        {
            this.Keep(Guid.Empty, mediator.RegisterForNew<MonsterSpawnArea, MapPopulation>(this, static (area, population) => population.AddAsync(area)));
            List<MonsterSpawnArea> areas;
            lock (map.Definition)
            {
                areas = [.. map.Definition.MonsterSpawns];
            }

            foreach (var area in areas)
            {
                this.Watch(area);
                await this.SpawnAsync(area).ConfigureAwait(false);
            }
        });

    /// <summary>Ends the watching. Those who are on the map stay.</summary>
    public void Dispose()
    {
        lock (this._lock)
        {
            this._isDisposed = true;
            foreach (var registration in this._registrations.Values)
            {
                registration.Dispose();
            }

            this._registrations.Clear();
        }
    }

    private ValueTask AddAsync(MonsterSpawnArea added)
    {
        if (added.GameMap?.GetId() != map.Definition.GetId())
        {
            return default;
        }

        return this.RunAsync(async () =>
        {
            // Several servers can have a map with the same definition.
            MonsterSpawnArea area;
            lock (map.Definition)
            {
                var id = added.GetId();
                if (map.Definition.MonsterSpawns.FirstOrDefault(x => x.GetId() == id) is { } known)
                {
                    area = known;
                }
                else
                {
                    area = added.Clone(gameContext.Configuration);
                    map.Definition.MonsterSpawns.Add(area);
                }
            }

            if (!this.IsWatched(area))
            {
                this.Watch(area);
                await this.SpawnAsync(area).ConfigureAwait(false);
            }
        });
    }

    private ValueTask ChangeAsync(Action apply, MonsterSpawnArea area)
        => this.RunAsync(async () =>
        {
            await this.LeaveAsync(area).ConfigureAwait(false);
            apply();
            await this.SpawnAsync(area).ConfigureAwait(false);
        });

    private ValueTask RemoveAsync(MonsterSpawnArea area)
        => this.RunAsync(async () =>
        {
            await this.LeaveAsync(area).ConfigureAwait(false);
            lock (map.Definition)
            {
                map.Definition.MonsterSpawns.Remove(area);
            }

            lock (this._lock)
            {
                this._registrations.Remove(area.GetId());
            }
        });

    private async ValueTask RunAsync(Func<ValueTask> action)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!this._isDisposed)
            {
                await action().ConfigureAwait(false);
            }
        }
        finally
        {
            this._turn.Release();
        }
    }

    private bool IsWatched(MonsterSpawnArea area)
    {
        lock (this._lock)
        {
            return this._registrations.ContainsKey(area.GetId());
        }
    }

    private void Watch(MonsterSpawnArea area)
        => this.Keep(
            area.GetId(),
            mediator.RegisterObject<MonsterSpawnArea, MapPopulation>(
                area,
                this,
                static (apply, changed, population) => population.ChangeAsync(apply, changed),
                static (deleted, population) => population.RemoveAsync(deleted)));

    private void Keep(Guid id, IDisposable registration)
    {
        lock (this._lock)
        {
            if (!this._isDisposed)
            {
                this._registrations[id] = registration;
                return;
            }
        }

        registration.Dispose();
    }

    private async ValueTask SpawnAsync(MonsterSpawnArea area)
    {
        if (area.SpawnTrigger == SpawnTrigger.Automatic && !this._isDisposed)
        {
            await spawnAsync(area, this._npcs[area.GetId()] = []).ConfigureAwait(false);
        }
    }

    private async ValueTask LeaveAsync(MonsterSpawnArea area)
    {
        if (!this._npcs.Remove(area.GetId(), out var npcs))
        {
            return;
        }

        foreach (var npc in npcs)
        {
            (npc as IDisposable)?.Dispose();
            await map.RemoveAsync(npc).ConfigureAwait(false);
        }
    }
}
