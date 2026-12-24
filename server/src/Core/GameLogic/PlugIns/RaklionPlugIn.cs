// <copyright file="RaklionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Views.World;

/// <summary>Lets the event in the hatchery of Raklion go on, as long as this map exists. The classic realm doesn't have it.</summary>
/// <remarks>Unconfirmed: it's the target of a gate which counts, so nobody can come in by any way. A new character of a closed hatchery isn't sent away before the others.</remarks>
[Guid("C5A1E7D3-8B24-4F69-9E0A-6D3B2F7C4E18")]
[PlugIn]
public class RaklionPlugIn : IPeriodicTaskPlugIn, IWarpGateEnteringPlugIn, IObjectAddedToMapPlugIn, ISupportCustomConfiguration<RaklionEventDefinition>, ISupportDefaultCustomConfiguration
{
    // Another instance of the same plug-in, for example after a change of its settings, goes on with the same event.
    private static readonly ConditionalWeakTable<IGameContext, RaklionContext> Contexts = [];

    /// <inheritdoc />
    public RaklionEventDefinition? Configuration { get; set; }

    private RaklionEventDefinition Settings => this.Configuration ??= CreateSettings();

    /// <summary>Gets the event of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The event; <c>null</c> if it isn't there.</returns>
    public static RaklionContext? GetContext(IGameContext gameContext) => Contexts.TryGetValue(gameContext, out var context) ? context : null;

    /// <inheritdoc />
    public object CreateDefaultConfig() => CreateSettings();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext.Realm == RealmKind.Classic || gameContext.Maps.FirstOrDefault(x => x.Definition.Number == this.Settings.HatcheryMapNumber) is not { } hatchery)
        {
            return;
        }

        await Contexts.GetValue(gameContext, _ => new(gameContext, this.Settings, hatchery)).UpdateAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // The event always goes on by itself.
    }

    /// <inheritdoc />
    public ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args)
    {
        if (!args.Cancel && args.Gate.Map?.Number == this.Settings.HatcheryMapNumber && GetContext(args.Player.GameContext) is { CanEnterHatchery: false } context)
        {
            args.Cancel = true;
            context.ShowRefusal(args.Player);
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
            player.Show<IRaklionEventViewPlugIn>(x => x.ShowCurrentStateAsync(context.State));
        }

        return default;
    }

    private static RaklionEventDefinition CreateSettings() => new() { FullyPushedCharacterClassNumbers = [4, 6, 7, 12, 13, 16, 17] };
}
