// <copyright file="UltimateAutoPlayPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UltimateAutoPlay;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;

/// <summary>
/// Server plug-in that resolves and delivers Free vs VIP Ultimate Autoplay feature switches to web clients.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UltimateAutoPlayPlugIn_Name), Description = nameof(PlugInResources.UltimateAutoPlayPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C4E7B1A2-8D3F-4E91-9A2B-7F5C1E3D8904")]
public sealed class UltimateAutoPlayPlugIn :
    IPlayerStateChangedPlugIn,
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<UltimateAutoPlayConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private static readonly TimeSpan VipCheckInterval = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<Player, int> _lastSentVipLevel = new();
    private readonly ConcurrentDictionary<Player, (GameMapDefinition Map, byte X, byte Y)> _preEventHuntingSpots = new();
    private IGameContext? _gameContext;

    /// <summary>The time of the next run, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _schedule = new();
    private int _availabilitySubscribed;

    /// <inheritdoc />
    public UltimateAutoPlayConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="UltimateAutoPlayPlugIn"/> for a game context, if enabled.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The plug-in, or <c>null</c> if it is not active.</returns>
    public static UltimateAutoPlayPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<UltimateAutoPlayPlugIn>().FirstOrDefault();

    /// <summary>Reads <paramref name="player"/>'s effective VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The highest VIP level granted on the character or account.</returns>
    public static int GetVipLevel(Player player)
    {
        if (!HNMO.GameLogic.PlugIns.Vip.VipPlugIn.ArePerksAllowed(player.GameContext))
        {
            return 0;
        }

        var characterLevel = (int)Math.Floor(player.Attributes?[Stats.IsVip] ?? 0);
        var accountLevel = player.Account is { } account
            ? (int)Math.Floor(account.GetAccountAttributeValue(Stats.IsVip, DateTime.UtcNow))
            : 0;
        return Math.Max(0, Math.Max(characterLevel, accountLevel));
    }

    /// <summary>Determines whether <paramref name="player"/> currently has an active VIP grant or attribute.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if VIP level &gt; 0; otherwise, <c>false</c>.</returns>
    public static bool IsVip(Player player) => GetVipLevel(player) > 0;

    /// <summary>Sends the resolved Ultimate Autoplay policy JSON to <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendPolicyAsync(Player player)
    {
        var plugin = Get(player.GameContext);
        return SendPolicyAsync(player, plugin, plugin is null ? null : plugin.Configuration ??= new UltimateAutoPlayConfiguration());
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new UltimateAutoPlayConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            this.WatchSettings(player.GameContext);
            var config = this.Configuration ??= new UltimateAutoPlayConfiguration();
            await SendPolicyAsync(player, this, config).ConfigureAwait(false);
            if (MuHelper.HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.OfflineSummary)
                && MuHelper.HumanLoopAutoPlayService.IsCharacterAfkSummaryEnabled(player))
            {
                try
                {
                    await MuHelper.HumanLoopAutoPlayService.DeliverPendingOfflineSummaryAsync(player).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    player.Logger.LogWarning(ex, "Failed to deliver pending offline Auto Play summary for {Character}.", player.Name);
                }
            }
            return;
        }

        if (currentState != PlayerState.EnteredWorld)
        {
            this._lastSentVipLevel.TryRemove(player, out _);
            if (currentState == PlayerState.Disconnected
                || currentState == PlayerState.Finished
                || currentState == PlayerState.CharacterSelection
                || currentState == PlayerState.Authenticated)
            {
                this._preEventHuntingSpots.TryRemove(player, out _);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (!this._schedule.TryStartRun(gameContext, VipCheckInterval))
        {
            return;
        }

        var configuration = this.Configuration ??= new UltimateAutoPlayConfiguration();
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter is null
                || player.CurrentMap is null
                || player.PlayerState.CurrentState != PlayerState.EnteredWorld)
            {
                this._lastSentVipLevel.TryRemove(player, out _);
                continue;
            }

            var vipLevel = GetVipLevel(player);
            if (!this._lastSentVipLevel.TryGetValue(player, out var lastVipLevel) || lastVipLevel != vipLevel)
            {
                this._lastSentVipLevel[player] = vipLevel;
                await SendPolicyAsync(player, this, configuration, vipLevel).ConfigureAwait(false);
                var realmJson = SeasonNineSystems.SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext, await SeasonNineSystems.ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false), vipLevel);
                await player.InvokeViewPlugInAsync<IHnmoSeasonNineClientViewPlugIn>(p => p.ShowSeasonNineClientStateAsync(realmJson)).ConfigureAwait(false);
            }

            await this.RunOnlineAutoPlayTravelHooksAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs online Auto Play travel hooks (auto-join event + return to hunting spot, and map progression by level)
    /// for live players with Auto Play active. Offline players and bots handle these in their own loops.
    /// Does not run town restock/sell online because the desktop and web clients already do that themselves.
    /// </summary>
    internal async ValueTask RunOnlineAutoPlayTravelHooksAsync(Player player, IHubFeatureGate? featureGate = null)
    {
        if (player is Offline.OfflinePlayer
            || player is Bots.BotPlayer
            || player.SelectedCharacter is null
            || player.CurrentMap is null)
        {
            return;
        }

        // Return to saved hunting spot after an auto-joined event ends.
        if (player.CurrentMiniGame is null
            && player.IsAlive
            && player.PlayerState.CurrentState == PlayerState.EnteredWorld
            && this._preEventHuntingSpots.TryRemove(player, out var spot))
        {
            var returnGate = new ExitGate
            {
                Map = spot.Map,
                X1 = spot.X,
                X2 = spot.X,
                Y1 = spot.Y,
                Y2 = spot.Y,
            };
            await player.WarpToAsync(returnGate).ConfigureAwait(false);
            return;
        }

        if (!MuHelper.HumanLoopAutoPlayService.IsAutoPlayRunning(player)
            || MuHelper.HumanLoopAutoPlayService.IsBlockedForAutoTravel(player))
        {
            return;
        }

        var isClassic = ClassicRules.Active;
        var candidates = isClassic ? new[] { "BC", "DS" } : new[] { "BC", "DS", "CC" };
        var savedMap = player.CurrentMap.Definition;
        var savedPos = player.Position;
        var joined = await MuHelper.HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
            player,
            candidates,
            hasValidTicket: MuHelper.HumanLoopAutoPlayService.HasEventTicketInBag,
            tryEnterEvent: MuHelper.HumanLoopAutoPlayService.TryEnterScheduledMiniGameAsync,
            isClassicSeason: isClassic,
            featureGate: featureGate).ConfigureAwait(false);
        if (joined is not null)
        {
            this._preEventHuntingSpots[player] = (savedMap, savedPos.X, savedPos.Y);
            return;
        }

        await MuHelper.HumanLoopAutoPlayService.TryProgressLiveMapFromWarpListAsync(player, featureGate).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart() => this._schedule.ForceStart();

    private static ValueTask SendPolicyAsync(Player player, UltimateAutoPlayPlugIn? plugin, UltimateAutoPlayConfiguration? configuration, int? knownVipLevel = null, IHubFeatureGate? featureGate = null)
    {
        // VIP level on the character or on the account (0 = Free, 1 = Bronze VIP, 2+ = Higher VIP).
        var vipLevel = knownVipLevel ?? GetVipLevel(player);
        if (plugin is not null)
        {
            plugin._lastSentVipLevel[player] = vipLevel;
        }

        var effectiveGate = featureGate ?? HubFeatureGate.Default;
        var json = configuration is null || !effectiveGate.IsFeatureAllowed("ultimate-autoplay:plug-in")
            ? UltimateAutoPlayPolicyWriter.DisabledPolicyJson
            : UltimateAutoPlayPolicyWriter.Write(configuration, plugInActive: true, vipLevel, effectiveGate);
        return player.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(p => p.ShowUltimateAutoPlayPolicyAsync(json));
    }

    /// <summary>Pushes the resolved Ultimate Autoplay policy packet to all currently entered players.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="configuration">Active configuration, or <c>null</c> to broadcast <see cref="UltimateAutoPlayPolicyWriter.DisabledPolicyJson"/>.</param>
    /// <param name="featureGate">Optional feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns>The broadcast task.</returns>
    internal async ValueTask PushPolicyToEveryoneAsync(IGameContext gameContext, UltimateAutoPlayConfiguration? configuration, IHubFeatureGate? featureGate = null)
    {
        await gameContext.ForEachPlayerAsync(async player =>
        {
            if (player.SelectedCharacter is not null && player.CurrentMap is not null)
            {
                await SendPolicyAsync(player, this, configuration, knownVipLevel: null, featureGate).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Once per game server: when the admin panel saves the settings, switches the plug-in on or off, or Hub policy/host pauses change,
    /// every player in the game gets the new policy at once (not only at the next world entry or Alt+Z).
    /// </summary>
    private void WatchSettings(IGameContext gameContext)
    {
        if (Interlocked.CompareExchange(ref this._gameContext, gameContext, null) is not null)
        {
            return;
        }

        gameContext.PlugInManager.PlugInConfigurationChanged += this.OnSettingsChanged;
        gameContext.PlugInManager.PlugInActivated += this.OnSwitched;
        gameContext.PlugInManager.PlugInDeactivated += this.OnSwitched;
        if (Interlocked.Exchange(ref this._availabilitySubscribed, 1) == 0)
        {
            var weakSelf = new WeakReference<UltimateAutoPlayPlugIn>(this);
            var weakContext = new WeakReference<IGameContext>(gameContext);
            void OnAvailabilityChanged(object? sender, EventArgs e)
            {
                if (weakSelf.TryGetTarget(out var plugin) && weakContext.TryGetTarget(out var ctx))
                {
                    var active = Get(ctx);
                    plugin.SendToEveryone(active is not null ? active.Configuration ?? new UltimateAutoPlayConfiguration() : null);
                }
                else
                {
                    HubFeatureGate.Default.FeatureAvailabilityChanged -= OnAvailabilityChanged;
                }
            }

            HubFeatureGate.Default.FeatureAvailabilityChanged += OnAvailabilityChanged;
        }
    }

    private void OnSettingsChanged(object? sender, PlugInConfigurationChangedEventArgs e)
    {
        if (e.PlugInType == typeof(UltimateAutoPlayPlugIn) && e.Configuration.IsActive)
        {
            this.SendToEveryone(e.Configuration.GetConfiguration<UltimateAutoPlayConfiguration>(null) ?? new UltimateAutoPlayConfiguration());
        }
    }

    private void OnSwitched(object? sender, PlugInEventArgs e)
    {
        if (e.PlugInType == typeof(UltimateAutoPlayPlugIn) && this._gameContext is { } gameContext)
        {
            this.SendToEveryone(Get(gameContext) is { } plugin ? plugin.Configuration ?? new UltimateAutoPlayConfiguration() : null);
        }
    }

    private void SendToEveryone(UltimateAutoPlayConfiguration? configuration)
    {
        if (this._gameContext is not { } gameContext)
        {
            return;
        }

        _ = DetachedTask.Run(async () =>
        {
            try
            {
                await this.PushPolicyToEveryoneAsync(gameContext, configuration).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                gameContext.LoggerFactory.CreateLogger<UltimateAutoPlayPlugIn>().LogWarning(ex, "Couldn't send the new Ultimate Autoplay settings to the players.");
            }
        });
    }
}
