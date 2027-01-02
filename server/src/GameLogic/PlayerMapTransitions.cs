// <copyright file="PlayerMapTransitions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// The map transitions of a <see cref="Player"/>: teleporting, warping, respawning, and the
/// handshake with the game client which loads the new map.
/// </summary>
internal sealed class PlayerMapTransitions
{
    /// <summary>
    /// How long a map change waits for a running action of the player before it closes the player's windows anyway.
    /// </summary>
    private static readonly TimeSpan CloseWindowsTimeout = TimeSpan.FromSeconds(5);

    private readonly Player _player;

    private readonly PlayerMovement _movement;

    private readonly PlayerSummon _summon;

    /// <summary>
    /// Whether a <see cref="RecoverFromBlockedSpawnAsync"/> is currently in progress, so that a
    /// nested one does not warp again. See there for why that recursion is fatal.
    /// </summary>
    private bool _isRecoveringFromBlockedSpawn;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerMapTransitions"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="movement">The movement of the player.</param>
    /// <param name="summon">The summon of the player.</param>
    public PlayerMapTransitions(Player player, PlayerMovement movement, PlayerSummon summon)
    {
        this._player = player;
        this._movement = movement;
        this._summon = summon;
    }

    /// <summary>
    /// Teleports the player to the specified target with the specified skill animation.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="teleportSkill">The teleport skill.</param>
    public async Task TeleportAsync(Point target, Skill teleportSkill)
    {
        var player = this._player;
        if (!player.IsAlive)
        {
            return;
        }

        var initialMap = player.CurrentMap;
        player.IsTeleporting = true;
        try
        {
            await (player.SkillCancelTokenSource?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);

            await this._movement.StopWalkingAsync().ConfigureAwait(false);
            await this._movement.ResetMovementStateAsync().ConfigureAwait(false);

            // Meanwhile, area skills hit the player at the target, not at the place which it already left.
            var previous = player.Position;
            player.Position = target;

            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, player, teleportSkill, true), true).ConfigureAwait(false);

            await Task.Delay(300).ConfigureAwait(false);
            if (!player.IsAlive || !ReferenceEquals(player.CurrentMap, initialMap) || !player.IsTeleporting)
            {
                return;
            }

            await player.ForEachWorldObserverAsync<IObjectsOutOfScopePlugIn>(p => p.ObjectsOutOfScopeAsync(player.GetAsEnumerable()), false).ConfigureAwait(false);

            await Task.Delay(1500).ConfigureAwait(false);
            if (!player.IsAlive || !ReferenceEquals(player.CurrentMap, initialMap) || !player.IsTeleporting)
            {
                return;
            }

            await player.InvokeViewPlugInAsync<ITeleportPlugIn>(p => p.ShowTeleportedAsync(target)).ConfigureAwait(false);

            // We need to restore the previous position to make the Moving on the map data structure work correctly.
            player.Position = previous;
            if (player.CurrentMap is { } map && ReferenceEquals(map, initialMap))
            {
                await this._movement.MoveOnMapAsync(map, target, MoveType.Teleport).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            player.Logger.LogWarning(e, "Error during teleport");
        }

