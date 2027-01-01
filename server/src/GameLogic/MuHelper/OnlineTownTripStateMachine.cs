// <copyright file="OnlineTownTripStateMachine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.ComponentModel;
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

    /// <summary>Player has warped to town and needs to locate/walk to a merchant.</summary>
    WarpedToTown = 1,

    /// <summary>Player is walking toward the selected merchant NPC.</summary>
    WalkingToMerchant = 2,

    /// <summary>Player is within talking range of the merchant and ready to repair/sell/buy.</summary>
    AtMerchant = 3,

    /// <summary>Merchant interaction finished; player is ready to warp back to the saved hunting spot.</summary>
    ReturningToSpot = 4,
}

/// <summary>
/// Per-player state machine that drives an online Auto Play town trip on each <see cref="MuHelper"/> tick
/// without blocking or spawning a second timer. Every active state times out after 60 seconds.
/// </summary>
internal sealed class OnlineTownTripStateMachine
{
    /// <summary>Maximum time any active trip state may remain active before ending automatically.</summary>
    public static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(60);

    private const int TalkingRange = 3;
    private const int MaxWalkStepPerTick = 8;
    private const int MinPotionThreshold = 5;
    private const int MinFreeBagSlots = 4;

    private readonly Player _player;
    private readonly HumanLoopAutoPlayService _humanLoop = new();

    private (GameMapDefinition Map, Point Position)? _savedSpot;
    private short? _expectedTownMapNumber;
    private NonPlayerCharacter? _targetMerchant;
    private DateTimeOffset _stateEnteredAtUtc;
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

    /// <summary>Gets the saved hunting spot, if one is currently held.</summary>
    internal (GameMapDefinition Map, Point Position)? SavedSpot => this._savedSpot;

    /// <summary>
    /// Forgets the saved spot and resets the state machine to <see cref="OnlineTownTripState.Idle"/>.
    /// </summary>
    public void Reset()
    {
        this._savedSpot = null;
        this._expectedTownMapNumber = null;
        this._targetMerchant = null;
        this._muHelperPausedByTrip = false;
        this.State = OnlineTownTripState.Idle;
    }

    /// <summary>
    /// Advances the town trip by at most one non-blocking step on the <see cref="MuHelper"/> tick.
    /// </summary>
    public async ValueTask TickAsync(DateTimeOffset nowUtc, MuHelperConfiguration? muHelperConfig = null)
    {
        if (!this._player.IsAlive || this._player.PlayerState.CurrentState == PlayerState.Disconnected)
        {
            this.Reset();
            return;
        }

        if (this.State != OnlineTownTripState.Idle)
        {
            // Forget the spot if the player manually changed map while a trip was running.
            if (this._player.CurrentMap?.Definition.Number != this._expectedTownMapNumber)
            {
                await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                return;
            }

            // Every active state ends by itself after 60 seconds.
            if (nowUtc - this._stateEnteredAtUtc >= StateTimeout)
            {
                await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                return;
            }

            // Host switch turned off or forbidden state entered mid-trip -> abort cleanly.
            if (!IsFeatureAndPrefsEnabled(this._player) || IsForbiddenState(this._player))
            {
                await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
                return;
            }
        }

        switch (this.State)
        {
            case OnlineTownTripState.Idle:
                await this.TryStartTripAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WarpedToTown:
                await this.HandleWarpedToTownAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.WalkingToMerchant:
                await this.HandleWalkingToMerchantAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.AtMerchant:
                await this.HandleAtMerchantAsync(nowUtc).ConfigureAwait(false);
                break;

            case OnlineTownTripState.ReturningToSpot:
                await this.HandleReturningToSpotAsync(muHelperConfig).ConfigureAwait(false);
                break;
        }
    }

    private static bool IsFeatureAndPrefsEnabled(Player player)
    {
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

        // Carrying a flag or event item (Archangel weapon/scroll, Illusion Temple relic/ticket, or Flag).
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

        if (item.Definition is not { } def)
        {
            return false;
        }

        return (def.Group == 14 && def.Number == 64)
            || (def.Group == 13 && (def.Number == 49 || def.Number == 51))
            || def.Name.ValueInNeutralLanguage.Contains("Flag", StringComparison.OrdinalIgnoreCase);
    }

