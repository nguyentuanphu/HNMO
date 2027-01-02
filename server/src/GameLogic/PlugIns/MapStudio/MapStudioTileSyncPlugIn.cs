// <copyright file="MapStudioTileSyncPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MapStudio;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.GameLogic.MapStudio;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.PlugIns;

/// <summary>
/// Exempts PvP attacks and kills inside Map Studio <c>pk_free</c> tiles from outlaw/PK penalties.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapStudioPkExemptionPlugIn_Name), Description = nameof(PlugInResources.MapStudioPkExemptionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7F3E8A12-4C9B-4D1E-9A23-6B5C8D7E9F01")]
public sealed class MapStudioPkExemptionPlugIn : IPlayerKillPenaltyExemptionPlugIn
{
    /// <inheritdoc />
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(defender);
        ArgumentNullException.ThrowIfNull(eventArgs);

        if (attacker.CurrentMap is not { } map
            || !ReferenceEquals(defender.CurrentMap, map))
        {
            return;
        }

        var aPos = attacker.Position;
        var dPos = defender.Position;
        if (map.Terrain.FreePkMap[aPos.X, aPos.Y] && map.Terrain.FreePkMap[dPos.X, dPos.Y])
        {
            eventArgs.IsExempted = true;
        }
    }
}

/// <summary>
/// Periodically syncs verified <see cref="MapOverridePackStore"/> tile overrides onto each running
/// <see cref="GameMap"/> of an <see cref="IGameContext"/> without sharing state across servers.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapStudioTileSyncPlugIn_Name), Description = nameof(PlugInResources.MapStudioTileSyncPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8A4F9B23-5D0C-4E2F-8B34-7C6D9E8F0A12")]
public sealed class MapStudioTileSyncPlugIn : IPeriodicTaskPlugIn
{
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(5);
    private static readonly ConditionalWeakTable<IGameContext, PerServerState> ServerStates = new();

    /// <summary>
    /// Configures <paramref name="gameContext"/> with the default host <c>studio-packs</c> store and
    /// <see cref="MapStudioHostContext.CreateVerificationContext"/> (matching <c>MapStudioEndpoints</c>).
    /// </summary>
    /// <param name="gameContext">The target game context.</param>
    /// <param name="packsDirectory">Optional pack directory override.</param>
    public static void ConfigureDefaultServer(IGameContext gameContext, string? packsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        var dir = string.IsNullOrWhiteSpace(packsDirectory)
            ? MapStudioHostContext.ResolveStudioPacksDirectory()
            : packsDirectory;
        ConfigureServer(gameContext, new MapOverridePackStore(dir), () => MapStudioHostContext.CreateVerificationContext());
    }

    /// <summary>
    /// Configures the per-server <see cref="MapOverridePackStore"/> and verification context provider for <paramref name="gameContext"/>.
    /// </summary>
    /// <param name="gameContext">The target game context.</param>
    /// <param name="store">The store for this server.</param>
    /// <param name="contextFactory">Factory returning the verification context (or <c>null</c> when Map Studio is disabled).</param>
    public static void ConfigureServer(
        IGameContext gameContext,
        MapOverridePackStore store,
        Func<SignedPackVerificationContext?> contextFactory)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(contextFactory);

