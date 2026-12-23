// <copyright file="Extensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Converts values of the game to the numbers which the client knows in mini games.</summary>
internal static class Extensions
{
    /// <summary>Gets the answer to a player who wants to enter the Illusion Temple.</summary>
    /// <param name="enterResult">The answer.</param>
    /// <returns>The number for the client.</returns>
    public static byte ToIllusionTempleEnterResult(this EnterResult enterResult) => enterResult switch
    {
        EnterResult.Success => 0,
        EnterResult.NotOpen => 1,
        EnterResult.Full => 4,
        EnterResult.PlayerKillerCantEnter => 7,
        _ => 3,
    };

    /// <summary>Gets the class for the result of the Illusion Temple: the kind of class in the low four bits, and how far it is evolved in the others.</summary>
    /// <param name="characterClassNumber">The number of the class.</param>
    /// <returns>The number for the client.</returns>
    public static byte ToIllusionTempleCharacterClass(this byte characterClassNumber)
    {
        // The client counts the second class as 3.
        var evolution = characterClassNumber % 4 is var rest && rest == 1 ? 3 : rest;
        return (byte)((evolution << 4) | (characterClassNumber / 4));
    }

    /// <summary>Gets the seconds of a time.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The seconds, rounded up.</returns>
    public static double ToSeconds(this TimeSpan time) => Math.Ceiling(time.TotalSeconds);
}
