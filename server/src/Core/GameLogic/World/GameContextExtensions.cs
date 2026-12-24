// <copyright file="GameContextExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>Finds maps for players, also those which only another server has.</summary>
internal static class GameContextExtensions
{
    /// <summary>Gets a map to which a player goes. The own server comes first, then another one which shares its map.</summary>
    /// <param name="context">The game of the player.</param>
    /// <param name="definition">The stored map.</param>
    /// <returns>The map; <c>null</c> if no server has it.</returns>
    public static async ValueTask<GameMap?> GetMapForPlayerAsync(this IGameContext context, GameMapDefinition definition)
        => await context.GetMapAsync(definition).ConfigureAwait(false) ?? await context.GetSharedMapAsync(definition).ConfigureAwait(false);

    /// <summary>Gets a map on which only a place is looked for, also while the game ends.</summary>
    /// <param name="context">The game of the player.</param>
    /// <param name="definition">The stored map.</param>
    /// <returns>The map; <c>null</c> if no server has it.</returns>
    public static async ValueTask<GameMap?> GetMapForPlayerPlaceAsync(this IGameContext context, GameMapDefinition definition)
        => await context.GetMapForPlaceAsync(definition).ConfigureAwait(false) ?? await context.GetSharedMapAsync(definition).ConfigureAwait(false);

    private static async ValueTask<GameMap?> GetSharedMapAsync(this IGameContext context, GameMapDefinition definition)
        => context is IGameServerContext { MapHostLocator: { } locator } server && definition is { IsActive: true, Number: >= 0 }
            && await locator.LocateAsync(server, (ushort)definition.Number).ConfigureAwait(false) is { } host
                ? host.Map
                : null;
}
