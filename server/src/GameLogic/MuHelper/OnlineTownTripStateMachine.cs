// <copyright file="OnlineTownTripStateMachine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.ComponentModel;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.Pathfinding;

/// <summary>
/// States for an online Auto Play town restock/repair/sell trip.
/// </summary>
public enum OnlineTownTripState
{
    /// <summary>No trip is running.</summary>
    Idle = 0,

    /// <summary>Waiting for the client to finish loading the town map after warping.</summary>
    WaitingForTownMapLoad = 1,

    /// <summary>Player is in town and needs to locate/start walking to a potion merchant.</summary>
    WarpedToTown = 2,

    /// <summary>Player is walking toward the selected merchant NPC via pathfinding.</summary>
    WalkingToMerchant = 3,

    /// <summary>Player is within talking range of the merchant and ready to repair/sell/buy.</summary>
    AtMerchant = 4,

    /// <summary>Merchant interaction finished; player is ready to warp back to the saved hunting spot.</summary>
    ReturningToSpot = 5,

    /// <summary>Waiting for the client to finish loading the hunting map after returning.</summary>
    WaitingForReturnMapLoad = 6,
}

/// <summary>
/// Per-player state machine that drives an online Auto Play town trip on each <see cref="MuHelper"/> tick
/// without blocking or spawning a second timer. Every active state times out after 60 seconds.
/// </summary>
internal sealed class OnlineTownTripStateMachine
{
    /// <summary>Maximum time any active trip state may remain active before ending automatically.</summary>
    public static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Minimum cooldown between two consecutive town trips.</summary>
    public static readonly TimeSpan MinTripInterval = TimeSpan.FromMinutes(5);

    private const int TalkingRange = 3;
    private const int MaxStepsPerWalkChunk = 15;
    private const int PathSearchLimit = 5000;
    private const int MinPotionThreshold = 5;
    private const int MinFreeBagSlots = 4;

    private readonly Player _player;
    private readonly HumanLoopAutoPlayService _humanLoop = new();

    private (GameMapDefinition Map, Point Position)? _savedSpot;
    private short? _expectedTownMapNumber;
    private Point _targetReturnPosition;
    private NonPlayerCharacter? _targetMerchant;
    private DateTimeOffset _stateEnteredAtUtc;
    private DateTimeOffset? _lastTripEndedAtUtc;
    private bool _blockedUntilRestart;
    private bool _didNotHelp;
    private bool _muHelperPausedByTrip;

    /// <summary>Initializes a new instance of the <see cref="OnlineTownTripStateMachine"/> class.</summary>
    public OnlineTownTripStateMachine(Player player)
    {
        this._player = player ?? throw new ArgumentNullException(nameof(player));
    }

    /// <summary>Gets the current state of the town trip.</summary>
    public OnlineTownTripState State { get; private set; } = OnlineTownTripState.Idle;

    /// <summary>Gets whether a town trip is currently running.</summary>
    public bool IsActive => this.State != OnlineTownTripState.Idle;

    /// <summary>Gets whether further trips are paused until Auto Play restarts because the last trip did not help.</summary>
    public bool IsBlockedUntilRestart => this._blockedUntilRestart;

    /// <summary>Gets the saved hunting spot, if one is currently held.</summary>
    internal (GameMapDefinition Map, Point Position)? SavedSpot => this._savedSpot;

    /// <summary>
    /// Forgets the saved spot and resets the active trip state to <see cref="OnlineTownTripState.Idle"/>.
    /// Keeps cooldown/blocked-until-restart flags intact.
    /// </summary>
    public void Reset()
    {
        this._savedSpot = null;
        this._expectedTownMapNumber = null;
        this._targetReturnPosition = default;
        this._targetMerchant = null;
        this._didNotHelp = false;
        this._muHelperPausedByTrip = false;
        this.State = OnlineTownTripState.Idle;
    }

    /// <summary>
    /// Resets both active trip state and cooldown/blocked-until-restart flags (called when MU Helper stops).
    /// </summary>
    public void ResetAll()
    {
        this.Reset();
        this._lastTripEndedAtUtc = null;
        this._blockedUntilRestart = false;
    }

