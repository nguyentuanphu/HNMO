// <copyright file="Extensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Converts values of the game to the numbers which the client knows in mini games.</summary>
internal static class Extensions
{
    /// <summary>Gets the answer to a player who wants to enter the Illusion Temple. Unconfirmed: the numbers, which are those of the other mini games.</summary>
    /// <param name="enterResult">The answer.</param>
    /// <returns>The number for the client.</returns>
    public static byte ToIllusionTempleEnterResult(this EnterResult enterResult) => enterResult switch
    {
        EnterResult.Success => 0,
        EnterResult.NotOpen => 2,
        EnterResult.CharacterLevelTooHigh => 3,
        EnterResult.CharacterLevelTooLow => 4,
        EnterResult.Full => 5,
        EnterResult.NotEnoughMoney => 7,
        EnterResult.PlayerKillerCantEnter => 8,
        _ => 1,
    };

    /// <summary>Gets the class for the result of the Illusion Temple. Unconfirmed: it's the first class of the same kind, without the later ones.</summary>
    /// <param name="characterClassNumber">The number of the class.</param>
    /// <returns>The number for the client.</returns>
    public static byte ToIllusionTempleCharacterClass(this byte characterClassNumber) => (byte)(characterClassNumber >> 2);

    /// <summary>Gets the seconds of a time.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The seconds, rounded up.</returns>
    public static double ToSeconds(this TimeSpan time) => Math.Ceiling(time.TotalSeconds);

    /// <summary>Makes a number fit into one byte.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The number between 0 and 255.</returns>
    public static byte ToByte(this int value) => (byte)Math.Clamp(value, byte.MinValue, byte.MaxValue);
}
