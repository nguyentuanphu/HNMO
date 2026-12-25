// <copyright file="RaklionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Raklion;

/// <summary>Lets the event in the hatchery of Raklion go on, as long as this map exists. The classic realm doesn't have it.</summary>
/// <remarks>Missing: a way to Raklion with an NPC or with the marriage. Whoever makes them has to ask <see cref="IWarpGateEnteringPlugIn"/> first.</remarks>
[Guid("C5A1E7D3-8B24-4F69-9E0A-6D3B2F7C4E18")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RaklionPlugIn_Name), Description = nameof(PlugInResources.RaklionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RaklionPlugIn : IPeriodicTaskPlugIn, IWarpGateEnteringPlugIn, IObjectAddedToMapPlugIn, IObjectRemovedFromMapPlugIn,
    ISupportCustomConfiguration<RaklionEventDefinition>, ISupportDefaultCustomConfiguration
{
    // Another instance of the same plug-in, for example after a change of its settings, goes on with the same event.
    private static readonly ConditionalWeakTable<IGameContext, World> Worlds = [];
    private int _forcedStarts;

    /// <inheritdoc />
    public RaklionEventDefinition? Configuration { get; set; }

    private static RaklionEventDefinition Defaults { get; } = new();

    private RaklionEventDefinition Settings => this.Configuration ??= RaklionEventDefinition.CreateDefault();

    /// <summary>Gets the event of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The event; <c>null</c> if it isn't there.</returns>
    public static RaklionContext? GetContext(IGameContext gameContext) => Worlds.TryGetValue(gameContext, out var world) ? world.Context : null;

    /// <summary>Gets how often an Iron Knight stabs.</summary>
    /// <param name="gameContext">The running game, if there is one.</param>
    /// <returns>The chance in percent.</returns>
    public static int GetStabChance(IGameContext? gameContext)
        => (gameContext is not null && Worlds.TryGetValue(gameContext, out var world) ? world.Settings : Defaults).IronKnightStabChance;

    /// <inheritdoc />
    public object CreateDefaultConfig() => RaklionEventDefinition.CreateDefault();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext.Realm == RealmKind.Classic)
        {
            return;
        }

        var forcedStarts = Volatile.Read(ref this._forcedStarts);
        var world = Worlds.GetValue(gameContext, _ => new() { SeenForcedStarts = forcedStarts, ClosedUntil = this.Settings.HatcheryClosedUntilUtc });
        var isForced = world.SeenForcedStarts != forcedStarts;
        (world.Settings, world.SeenForcedStarts) = (this.Settings, forcedStarts);
        if (isForced && world is { Context: null, ClosedUntil: not null })
        {
            world.ClosedUntil = null;
            await RaklionContext.SaveClosedTimeAsync(gameContext, this.Settings, null).ConfigureAwait(false);
        }

        if (world.Context is null && gameContext.Maps.FirstOrDefault(x => x.Definition.Number == this.Settings.HatcheryMapNumber) is { } hatchery)
        {
            world.Context = new(gameContext, this.Settings, hatchery, world.ClosedUntil);
        }

        await (world.Context?.UpdateAsync(this.Settings, isForced) ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>It ends the current waiting time of the event.</remarks>
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    /// <inheritdoc />
    public ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args)
    {
        if (args.Cancel || args.Gate.Map?.Number != this.Settings.HatcheryMapNumber)
        {
            return default;
        }

        var game = args.Player.GameContext;
        if (GetContext(game) is { } context)
        {
            if (!context.CanEnterHatchery)
            {
                args.Cancel = true;
                context.ShowRefusal(args.Player);
            }
        }
        else if ((Worlds.TryGetValue(game, out var world) ? world.ClosedUntil : this.Settings.HatcheryClosedUntilUtc) - game.Clock.UtcNow is { Ticks: > 0 } remaining)
        {
            // Nobody has been in the hatchery since the server started, so the event isn't there yet.
            args.Cancel = true;
            RaklionContext.ShowRefusal(args.Player, remaining);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is Player player
            && (map.Definition.Number == this.Settings.HatcheryMapNumber || map.Definition.Number == this.Settings.RaklionMapNumber)
            && GetContext(player.GameContext) is { } context)
        {
            context.OnArrived(player, map);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject)
    {
        if (removedObject is Player player)
        {
            GetContext(player.GameContext)?.OnLeft(player, map);
        }

        return default;
    }

    /// <summary>What the plug-in knows of a running game.</summary>
    private sealed class World
    {
        public RaklionContext? Context { get; set; }

        public RaklionEventDefinition Settings { get; set; } = Defaults;

        public int SeenForcedStarts { get; set; }

        /// <summary>Gets or sets until when the hatchery is closed after a fight before the server started. It counts until the event is there.</summary>
        public DateTime? ClosedUntil { get; set; }
    }
}