    /// <summary>
    /// Advances the town trip by at most one non-blocking step on the <see cref="MuHelper"/> tick.
    /// </summary>
    public async ValueTask TickAsync(DateTimeOffset nowUtc, MuHelperConfiguration? muHelperConfig = null, CancellationToken cancellationToken = default)
    {
        var currentState = this._player.PlayerState.CurrentState;
        if (currentState == PlayerState.Dead
            || currentState == PlayerState.Disconnected
            || (this.State is not (OnlineTownTripState.WaitingForTownMapLoad or OnlineTownTripState.WaitingForReturnMapLoad) && !this._player.IsAlive))
        {
            this.Reset();
            return;
        }

        if (this.State != OnlineTownTripState.Idle)
        {
            // Every active state ends by itself after 60 seconds.
            if (nowUtc - this._stateEnteredAtUtc >= StateTimeout)
            {
                this._lastTripEndedAtUtc = nowUtc;
                await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                return;
            }

            // While waiting for map load, wait up to the 60s timeout for CurrentMap & EnteredWorld before checking map/state.
            if (this.State is OnlineTownTripState.WaitingForTownMapLoad or OnlineTownTripState.WaitingForReturnMapLoad)
            {
                if (!IsFeatureAndPrefsEnabled(this._player))
                {
                    this._lastTripEndedAtUtc = nowUtc;
                    await this.AbortAndResumeIfPausedAsync(closeDialog: false).ConfigureAwait(false);
                    return;
                }
            }
            else
            {
                // Forget the spot if the player manually changed map while a trip was running.
                if (this._player.CurrentMap?.Definition.Number != this._expectedTownMapNumber)
                {
                    this._lastTripEndedAtUtc = nowUtc;
                    await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                    return;
                }

                // Host switch turned off or forbidden state entered mid-trip -> abort cleanly.
                if (!IsFeatureAndPrefsEnabled(this._player) || IsForbiddenState(this._player))
                {
                    this._lastTripEndedAtUtc = nowUtc;
                    await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                    return;
                }
            }
        }

        switch (this.State)
        {
            case OnlineTownTripState.Idle:
                await this.TryStartTripAsync(nowUtc, cancellationToken).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WaitingForTownMapLoad:
                await this.HandleWaitingForTownMapLoadAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WarpedToTown:
                await this.HandleWarpedToTownAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WalkingToMerchant:
                await this.HandleWalkingToMerchantAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.AtMerchant:
                await this.HandleAtMerchantAsync(nowUtc, cancellationToken).ConfigureAwait(false);
                break;

            case OnlineTownTripState.ReturningToSpot:
                await this.HandleReturningToSpotAsync(nowUtc, muHelperConfig, cancellationToken).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WaitingForReturnMapLoad:
                await this.HandleWaitingForReturnMapLoadAsync(nowUtc).ConfigureAwait(false);
                break;
        }
    }

