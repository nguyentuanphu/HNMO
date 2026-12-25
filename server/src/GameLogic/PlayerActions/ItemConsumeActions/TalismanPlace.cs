// <copyright file="TalismanPlace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Pathfinding;

/// <summary>
/// A place to which the Talisman of Resurrection or the Talisman of Mobility returns a player. Like in the client,
/// it's only known until the player leaves the game.
/// </summary>
/// <param name="Map">The map.</param>
/// <param name="Position">The position on the map.</param>
internal sealed record TalismanPlace(GameMapDefinition Map, Point Position)
{
    /// <summary>The server command which makes the client forget the place of the last death.</summary>
    public const byte ForgetPlaceOfDeath = 60;

    /// <summary>The server command which makes the client forget the saved place.</summary>
    public const byte ForgetSavedPlace = 61;

    /// <summary>
    /// The maps on which the client allows to use the talismans: Lorencia, Dungeon, Devias, Noria, Lost Tower, the
    /// arena, Atlans, Tarkan, Icarus, Aida, Kanturu 1 and 2, Elvenland, the Swamp of Peace and Raklion.
    /// </summary>
    private static readonly HashSet<short> UsableMaps = [0, 1, 2, 3, 4, 6, 7, 8, 10, 33, 37, 38, 51, 56, 57];

    /// <summary>
    /// Gets the current place of the player, if the talismans can be used there.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The place; <c>null</c>, if the talismans can't be used there.</returns>
    public static TalismanPlace? OfPlayer(Player player)
    {
        return player is { CurrentMap.Definition: { } map, CurrentMiniGame: null, DuelRoom: null } && UsableMaps.Contains(map.Number)
            ? new TalismanPlace(map, player.Position)
            : null;
    }

    /// <summary>
    /// Gets the reason why the player can't return to this place now.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The text in the language of the player; <c>null</c>, if nothing prevents it.</returns>
    public string? GetRefusal(Player player)
    {
        return HnmoWarpGuard.Refusal(player, this.Map) is { } refusal ? HnmoWarpGuard.TextFor(player, refusal) : null;
    }

    /// <summary>
    /// Moves the player to this place.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="forgetCommand">The server command which makes the client forget the place.</param>
    /// <returns>A task.</returns>
    public async ValueTask ReturnAsync(Player player, byte forgetCommand)
    {
        await player.InvokeViewPlugInAsync<IShowDialogPlugIn>(p => p.ShowDialogAsync(forgetCommand, 0)).ConfigureAwait(false);
        await player.WarpToAsync(new ExitGate
        {
            Map = this.Map,
            X1 = this.Position.X,
            X2 = this.Position.X,
            Y1 = this.Position.Y,
            Y2 = this.Position.Y,
        }).ConfigureAwait(false);
    }
}
