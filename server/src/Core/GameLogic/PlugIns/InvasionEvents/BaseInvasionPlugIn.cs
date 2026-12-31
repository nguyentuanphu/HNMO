// <copyright file="BaseInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Base class for invasions: monsters which come to some maps for a while, and don't come back after their death.</summary>
/// <typeparam name="TConfiguration">The type of the settings.</typeparam>
/// <remarks>Whoever still lives at the end disappears.</remarks>
public abstract class BaseInvasionPlugIn<TConfiguration> : PeriodicTaskBasePlugIn<TConfiguration, InvasionGameServerState>, IObjectAddedToMapPlugIn, IAttackableGotKilledPlugIn, IInvasionScheduleSpawns
    where TConfiguration : PeriodicInvasionConfiguration
{
    private readonly IRandomizer? _random;

    /// <summary>Initializes a new instance of the <see cref="BaseInvasionPlugIn{TConfiguration}"/> class.</summary>
    /// <param name="random">The random source; by default the static one.</param>
    protected BaseInvasionPlugIn(IRandomizer? random = null) => this._random = random;

    /// <inheritdoc />
    public PeriodicInvasionConfiguration ScheduleSpawns => this.Settings;

    /// <summary>Gets the event which the clients show, if there is one.</summary>
    protected virtual MapEventType? EventType => null;

    /// <summary>Gets the numbers of the maps on which the clients show it.</summary>
    protected virtual IReadOnlyList<ushort> EventDisplayMapIds => [];

    /// <summary>Gets a value indicating whether the clients only show it on the announced maps.</summary>
    protected virtual bool IsEventOnlyOnAnnouncedMaps => false;

    /// <summary>Gets the number of the monster whose map everybody is told, if there is one.</summary>
    protected virtual ushort? AnnouncedMonsterId => null;

    private IRandomizer Random => this._random ?? Rand.GetRandomizer();

    /// <inheritdoc />
    /// <remarks>Whoever comes to a map with the event sees it, too.</remarks>
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
        => addedObject is Player player && this.GetState(player.GameContext) is { State: PeriodicTaskState.Started, Spawns.Count: > 0 } state && this.IsShownOn(state, map)
            ? this.ShowAsync(player, true)
            : default;

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is not NonPlayerCharacter monster
            || (killer as Player ?? killer.Owner as Player) is not { } player)
        {
            return;
        }

        var state = this.GetState(player.GameContext);
        if (!state.Monsters.TryRemove(monster, out var mob) || !mob.AnnounceDeath)
        {
            return;
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        players.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.InvasionMonsterDefeated, player.Name, monster.CurrentMap.Definition.Name, monster.Definition.Designation));

        if (player.SelectedCharacter is { } character)
        {
            await ExtraEventPrizesPlugIn.TryAwardAsync(
                player,
                ExtraEventPrizeKind.Invasion,
                $"extraprize:invasion:{state.RunId:N}:{monster.Id}:{character.Id:N}").ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override InvasionGameServerState CreateState(IGameContext gameContext) => new(gameContext);

    /// <inheritdoc />
    /// <remarks>What this realm doesn't have is left out.</remarks>
    protected override ValueTask OnPrepareAsync(InvasionGameServerState state)
    {
        state.RunId = GuidV7.NewGuid();
        var configuration = state.Context.Configuration;
        var maps = configuration.Maps.Where(x => x.IsActive).Select(x => (ushort)x.Number).ToHashSet();
        List<(InvasionSpawnConfiguration Mob, IReadOnlyList<ushort> MapIds)> mobs =
        [
            .. from mob in this.Settings.Mobs
               where this.CanPrepareMonster(state.Context, mob.MonsterId)
               let mapIds = mob.MapIds.Where(maps.Contains).Distinct().ToList()
               where mapIds.Count > 0
               select (mob, (IReadOnlyList<ushort>)mapIds),
        ];
        if (this.Settings.ForceSingleMap && mobs.Count > 0)
        {
            var source = mobs.Find(x => x.Mob.MonsterId == this.AnnouncedMonsterId);
            var map = this.Draw(source.Mob is null ? mobs[0].MapIds : source.MapIds);
            state.Spawns = [.. mobs.Select(x => (x.Mob, (IReadOnlyList<ushort>)[map]))];
        }
        else
        {
            state.Spawns = [.. mobs.Select(x => x.Mob.MapStrategy == SpawnMapStrategy.AllMaps ? x : (x.Mob, [this.Draw(x.MapIds)]))];
        }

        state.AnnouncedMapIds = this.SelectAnnouncedMaps(state);
        return default;
    }

    /// <inheritdoc />
    protected override async ValueTask OnPreparedAsync(InvasionGameServerState state)
    {
        if (state.Spawns.Count > 0)
        {
            await ShowToAllAsync(state, this.Settings.StartMessage).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnStartedAsync(InvasionGameServerState state)
    {
        if (state.Spawns.Count == 0)
        {
            return;
        }

        foreach (var (mob, mapIds) in state.Spawns)
        {
            foreach (var mapId in mapIds)
            {
                await this.SpawnAsync(state, mob, mapId).ConfigureAwait(false);
            }
        }

        await this.ShowEventAsync(state, true).ConfigureAwait(false);
        if (state.Context.PlugInManager.GetPlugInPoint<IInvasionStartedPlugIn>() is { } plugIn)
        {
            await plugIn.InvasionStartedAsync(state.Context, this, [.. GetAnnouncedMaps(state)]).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnFinishedAsync(InvasionGameServerState state)
    {
        foreach (var npc in state.Monsters.Keys)
        {
            state.Monsters.TryRemove(npc, out _);
            (npc as IDisposable)?.Dispose();
            await npc.CurrentMap.RemoveAsync(npc).ConfigureAwait(false);
        }

        if (state.Spawns.Count == 0)
        {
            return;
        }

        await this.ShowEventAsync(state, false).ConfigureAwait(false);
        await ShowToAllAsync(state, this.Settings.EndMessage).ConfigureAwait(false);
        if (state.Context.PlugInManager.GetPlugInPoint<IInvasionEndedPlugIn>() is { } plugIn)
        {
            await plugIn.InvasionEndedAsync(state.Context, this).ConfigureAwait(false);
        }
    }

    /// <summary>Checks whether <paramref name="monsterId"/> may participate in this invasion run.</summary>
    /// <param name="context">The active game context.</param>
    /// <param name="monsterId">The configured monster or NPC number.</param>
    /// <returns><c>true</c> if the definition is active or synthesized by this plug-in.</returns>
    protected virtual bool CanPrepareMonster(IGameContext context, ushort monsterId)
        => context.Configuration.Monsters.Any(x => x.IsActive && x.Number == monsterId);

    /// <summary>Resolves the monster or NPC definition to spawn for <paramref name="monsterId"/>.</summary>
    /// <param name="context">The active game context.</param>
    /// <param name="monsterId">The configured monster or NPC number.</param>
    /// <returns>The active definition, or <c>null</c> if unavailable.</returns>
    protected virtual MonsterDefinition? ResolveMonsterDefinition(IGameContext context, ushort monsterId)
        => context.Configuration.Monsters.FirstOrDefault(x => x.IsActive && x.Number == monsterId);

    private static GameMapDefinition? FindMap(IGameContext context, ushort number)
        => context.Configuration.Maps.Where(x => x.IsActive && x.Number == number).MinBy(x => x.Discriminator);

    private static IEnumerable<GameMapDefinition> GetAnnouncedMaps(InvasionGameServerState state) => state.AnnouncedMapIds.Select(x => FindMap(state.Context, x)).OfType<GameMapDefinition>();

    private static string GetMapNames(InvasionGameServerState state) => string.Join(", ", GetAnnouncedMaps(state).Select(x => x.Name.ToString()).Where(x => !string.IsNullOrEmpty(x)));

    private static async ValueTask ShowToAllAsync(InvasionGameServerState state, LocalizedString message)
        => (await state.Context.GetPlayersAsync().ConfigureAwait(false)).ShowMessage(() => message.ToString()?.Replace("{mapName}", GetMapNames(state), StringComparison.Ordinal));

    private ushort Draw(IReadOnlyList<ushort> mapIds) => mapIds[mapIds.Count > 1 ? this.Random.NextInt(0, mapIds.Count) : 0];

    private IReadOnlyList<ushort> SelectAnnouncedMaps(InvasionGameServerState state)
    {
        if (state.Spawns.FirstOrDefault(x => x.Mob.MonsterId == this.AnnouncedMonsterId) is { Mob: not null } announced)
        {
            return announced.MapIds;
        }

        var used = state.MapIds;
        var shown = this.EventDisplayMapIds.Where(used.Contains).ToList();
        return shown.Count > 0 ? [this.Draw(shown)]
            : used.Count > 0 ? [used.Min()]
            : [];
    }

    private async ValueTask SpawnAsync(InvasionGameServerState state, InvasionSpawnConfiguration mob, ushort mapId)
    {
        if (state.Context is not GameContext context
            || FindMap(context, mapId) is not { } mapDefinition
            || this.ResolveMonsterDefinition(context, mob.MonsterId) is not { } definition
            || await context.GetMapAsync(mapDefinition).ConfigureAwait(false) is not { } map)
        {
            return;
        }

        for (var i = 0; i < mob.Count; i++)
        {
            var place = mob is { X: { } x, Y: { } y } ? new(x, y) : map.Terrain.RandomWalkableCoordinate(this.Random);
            if (place is not { } point)
            {
                return;
            }

            var area = new MonsterSpawnArea
            {
                MonsterDefinition = definition,
                GameMap = mapDefinition,
                X1 = point.X,
                X2 = point.X,
                Y1 = point.Y,
                Y2 = point.Y,
                Quantity = 1,
                SpawnTrigger = SpawnTrigger.OnceAtEventStart,
            };
            await context.MapInitializer.InitializeSpawnAsync(map, area, null, npc => state.Monsters.TryAdd(npc, mob)).ConfigureAwait(false);
        }
    }

    private bool IsShownOn(InvasionGameServerState state, GameMap map)
    {
        var number = (ushort)map.Definition.Number;
        return this.EventType is not null && this.EventDisplayMapIds.Contains(number) && (!this.IsEventOnlyOnAnnouncedMaps || state.AnnouncedMapIds.Contains(number));
    }

    private async ValueTask ShowEventAsync(InvasionGameServerState state, bool isRunning)
    {
        foreach (var player in await state.Context.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.CurrentMap is { } map && this.IsShownOn(state, map))
            {
                await this.ShowAsync(player, isRunning).ConfigureAwait(false);
            }
        }
    }

    private ValueTask ShowAsync(Player player, bool isRunning)
        => player.InvokeViewPlugInAsync<IMapEventStateUpdatePlugIn>(x => x.UpdateStateAsync(isRunning, this.EventType!.Value));
}