    private static bool NeedsTrip(Player player)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var backpack = inventory.Items
            .Where(i => i.ItemSlot > DataModel.InventoryConstants.LastEquippableItemSlotIndex)
            .ToList();
        var hp = backpack.Where(i => i.Definition is { Group: 14, Number: >= 0 and <= 3 }).Sum(i => (int)Math.Max(1, (int)i.Durability));
        var mp = backpack.Where(i => i.Definition is { Group: 14, Number: >= 4 and <= 6 }).Sum(i => (int)Math.Max(1, (int)i.Durability));
        var freeSlots = Math.Max(0, 64 - backpack.Count);
        return hp < MinPotionThreshold || mp < MinPotionThreshold || freeSlots <= MinFreeBagSlots;
    }

    private async ValueTask TryStartTripAsync(DateTimeOffset nowUtc)
    {
        if (!IsFeatureAndPrefsEnabled(this._player)
            || IsForbiddenState(this._player)
            || !NeedsTrip(this._player)
            || this._player.CurrentMap?.Definition is not { } currentMap)
        {
            return;
        }

        var townWarp = ResolveTownWarpInfo(this._player, currentMap);
        if (townWarp?.Gate?.Map is not { } townMap)
        {
            return;
        }

        // Save the spot before leaving.
        var saved = (currentMap, this._player.Position);
        var townTarget = new Point(townWarp.Gate.X1, townWarp.Gate.Y1);
        if (!await TryExecuteNormalWarpAsync(this._player, townWarp, townMap, townTarget).ConfigureAwait(false))
        {
            return;
        }

        this._savedSpot = saved;
        this._expectedTownMapNumber = townMap.Number;
        this._targetMerchant = null;
        this._stateEnteredAtUtc = nowUtc;
        this.State = OnlineTownTripState.WarpedToTown;

        this._muHelperPausedByTrip = true;
        await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StopAsync()).ConfigureAwait(false);
    }

    private async ValueTask HandleWarpedToTownAsync(DateTimeOffset nowUtc)
    {
        var merchant = FindNearestMerchantOnCurrentMap(this._player);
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

        await StepTowardMerchantAsync(this._player, merchant).ConfigureAwait(false);
        this._stateEnteredAtUtc = nowUtc;
        this.State = this._player.GetDistanceTo(merchant) <= TalkingRange
            ? OnlineTownTripState.AtMerchant
            : OnlineTownTripState.WalkingToMerchant;
    }

    private async ValueTask HandleWalkingToMerchantAsync(DateTimeOffset nowUtc)
    {
        var merchant = this._targetMerchant is { CurrentMap: { } m } && m == this._player.CurrentMap
            ? this._targetMerchant
            : FindNearestMerchantOnCurrentMap(this._player);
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

        await StepTowardMerchantAsync(this._player, merchant).ConfigureAwait(false);
        if (this._player.GetDistanceTo(merchant) <= TalkingRange)
        {
            this._stateEnteredAtUtc = nowUtc;
            this.State = OnlineTownTripState.AtMerchant;
        }
    }

    private async ValueTask HandleAtMerchantAsync(DateTimeOffset nowUtc)
    {
        var merchant = this._targetMerchant;
        if (merchant is not null
            && merchant.CurrentMap == this._player.CurrentMap
            && this._player.GetDistanceTo(merchant) <= TalkingRange)
        {
            await this._humanLoop.TryRestockAndSellAsync(
                this._player,
                merchant,
                minPotionThreshold: MinPotionThreshold,
                minFreeBagSlots: MinFreeBagSlots).ConfigureAwait(false);
        }

        this._stateEnteredAtUtc = nowUtc;
        this.State = OnlineTownTripState.ReturningToSpot;
    }

    private async ValueTask HandleReturningToSpotAsync(MuHelperConfiguration? muHelperConfig)
    {
        if (this._savedSpot is not { } spot)
        {
            await this.AbortAndResumeIfPausedAsync(closeDialog: true).ConfigureAwait(false);
            return;
        }

        var returnWarp = FindWarpInfoForMap(this._player, spot.Map.Number);
        var mapAllowed = muHelperConfig is null || muHelperConfig.IsMapAllowed(spot.Map.Number);
        if (returnWarp is null
            || !mapAllowed
            || !await TryExecuteNormalWarpAsync(this._player, returnWarp, spot.Map, spot.Position).ConfigureAwait(false))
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

        var wasPaused = this._muHelperPausedByTrip;
        this.Reset();
        if (wasPaused)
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

    private static NonPlayerCharacter? FindNearestMerchantOnCurrentMap(Player player)
    {
        if (player.CurrentMap is not { } map)
        {
            return null;
        }

        return player.ObservingBuckets
            .SelectMany(b => b)
            .OfType<NonPlayerCharacter>()
            .Where(npc => npc.CurrentMap == map && npc.Definition.MerchantStore is not null)
            .OrderBy(npc => player.GetDistanceTo(npc))
            .FirstOrDefault();
    }

    private static async ValueTask StepTowardMerchantAsync(Player player, NonPlayerCharacter merchant)
    {
        var start = player.Position;
        var target = merchant.Position;
        var dx = target.X - start.X;
        var dy = target.Y - start.Y;
        var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (dist <= TalkingRange)
        {
            return;
        }

        var step = Math.Min(MaxWalkStepPerTick, dist - TalkingRange);
        var nextX = (byte)Math.Clamp(start.X + (int)Math.Round(dx * (step / (double)dist)), 0, 255);
        var nextY = (byte)Math.Clamp(start.Y + (int)Math.Round(dy * (step / (double)dist)), 0, 255);
        await player.MoveAsync(new Point(nextX, nextY)).ConfigureAwait(false);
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
        if (!player.TryRemoveMoney(costs))
        {
            return false;
        }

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
}