        var state = ServerStates.GetOrCreateValue(gameContext);
        state.Store = store;
        state.ContextFactory = contextFactory;
        state.NextCheckUtc = DateTime.MinValue;
    }

    /// <summary>
    /// Immediately synchronizes all active maps in <paramref name="gameContext"/> with its configured store.
    /// </summary>
    /// <param name="gameContext">The target game context.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public static async Task SyncNowAsync(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (!ServerStates.TryGetValue(gameContext, out var state) || state.Store is null || state.ContextFactory is null)
        {
            return;
        }

        await SyncStateAsync(gameContext, state).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies any verified signed map pack overrides immediately when <paramref name="gameContext"/> opens <paramref name="map"/>.
    /// </summary>
    /// <param name="gameContext">The target game context.</param>
    /// <param name="map">The newly created and initialized map.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    internal static async ValueTask ApplyToMapOnOpenAsync(IGameContext gameContext, GameMap map)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(map);

        try
        {
            if (!ServerStates.TryGetValue(gameContext, out var state))
            {
                var hasPlugIn = gameContext.PlugInManager
                    .GetActivePlugInsOf<IPeriodicTaskPlugIn>()
                    .OfType<MapStudioTileSyncPlugIn>()
                    .Any();
                if (!hasPlugIn)
                {
                    return;
                }

                ConfigureDefaultServer(gameContext);
                if (!ServerStates.TryGetValue(gameContext, out state))
                {
                    return;
                }
            }

            if (state.Store is null || state.ContextFactory is null)
            {
                return;
            }

            var (context, isEnabled, isClassic) = ResolveContext(state);
            await ApplySingleMapAsync(gameContext, map, state.Store, context, isEnabled, isClassic).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The map opens as it is; the next regular synchronization tries again.
            gameContext.LoggerFactory.CreateLogger<MapStudioTileSyncPlugIn>().LogError(ex, "The map pack of map {MapId} could not be applied while the map was opened.", map.MapId);
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        foreach (var state in ServerStates)
        {
            state.Value.NextCheckUtc = DateTime.MinValue;
        }
    }

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (!ServerStates.TryGetValue(gameContext, out var state))
        {
            ConfigureDefaultServer(gameContext);
            if (!ServerStates.TryGetValue(gameContext, out state))
            {
                return ValueTask.CompletedTask;
            }
        }

        if (state.Store is null || state.ContextFactory is null)
        {
            return ValueTask.CompletedTask;
        }

        var now = DateTime.UtcNow;
        if (now < state.NextCheckUtc)
        {
            return ValueTask.CompletedTask;
        }

        state.NextCheckUtc = now + SyncInterval;
        return new ValueTask(SyncStateAsync(gameContext, state));
    }

    private static (SignedPackVerificationContext? Context, bool IsEnabled, bool IsClassic) ResolveContext(PerServerState state)
    {
        var context = state.ContextFactory?.Invoke();
        var isEnabled = context is not null
            && context.VerifiedPolicySwitches.TryGetValue("map-studio:enabled", out var on)
            && on;
        var isClassic = context is not null
            && (string.Equals(context.SeasonCode?.Trim(), "classic", StringComparison.OrdinalIgnoreCase)
                || LiveReload.LiveConfigReloadService.IsClassicTarget(context.RealmKey));
        return (context, isEnabled, isClassic);
    }

    private static async Task SyncStateAsync(IGameContext gameContext, PerServerState state)
    {
        var (context, isEnabled, isClassic) = ResolveContext(state);
        var maps = await gameContext.GetMapsAsync().ConfigureAwait(false);
        foreach (var map in maps)
        {
            await ApplySingleMapAsync(gameContext, map, state.Store!, context, isEnabled, isClassic).ConfigureAwait(false);
        }
    }

    private static async Task ApplySingleMapAsync(
        IGameContext gameContext,
        GameMap map,
        MapOverridePackStore store,
        SignedPackVerificationContext? context,
        bool isEnabled,
        bool isClassic)
    {
        var isEventMap = map is SoccerGameMap
            || (gameContext.Configuration.MiniGameDefinitions?.Any(m => Equals(m.Entrance?.Map, map.Definition)) ?? false);

        if (!isEnabled || isEventMap || (isClassic && (map.MapId > SignedMapPackVerifier.MaxClassicMapId || !ClassicRules.IsMapAllowed(map.Definition.Number, map.Definition.Discriminator))))
        {
            await MapStudioTileApplier.ApplyToMapAsync(map, null, isEventMap).ConfigureAwait(false);
            return;
        }

        var snapshot = store.GetOrLoadFromDisk(map.MapId, context!);
        await MapStudioTileApplier.ApplyToMapAsync(map, snapshot, isEventMap: false).ConfigureAwait(false);
    }

    private sealed class PerServerState
    {
        public MapOverridePackStore? Store { get; set; }

        public Func<SignedPackVerificationContext?>? ContextFactory { get; set; }

        public DateTime NextCheckUtc { get; set; }
    }
}