    private static bool IsFeatureAndPrefsEnabled(Player player)
    {
        if (player.IsWebClient)
        {
            return false;
        }

        if (player.SelectedCharacter is not { Id: var cid } || cid == Guid.Empty)
        {
            return false;
        }

        var prefs = HumanLoopAutoPlayService.GetCharacterPreferences(cid);
        return prefs.TownTripEnabled
            && HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.ExtrasTown);
    }

    private static bool IsForbiddenState(Player player)
    {
        if (!player.IsAlive)
        {
            return true;
        }

        var state = player.PlayerState.CurrentState;
        if (state != PlayerState.EnteredWorld && state != PlayerState.NpcDialogOpened)
        {
            return true;
        }

        if (player.ShopStorage?.StoreOpen is true)
        {
            return true;
        }

        if (player.CurrentMiniGame is not null
            || HnmoWarpGuard.SafeTownRefusal(player) is not null
            || CastleSiege.CastleSiegeContextResolver.GetContext(player) is not null)
        {
            return true;
        }

        if (player.CurrentMap?.Definition is { } mapDef)
        {
            if (mapDef.Number == 30)
            {
                return true;
            }

            if (player.GameContext.Configuration.MiniGameDefinitions.Any(mg => mg.Entrance?.Map?.Number == mapDef.Number))
            {
                return true;
            }
        }

        if (player.Inventory?.Items.Any(IsFlagOrEventItem) is true)
        {
            return true;
        }

        return false;
    }

    private static bool IsFlagOrEventItem(DataModel.Entities.Item item)
    {
        if (item.IsArchangelQuestItem())
        {
            return true;
        }

        return item.Definition is { Group: 14, Number: 64 };
    }

    private static (bool UsesHp, bool UsesMp) GetUsedPotions(Player player)
    {
        var settings = MuHelperFeaturePolicy.WrapForPlayer(player.MuHelperSettings, player);
        return (settings?.UseHealPotion ?? true, settings?.UseManaPotion is true);
    }

    private static bool NeedsTrip(Player player)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var (usesHp, usesMp) = GetUsedPotions(player);
        var backpack = inventory.Items
            .Where(i => i.ItemSlot > DataModel.InventoryConstants.LastEquippableItemSlotIndex
                && i.ItemSlot < DataModel.InventoryConstants.FirstStoreItemSlotIndex)
            .ToList();
        var hp = backpack.Where(i => i.Definition is { Group: 14, Number: >= 0 and <= 3 }).Sum(i => Math.Max(1, (int)i.Durability));
        var mp = backpack.Where(i => i.Definition is { Group: 14, Number: >= 4 and <= 6 }).Sum(i => Math.Max(1, (int)i.Durability));
        var freeSlots = inventory.FreeSlots.Count(slot => slot < DataModel.InventoryConstants.FirstStoreItemSlotIndex);

        var needsHp = usesHp && hp < MinPotionThreshold;
        var needsMp = usesMp && mp < MinPotionThreshold;
        return needsHp || needsMp || freeSlots <= MinFreeBagSlots;
    }

    private async ValueTask TryStartTripAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (this._blockedUntilRestart)
        {
            return;
        }

        if (this._lastTripEndedAtUtc is { } lastEnded && nowUtc - lastEnded < MinTripInterval)
        {
            return;
        }

        var started = await this._player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!IsFeatureAndPrefsEnabled(this._player)
                || IsForbiddenState(this._player)
                || !NeedsTrip(this._player)
                || this._player.CurrentMap?.Definition is not { } currentMap)
            {
                return false;
            }

            var townWarp = ResolveTownWarpInfo(this._player, currentMap);
            if (townWarp?.Gate?.Map is not { } townMap)
            {
                return false;
            }

            // Save the spot before leaving.
            var saved = (currentMap, this._player.Position);
            var townTarget = new Point(townWarp.Gate.X1, townWarp.Gate.Y1);
            if (!await TryExecuteNormalWarpAsync(this._player, townWarp, townMap, townTarget).ConfigureAwait(false))
            {
                return false;
            }

            this._savedSpot = saved;
            this._expectedTownMapNumber = townMap.Number;
            this._targetMerchant = null;
            this._didNotHelp = false;
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.WaitingForTownMapLoad;
            return true;
        }, cancellationToken).ConfigureAwait(false);

        if (!started)
        {
            return;
        }

        this._muHelperPausedByTrip = true;
        await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StopAsync()).ConfigureAwait(false);
    }

    private async ValueTask HandleWaitingForTownMapLoadAsync(DateTimeOffset nowUtc)
    {
        if (this._player.CurrentMap is null || this._player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return;
        }

        if (this._player.CurrentMap.Definition.Number != this._expectedTownMapNumber)
        {
            this._lastTripEndedAtUtc = nowUtc;
            await this.AbortAndResumeIfPausedAsync(closeDialog: false).ConfigureAwait(false);
            return;
        }

        this._stateEnteredAtUtc = nowUtc;
        this.State = OnlineTownTripState.WarpedToTown;
        await this.HandleWarpedToTownAsync(nowUtc).ConfigureAwait(false);
    }

    private async ValueTask HandleWarpedToTownAsync(DateTimeOffset nowUtc)
    {
        var merchant = FindNearestPotionMerchantOnMap(this._player);
        if (merchant is null)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.ReturningToSpot;
            return;
        }

        this._targetMerchant = merchant;
        if (this._player.GetDistanceTo(merchant) <= TalkingRange)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.AtMerchant;
            return;
        }

        if (!await TryStartWalkTowardMerchantAsync(this._player, merchant).ConfigureAwait(false))
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.ReturningToSpot;
            return;
        }

        this._stateEnteredAtUtc = nowUtc;
        this.State = this._player.GetDistanceTo(merchant) <= TalkingRange && !this._player.IsWalking
            ? OnlineTownTripState.AtMerchant
            : OnlineTownTripState.WalkingToMerchant;
    }

    private async ValueTask HandleWalkingToMerchantAsync(DateTimeOffset nowUtc)
    {
        if (this._player.IsWalking)
        {
            return;
        }

        var merchant = this._targetMerchant is { CurrentMap: { } m } && m == this._player.CurrentMap
            ? this._targetMerchant
            : FindNearestPotionMerchantOnMap(this._player);
        if (merchant is null)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.ReturningToSpot;
            return;
        }

        this._targetMerchant = merchant;
        if (this._player.GetDistanceTo(merchant) <= TalkingRange)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.AtMerchant;
            return;
        }

        if (!await TryStartWalkTowardMerchantAsync(this._player, merchant).ConfigureAwait(false))
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.ReturningToSpot;
            return;
        }

        if (this._player.GetDistanceTo(merchant) <= TalkingRange && !this._player.IsWalking)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.AtMerchant;
        }
    }

    private async ValueTask HandleAtMerchantAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var merchant = this._targetMerchant;
        if (merchant is not null
            && merchant.CurrentMap == this._player.CurrentMap
            && this._player.GetDistanceTo(merchant) <= TalkingRange)
        {
            var (usesHp, usesMp) = GetUsedPotions(this._player);
            await this._player.RunPersistenceExclusiveAsync(
                () => this._humanLoop.TryRestockAndSellAsync(
                    this._player,
                    merchant,
                    minPotionThreshold: MinPotionThreshold,
                    minFreeBagSlots: MinFreeBagSlots,
                    buyHp: usesHp,
                    buyMp: usesMp,
                    alreadyHoldingPersistenceLock: true),
                cancellationToken).ConfigureAwait(false);
        }

        this._didNotHelp = NeedsTrip(this._player);
        this._stateEnteredAtUtc = nowUtc;
        this.State = OnlineTownTripState.ReturningToSpot;
    }

    private async ValueTask HandleReturningToSpotAsync(DateTimeOffset nowUtc, MuHelperConfiguration? muHelperConfig, CancellationToken cancellationToken)
    {
        if (this._savedSpot is not { } spot)
        {
            this._lastTripEndedAtUtc = nowUtc;
            await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
            return;
        }

        var (warped, targetPoint) = await this._player.RunPersistenceExclusiveAsync(async () =>
        {
            var returnWarp = FindWarpInfoForMap(this._player, spot.Map.Number);
            var mapAllowed = muHelperConfig is null || muHelperConfig.IsMapAllowed(spot.Map.Number);
            var point = await FindNearestFreeSpotAsync(this._player.GameContext, spot.Map, spot.Position).ConfigureAwait(false);
            if (returnWarp is null
                || !mapAllowed
                || !await TryExecuteNormalWarpAsync(this._player, returnWarp, spot.Map, point).ConfigureAwait(false))
            {
                return (false, point);
            }

            return (true, point);
        }, cancellationToken).ConfigureAwait(false);

        if (!warped)
        {
            // Return refused: stay in town, forget the spot, show one short message, and stop the helper.
            this.Reset();
            var vi = string.Equals(this._player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await this._player.ShowBlueMessageAsync(vi
                ? "Tự động đánh đã dừng: không thể dịch chuyển về bãi."
                : "Auto Play stopped: cannot warp back to the hunting spot.").ConfigureAwait(false);
            _ = this._player.MuHelper.StopAsync().AsTask();
            return;
        }

        this._targetReturnPosition = targetPoint;
        this._stateEnteredAtUtc = nowUtc;
        this.State = OnlineTownTripState.WaitingForReturnMapLoad;
    }

    private async ValueTask HandleWaitingForReturnMapLoadAsync(DateTimeOffset nowUtc)
    {
        if (this._savedSpot is not { } spot)
        {
            this._lastTripEndedAtUtc = nowUtc;
            await this.AbortAndResumeIfPausedAsync(closeDialog: false).ConfigureAwait(false);
            return;
        }

        if (this._player.CurrentMap is null || this._player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return;
        }

        var wasPaused = this._muHelperPausedByTrip;
        var didNotHelp = this._didNotHelp;
        var returnPos = this._targetReturnPosition;
        var returnedToSpotMap = this._player.CurrentMap.Definition.Number == spot.Map.Number;

        this._lastTripEndedAtUtc = nowUtc;
        this.Reset();

        if (returnedToSpotMap)
        {
            this._player.MuHelper.SetOriginalPositionFromTownTrip(returnPos);
            if (this._player is Offline.OfflinePlayer offline)
            {
                offline.HuntingOrigin = returnPos;
            }
        }

        if (didNotHelp)
        {
            this._blockedUntilRestart = true;
            var vi = string.Equals(this._player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await this._player.ShowBlueMessageAsync(vi
                ? "Chuyến về thành không bổ sung được: tạm dừng về thành cho đến khi bật lại Tự động đánh."
                : "Town trip could not restock or free bag space: town trips paused until Auto Play restarts.").ConfigureAwait(false);
        }

        if (wasPaused && (this._player.Attributes?[Stats.IsMuHelperActive] ?? 0) > 0)
        {
            await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StartAsync()).ConfigureAwait(false);
        }
    }

    private async ValueTask AbortAndResumeIfPausedAsync(bool closeDialog)
    {
        if (closeDialog && this._player.OpenedNpc is not null)
        {
            await new CloseNpcDialogAction().CloseNpcDialogAsync(this._player).ConfigureAwait(false);
        }

        var wasPaused = this._muHelperPausedByTrip && this._player.IsAlive && (this._player.Attributes?[Stats.IsMuHelperActive] ?? 0) > 0;
        this.Reset();
        if (wasPaused)
        {
            await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StartAsync()).ConfigureAwait(false);
        }
    }

    private static WarpInfo? ResolveTownWarpInfo(Player player, GameMapDefinition currentMap)
    {
        var warpList = player.GameContext.Configuration.WarpList;
        if (warpList is null || warpList.Count == 0)
        {
            return null;
        }

        if (currentMap.SafezoneMap is { } safeMap)
        {
            var safeWarp = warpList.FirstOrDefault(w => w.Gate?.Map?.Number == safeMap.Number);
            if (safeWarp is not null)
            {
                return safeWarp;
            }
        }

        return warpList.FirstOrDefault(w => w.Gate?.Map?.Number == 0)
            ?? warpList.FirstOrDefault(w => w.Gate?.Map is not null);
    }

    private static WarpInfo? FindWarpInfoForMap(Player player, short mapNumber)
        => player.GameContext.Configuration.WarpList?.FirstOrDefault(w => w.Gate?.Map?.Number == mapNumber);

    private static NonPlayerCharacter? FindNearestPotionMerchantOnMap(Player player)
    {
        if (player.CurrentMap is not { } map)
        {
            return null;
        }

        return map.GetAllObjectsSnapshot()
            .OfType<NonPlayerCharacter>()
            .Where(npc => npc.Definition.MerchantStore?.Items.Any(i => i.Definition is { Group: 14, Number: >= 0 and <= 6 }) == true)
            .OrderBy(npc => player.GetDistanceTo(npc))
            .FirstOrDefault();
    }

    private static async ValueTask<bool> TryStartWalkTowardMerchantAsync(Player player, NonPlayerCharacter merchant)
    {
        if (player.CurrentMap is not { } map)
        {
            return false;
        }

        var goal = FindNearestWalkableGoalNear(map, player.Position, merchant.Position);
        if (goal is null)
        {
            return false;
        }

        var pathFinder = new PathFinder(new FullGridNetwork(true))
        {
            SearchLimit = PathSearchLimit,
            Heuristic = new TestActors.ActorPathHeuristic(),
        };
        var path = pathFinder.FindPath(player.Position, goal.Value, map.Terrain.AIgrid, true);
        if (path is null || path.Count == 0)
        {
            return false;
        }

        var count = Math.Min(MaxStepsPerWalkChunk, path.Count);
        var steps = new WalkingStep[count];
        for (var i = 0; i < count; i++)
        {
            var prev = i == 0 ? player.Position : steps[i - 1].To;
            steps[i] = new WalkingStep(prev, path[i].Point, prev.GetDirectionTo(path[i].Point));
        }

        await player.WalkToAsync(steps[^1].To, steps).ConfigureAwait(false);
        return true;
    }

    private static Point? FindNearestWalkableGoalNear(GameMap map, Point from, Point target)
    {
        Point? best = null;
        var bestDist = int.MaxValue;
        for (var dx = -TalkingRange; dx <= TalkingRange; dx++)
        {
            for (var dy = -TalkingRange; dy <= TalkingRange; dy++)
            {
                var x = target.X + dx;
                var y = target.Y + dy;
                if (x is < 0 or > 255 || y is < 0 or > 255)
                {
                    continue;
                }

                var candidate = new Point((byte)x, (byte)y);
                if (candidate.EuclideanDistanceTo(target) > TalkingRange || !map.Terrain.WalkMap[candidate.X, candidate.Y])
                {
                    continue;
                }

                var dist = (int)from.EuclideanDistanceTo(candidate);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = candidate;
                }
            }
        }

        return best;
    }

    private static async ValueTask<Point> FindNearestFreeSpotAsync(IGameContext gameContext, GameMapDefinition mapDef, Point preferred)
    {
        var map = await gameContext.GetMapAsync((ushort)mapDef.Number, false).ConfigureAwait(false);
        if (map is null)
        {
            return preferred;
        }

        var occupied = map.GetAllObjectsSnapshot()
            .Where(o => o is AttackableNpcBase or NonPlayerCharacter)
            .Select(o => o.Position)
            .ToHashSet();

        if (map.Terrain.WalkMap[preferred.X, preferred.Y] && !occupied.Contains(preferred))
        {
            return preferred;
        }

        for (var radius = 1; radius <= 8; radius++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                for (var dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                    {
                        continue;
                    }

                    var x = preferred.X + dx;
                    var y = preferred.Y + dy;
                    if (x is < 0 or > 255 || y is < 0 or > 255)
                    {
                        continue;
                    }

                    var p = new Point((byte)x, (byte)y);
                    if (map.Terrain.WalkMap[p.X, p.Y] && !occupied.Contains(p))
                    {
                        return p;
                    }
                }
            }
        }

        return preferred;
    }

    private static async ValueTask<bool> TryExecuteNormalWarpAsync(
        Player player,
        WarpInfo warpInfo,
        GameMapDefinition targetMap,
        Point targetPoint)
    {
        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.Warp).ConfigureAwait(false))
        {
            return false;
        }

        if (HnmoWarpGuard.Refusal(player, targetMap) is not null)
        {
            return false;
        }

        if (warpInfo.Gate is { } gate
            && player.GameContext.PlugInManager.GetPlugInPoint<IWarpGateEnteringPlugIn>() is { } plugInPoint)
        {
            var eventArgs = new CancelEventArgs();
            await plugInPoint.WarpGateEnteringAsync(player, gate, eventArgs).ConfigureAwait(false);
            if (eventArgs.Cancel)
            {
                return false;
            }
        }

        var levelReq = player.SelectedCharacter?.GetEffectiveMoveLevelRequirement(warpInfo.LevelRequirement);
        if (levelReq > player.Attributes?[Stats.Level])
        {
            return false;
        }

        if (targetMap.TryGetRequirementError(player, out _))
        {
            return false;
        }

        var costs = WarpAction.GetCosts(player, warpInfo);
        if (player.Money < costs)
        {
            return false;
        }

        // Check everything first, take money last, and refund if WarpToAsync throws.
        if (!player.TryRemoveMoney(costs))
        {
            return false;
        }

        try
        {
            var destination = new ExitGate
            {
                Map = targetMap,
                X1 = targetPoint.X,
                X2 = targetPoint.X,
                Y1 = targetPoint.Y,
                Y2 = targetPoint.Y,
            };
            await player.WarpToAsync(destination).ConfigureAwait(false);
            return true;
        }
        catch
        {
            player.TryAddMoney(costs);
            throw;
        }
    }
}