        player.IsTeleporting = false;
    }

    /// <summary>
    /// Teleports the player to the specified target map and point.
    /// </summary>
    /// <param name="targetMap">The target map for teleportation.</param>
    /// <param name="targetPoint">The target coordinate in the target map.</param>
    public async Task TeleportToMapAsync(GameMap targetMap, Point targetPoint)
    {
        var player = this._player;
        if (!player.IsAlive)
        {
            return;
        }

        player.IsTeleporting = true;
        try
        {
            await (player.SkillCancelTokenSource?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);

            await this._movement.StopWalkingAsync().ConfigureAwait(false);

            await player.ForEachWorldObserverAsync<IObjectsOutOfScopePlugIn>(p => p.ObjectsOutOfScopeAsync(player.GetAsEnumerable()), false).ConfigureAwait(false);

            if (player.IsAlive)
            {
                ExitGate tempGate = new()
                {
                    Map = targetMap.Definition,
                    X1 = targetPoint.X,
                    X2 = targetPoint.X,
                    Y1 = targetPoint.Y,
                    Y2 = targetPoint.Y,
                };

                await this.WarpToAsync(tempGate).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            player.Logger.LogWarning(e, "Error during teleport");
        }

        player.IsTeleporting = false;
    }

    /// <summary>
    /// Moves the player to the specified gate.
    /// </summary>
    /// <param name="gate">The gate to which the player should be moved.</param>
    public async ValueTask WarpToAsync(ExitGate gate)
    {
        var player = this._player;
        if (player.PlayerState.CurrentState.IsDisconnectedOrFinished() || player.SelectedCharacter is null)
        {
            return;
        }

        var isRespawnOnSameMap = object.Equals(player.CurrentMap?.Definition, gate.Map);

        // A common guard for all warps, because an instance of the map may still exist after the map got deactivated.
        if (!isRespawnOnSameMap && gate.Map is { IsActive: false } inactiveMap)
        {
            player.Logger.LogWarning("Player {player} can't be warped to the inactive map {map}.", player, inactiveMap);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MapIsNotActive)).ConfigureAwait(false);
            return;
        }

        // The windows of the NPCs, the trades and the party requests belong to the previous place.
        await player.EndInteractionsAsync().ConfigureAwait(false);
        await this.CloseWindowsAsync().ConfigureAwait(false);
        if (!await this.TryRemoveFromCurrentMapAsync(isRespawnOnSameMap).ConfigureAwait(false))
        {
            return;
        }

        await this.PlaceAtGateAsync(gate).ConfigureAwait(false);

        // The state changes before the map is left. Otherwise, a ready message of the client which arrives in between (e.g. of
        // the previous map change) lets the player enter the map first, and the state of the map change would stay afterwards:
        // the player could fight there, but never die.
        var isInGame = !player.PlayerState.CurrentState.IsDisconnectedOrFinished();
        if (isInGame)
        {
            await player.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.ChangingMap).ConfigureAwait(false);
        }

        player.CurrentMap = null; // Will be set again, when the client acknowledged the map change by F3 12 packet.

        if (isInGame)
        {
            player.ForgetDialogOfPreviousMap();
            await player.InvokeViewPlugInAsync<IMapChangePlugIn>(p => p.MapChangeAsync()).ConfigureAwait(false);
        }

        // after this, the Client will send us a F3 12 packet, to tell us it loaded
        // the map and is ready to receive the new meet player/monster etc.
        // Then ClientReadyAfterMapChange is called.
    }

    /// <summary>
    /// Moves the player to its spawn gate, usually the safe zone of the current map.
    /// </summary>
    public async ValueTask WarpToSafezoneAsync()
    {
        await this.WarpToAsync(await this.GetSpawnGateOfCurrentMapAsync().ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>
    /// Respawns the player at the specified gate.
    /// </summary>
    /// <param name="gate">The gate at which the player should be respawned.</param>
    public async ValueTask RespawnAtAsync(ExitGate gate)
    {
        var player = this._player;
        var isRespawnOnSameMap = object.Equals(player.CurrentMap?.Definition, gate.Map);

        // The death did it already, but a living player can be moved this way as well.
        await player.EndInteractionsAsync().ConfigureAwait(false);
        await this.CloseWindowsAsync().ConfigureAwait(false);
        if (!await this.TryRemoveFromCurrentMapAsync(isRespawnOnSameMap).ConfigureAwait(false))
        {
            return;
        }

        player.ThrowNotInitializedProperty(player.SelectedCharacter is null, nameof(player.SelectedCharacter));
        player.SelectedCharacter.ThrowNotInitializedProperty(player.SelectedCharacter.CurrentMap is null, nameof(player.SelectedCharacter.CurrentMap));
        await this.PlaceAtGateAsync(gate).ConfigureAwait(false);
        player.ClearRespawnAfterDeathToken();

        if (player.ViewPlugIns.GetPlugIn<IRespawnAfterDeathPlugIn>() is { } respawnPlugIn)
        {
            // Older clients use a separate packet for the respawn, while newer don't.
            // It requires a slightly different logic.
            var map = await this.GetMapToEnterAsync(player.SelectedCharacter!.CurrentMap!).ConfigureAwait(false) ?? throw new InvalidOperationException("Current map not found.");
            player.CurrentMap = map;
            await respawnPlugIn.RespawnAsync().ConfigureAwait(false);
            player.ForgetDialogOfPreviousMap();
            player.RestoreHealthIfNoneIsLeft();
            await this.EndDialogOfPreviousMapAsync().ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
            player.IsAlive = true;
            await this.TryAddToMapAsync(map).ConfigureAwait(false);
        }
        else
        {
            await player.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.ChangingMap).ConfigureAwait(false); // Before the map is left, see WarpToAsync.
            player.CurrentMap = null; // Will be set again, when the client acknowledged the map change by F3 12 packet.
            player.ForgetDialogOfPreviousMap();
            await player.InvokeViewPlugInAsync<IMapChangePlugIn>(p => p.MapChangeAsync()).ConfigureAwait(false);

            // after this, the Client will send us a F3 12 packet, to tell us it loaded
            // the map and is ready to receive the new meet player/monster etc.
            // Then ClientReadyAfterMapChange is called.
        }
    }

    /// <summary>
    /// Signals that the game client of the player is ready after a map change (data has been loaded etc.).
    /// In this event, the player enters the game map on the server side and interacts with the other objects.
    /// </summary>
    public async ValueTask ClientReadyAfterMapChangeAsync()
    {
        var player = this._player;
        player.ThrowNotInitializedProperty(player.SelectedCharacter is null, nameof(player.SelectedCharacter));
        player.SelectedCharacter.ThrowNotInitializedProperty(player.SelectedCharacter.CurrentMap is null, nameof(player.SelectedCharacter.CurrentMap));

        if (player.CurrentMap is not null)
        {
            // Guard against a repeated F3 12 (client ready after map change) packet.
            // A map change usually leaves CurrentMap null until this handler assigns it,
            // so a non-null value means the handler already ran. The exception is the
            // IRespawnAfterDeathPlugIn branch of RespawnAtAsync, which assigns CurrentMap
            // and adds the player itself; a trailing packet is redundant there as well.
            // Without this guard, a duplicate packet adds the player (and its summon) to
            // the area of interest a second time, which the bucket does not deduplicate.
            player.Logger.LogWarning("Ignoring client-ready packet: player {0} is already on map {1}.", player, player.CurrentMap);
            await player.EndStateOfMapChangeAsync().ConfigureAwait(false);
            return;
        }

        if (player.CurrentMiniGame is { } currentMiniGame)
        {
            player.CurrentMap = currentMiniGame.Map;
        }
        else if (await this.GetMapToEnterAsync(player.SelectedCharacter.CurrentMap).ConfigureAwait(false) is { } map)
        {
            player.CurrentMap = map;
        }
        else
        {
            // The warp starts another map change, which ends up here again when it completed.
            await this.WarpToHomeMapAsync().ConfigureAwait(false);
            return;
        }

        player.RestoreHealthIfNoneIsLeft();
        await this.EndDialogOfPreviousMapAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;

        if (player.CurrentMiniGame?.GetEntrySpawnPosition(player) is { } spawnPosition)
        {
            player.SelectedCharacter.PositionX = spawnPosition.X;
            player.SelectedCharacter.PositionY = spawnPosition.Y;
        }

        if (player.CurrentMap is not { } enteredMap || !await this.TryAddToMapAsync(enteredMap).ConfigureAwait(false))
        {
            return;
        }

        if (!enteredMap.Terrain.WalkMap[player.SelectedCharacter.PositionX, player.SelectedCharacter.PositionY]
            && await this.RecoverFromBlockedSpawnAsync().ConfigureAwait(false))
        {
            // The warp starts another map change, which adds the summon again when it completed.
            return;
        }

        // A walk which arrived between the two maps was dropped, but the client moved its hero for it already.
        await this._movement.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
        await this._summon.AddToMapAsync(enteredMap).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the player from its current map, e.g. when it leaves the game.
    /// </summary>
    public async ValueTask RemoveFromCurrentMapAsync()
    {
        var player = this._player;
        if (player.CurrentMap is { } map)
        {
            await map.RemoveAsync(player).ConfigureAwait(false);
            player.SetCurrentMapSilently(null);
        }
    }

    /// <summary>
    /// Gets the gate at which the player is spawned. Plugins of the
    /// <see cref="IPlayerSpawnGateSelectionPlugIn"/> can provide a gate of their game feature;
    /// otherwise, it's the safezone gate of the current map.
    /// </summary>
    /// <returns>The spawn gate.</returns>
    /// <exception cref="InvalidOperationException">The current map is not set, or has no spawn gate.</exception>
    public async ValueTask<ExitGate> GetSpawnGateOfCurrentMapAsync()
    {
        var player = this._player;

        // While a map change waits for the client's acknowledgement (F3 12), CurrentMap is null;
        // the character's map is then the one being entered. A disconnect or the end of a mini game
        // in that moment still needs the spawn gate.
        var currentMapDefinition = player.CurrentMap?.Definition ?? player.SelectedCharacter?.CurrentMap;
        if (currentMapDefinition is null)
        {
            throw new InvalidOperationException("CurrentMap is not set. Can't determine spawn gate.");
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerSpawnGateSelectionPlugIn>() is { } plugInPoint)
        {
            var args = new SpawnGateSelectionArgs();
            await plugInPoint.SelectSpawnGateAsync(player, args).ConfigureAwait(false);
            if (args.Gate is { } selectedGate)
            {
                return selectedGate;
            }
        }

        // Usually the safezone map or the current map, but never an inactive map, as long as there is an active one.
        var spawnTargetMapDefinition = player.GameContext.Configuration.GetActiveSpawnMap(
                                           currentMapDefinition.SafezoneMap,
                                           currentMapDefinition,
                                           player.SelectedCharacter?.CharacterClass?.HomeMap)
                                       ?? currentMapDefinition;
        var targetMap = await player.GameContext.GetMapAsync((ushort)spawnTargetMapDefinition.Number, false).ConfigureAwait(false);
        return targetMap?.SafeZoneSpawnGate
               ?? spawnTargetMapDefinition.GetSafezoneGate()
               ?? throw new InvalidOperationException($"Game map {spawnTargetMapDefinition} has no spawn gate.");
    }

    /// <summary>
    /// Places the player (and its summon) at the specified gate.
    /// </summary>
    /// <param name="gate">The gate.</param>
    internal async ValueTask PlaceAtGateAsync(ExitGate gate)
    {
        var player = this._player;
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        var terrain = await this.GetTerrainAsync(gate.Map).ConfigureAwait(false);
        var landingPoint = GetLandingPoint(gate, terrain);
        character.PositionX = landingPoint.X;
        character.PositionY = landingPoint.Y;
        character.CurrentMap = gate.Map;
        player.Rotation = gate.Direction;

        await this._movement.ResetMovementStateAsync().ConfigureAwait(false);

        this._summon.PlaceAtGate(gate, terrain);
    }

    /// <summary>
    /// Adds the player to the map, unless it leaves the game in this moment. The respawn after a death runs by its own
    /// timer, so the disconnect may have removed the player from the map already; then nobody would remove it again, and
    /// it would stand there until the server restarts.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c>, if the player is on the map.</returns>
    private async ValueTask<bool> TryAddToMapAsync(GameMap map)
    {
        var player = this._player;
        await map.AddAsync(player).ConfigureAwait(false);
        if (!player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            // A disconnect from now on finds the player on the map.
            return true;
        }

        await map.RemoveAsync(player).ConfigureAwait(false);
        player.SetCurrentMapSilently(null);
        return false;
    }

    /// <summary>
    /// Gets a random landing point of the gate on which the player can stand. Some gates have blocked cells
    /// (Lorencia's town gate: 52 of 306). A landing on one was found only when the client was ready on the new map,
    /// and the player was warped again (<see cref="RecoverFromBlockedSpawnAsync"/>): the client's first walk on the
    /// map then arrived between two maps, was dropped, and the hero was put back a second later.
    /// </summary>
    /// <param name="gate">The gate.</param>
    /// <param name="terrain">The terrain of the gate's map.</param>
    /// <returns>The landing point; a blocked one only if the gate has no walkable cell.</returns>
    private static Point GetLandingPoint(ExitGate gate, GameMapTerrain? terrain)
    {
        // A random walkable cell, not GameMapTerrain.GetWalkableCoordinate: that one gives the gate's first
        // walkable cell, so every arriving player would stand on the same cell.
        return gate.GetRandomWalkablePoint(terrain);
    }

    /// <summary>
    /// Gets the terrain of the map: the one of its running instance (the player's mini game, or the map hosted by this
    /// game server), otherwise read from the map's definition.
    /// </summary>
    /// <param name="definition">The definition of the map.</param>
    /// <returns>The terrain; <c>null</c>, if there is no definition or it has no terrain data.</returns>
    private async ValueTask<GameMapTerrain?> GetTerrainAsync(GameMapDefinition? definition)
    {
        if (definition is null)
        {
            return null;
        }

        var player = this._player;
        if (player.CurrentMiniGame?.Map is { } miniGameMap && miniGameMap.Definition.Number == definition.Number)
        {
            return miniGameMap.Terrain;
        }

        if (await player.GameContext.GetMapAsync(definition.Number.ToUnsigned(), false).ConfigureAwait(false) is { } hostedMap)
        {
            return hostedMap.Terrain;
        }

        return ExitGateExtensions.GetDefinitionTerrain(definition);
    }

    /// <summary>
    /// Gets the instance of the map which the player enters. Usually, it's hosted by the own game
    /// server of the player. If not, the player enters it on another game server which hosts it,
    /// see <see cref="IMapHostLocator"/>.
    /// </summary>
    /// <param name="mapDefinition">The definition of the map.</param>
    /// <returns>The map instance; or <c>null</c>, if no available game server hosts the map.</returns>
    private async ValueTask<GameMap?> GetMapToEnterAsync(GameMapDefinition mapDefinition)
    {
        var player = this._player;
        var mapNumber = mapDefinition.Number.ToUnsigned();

        // A mini game runs on its own instance of the map, which can't be resolved by the map number -
        // that one always returns the regular instance. Without this, a player who respawns during a
        // mini game lands on an empty copy of the map, invisible to the other participants.
        if (player.CurrentMiniGame?.Map is { } miniGameMap && miniGameMap.Definition.Number == mapDefinition.Number)
        {
            return miniGameMap;
        }

        if (await player.GameContext.GetMapAsync(mapNumber).ConfigureAwait(false) is { } hostedMap)
        {
            return hostedMap;
        }

        if (player.GameContext is not IGameServerContext { MapHostLocator: { } locator } serverContext
            || await locator.LocateAsync(serverContext, mapNumber).ConfigureAwait(false) is not { } host)
        {
            return null;
        }

        if (host.Map is null)
        {
            player.Logger.LogWarning("Map {0} is hosted by game server {1} of another process, which player {2} can't switch to yet.", mapDefinition, host.ServerId, player);
        }

        return host.Map;
    }

    /// <summary>
    /// Warps the player to the safezone of its home map, because no available game server hosts the
    /// map which it should enter. That happens, when the map is only hosted by a game server which
    /// is currently stopped.
    /// </summary>
    private async ValueTask WarpToHomeMapAsync()
    {
        var player = this._player;
        var unavailableMap = player.SelectedCharacter!.CurrentMap!;
        if (player.SelectedCharacter.CharacterClass?.HomeMap is not { IsActive: true } homeMap
            || homeMap == unavailableMap
            || homeMap.GetSafezoneGate() is not { } homeGate)
        {
            throw new InvalidOperationException($"Map {unavailableMap} is not hosted by any available game server.");
        }

        player.Logger.LogWarning("Map {0} is not hosted by any available game server, warping player {1} to its home map {2}.", unavailableMap, player, homeMap);
        await this.WarpToAsync(homeGate).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the items of a crafting dialog which was open when the player left the previous map: the client doesn't
    /// close it then. It's done before the player can pick up, sell or drop something on the new map, because the backup
    /// of the dialog would take that back when the player leaves the game.
    /// </summary>
    private async ValueTask EndDialogOfPreviousMapAsync()
    {
        try
        {
            await this._player.RunPersistenceExclusiveAsync(() => TemporaryStorageReturner.EndDialogAsync(this._player)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The player still has to enter the map. Items which are left are returned when the player leaves the game.
            this._player.Logger.LogError(ex, "Couldn't return the items of the crafting dialog of player {Player} after a map change.", this._player);
        }
    }

    /// <summary>
    /// Ends an open trade and closes the window of an NPC before the player leaves its map. The game client closes its
    /// windows with the map, too, and doesn't tell the server about it.
    /// </summary>
    private async ValueTask CloseWindowsAsync()
    {
        var player = this._player;
        await player.CloseTradeIfNeededAsync().ConfigureAwait(false);
        if (player.OpenedNpc is null && player.BackupInventory is null && player.Vault is null)
        {
            return;
        }

        // The map change may come from another player or a timer while an action of this player (e.g. a mix) is running.
        using var timeout = new CancellationTokenSource(CloseWindowsTimeout);
        try
        {
            await player.RunPersistenceExclusiveAsync(this.CloseNpcWindowAsync, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            // Do not mutate OpenedNpc / Vault / TemporaryStorage without holding the persistence lock while a mix may still run.
            // ReturnCraftingItemsAfterMapChangeAsync (or the next close/logout) will safely return items under the lock.
            player.Logger.LogWarning("An action of {player} didn't end in time; skipping unlocked NPC window teardown during map change.", player);
        }
    }

    private async ValueTask CloseNpcWindowAsync()
    {
        var player = this._player;
        var npc = player.OpenedNpc;
        player.OpenedNpc = null;
        player.Vault = null;
        player.BackupInventory = null;

        if (player.TemporaryStorage is { } temporaryStorage && temporaryStorage.Items.Any() && player.Inventory is { } inventory)
        {
            if (await inventory.TryTakeAllAsync(temporaryStorage).ConfigureAwait(false))
            {
                await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            }
            else
            {
                // They stay there, like after closing the window by hand: the next window shows them, and they are
                // returned when the player leaves the game.
                player.Logger.LogWarning("Could not return the items of the NPC window of {player} to the inventory at a map change.", player);
            }
        }

        if (npc is not null)
        {
            await player.InvokeViewPlugInAsync<INpcDialogClosedPlugIn>(p => p.DialogClosedAsync(npc.Definition)).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> TryRemoveFromCurrentMapAsync(bool willRespawnOnSameMap)
    {
        var player = this._player;
        var currentMap = player.CurrentMap;
        if (currentMap is null)
        {
            return true;
        }

        if (willRespawnOnSameMap)
        {
            await currentMap.InitRespawnAsync(player).ConfigureAwait(false);
        }
        else
        {
            await currentMap.RemoveAsync(player).ConfigureAwait(false);
        }

        player.IsAlive = false;
        player.IsTeleporting = false;
        await this._movement.StopWalkingAsync().ConfigureAwait(false);
        await player.ClearObservingObjectsListAsync().ConfigureAwait(false);
        await this._summon.RemoveFromMapAsync(currentMap).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Recovers a player which was placed on a non-walkable tile, by warping it to its safezone.
    /// That warp re-enters <see cref="ClientReadyAfterMapChangeAsync"/>: for a player with a game
    /// client the re-entry arrives later and on a fresh stack, with its F3 12 packet - but a
    /// connection-less player (an <see cref="Offline.OfflinePlayer"/>, i.e. a bot) gets it inline
    /// from <see cref="Offline.OfflineMapChangePlugIn"/>. Since <see cref="PlaceAtGateAsync"/>
    /// rolls the position within the gate only once and never retries, a safezone spawn gate
    /// without a single walkable tile recursed until the stack overflowed - taking the whole game
    /// server process down with it. The recovery therefore warps at most once per such re-entry: a
    /// nested attempt places the player on a walkable tile of the map it already stands on instead.
    /// This bounds the recursion, which is what took the process down. It does not bound the case of
    /// a player with a game client, whose re-entry arrives on a later, fresh stack with this flag
    /// already reset - such a player can still be warped back and forth between two blocked gates,
    /// exactly as before, which is a stuck client rather than a dead server.
    /// </summary>
    /// <returns>True, if the player was warped; false, if it was placed on this map instead.</returns>
    private async ValueTask<bool> RecoverFromBlockedSpawnAsync()
    {
        var player = this._player;
        if (!this._isRecoveringFromBlockedSpawn)
        {
            this._isRecoveringFromBlockedSpawn = true;
            try
            {
                await this.WarpToSafezoneAsync().ConfigureAwait(false);
                return true;
            }
            finally
            {
                this._isRecoveringFromBlockedSpawn = false;
            }
        }

        if (player.CurrentMap is not { } map)
        {
            return false;
        }

        // No warp here - warping is exactly what would recurse. The terrain of the map we stand on
        // is already parsed, so we just step to a tile we can actually stand on.
        // Not RandomWalkableCoordinate: that samples the monster spawn points, which exclude every
        // safezone tile by construction - it would drop a player who is being recovered into a
        // hunting ground, and report failure on a map which is nothing but safezone.
        var target = map.Terrain.GetWalkableCoordinate(map.SafeZoneSpawnGate) ?? map.Terrain.AnyWalkableCoordinate;
        if (target is not { } point)
        {
            player.Logger.LogError("Map {0} has no walkable tile at all - player {1} stays on a blocked one.", map, player);
            return false;
        }

        player.Logger.LogWarning("Spawn gate of map {0} is blocked - placing player {1} at {2} instead of warping again.", map, player, point);
        await player.MoveAsync(point).ConfigureAwait(false);
        return false;
    }
}
