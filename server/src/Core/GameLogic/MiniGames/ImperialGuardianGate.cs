// <copyright file="ImperialGuardianGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>A gate or a statue in the fortress of the Imperial Guardian.</summary>
/// <param name="Npc">Who stands for it on the map.</param>
/// <param name="Area">The tiles which it blocks; <c>null</c> if it doesn't block any.</param>
public sealed record ImperialGuardianGate(AttackableNpcBase Npc, (byte StartX, byte StartY, byte EndX, byte EndY)? Area)
{
    /// <summary>Gets or sets a value indicating whether it's destroyed.</summary>
    public bool IsDestroyed { get; set; }

    /// <summary>Gets the tiles which a gate blocks.</summary>
    /// <param name="x">Its column.</param>
    /// <param name="y">Its row.</param>
    /// <param name="direction">Its direction.</param>
    /// <returns>The first and the last tile.</returns>
    public static (byte StartX, byte StartY, byte EndX, byte EndY) GetArea(byte x, byte y, Direction direction)
    {
        var (left, top, right, bottom) = direction switch
        {
            Direction.SouthWest => (2, 0, 2, 3),
            Direction.SouthEast => (3, 2, 0, 2),
            Direction.NorthEast => (2, 3, 2, 0),
            Direction.NorthWest => (0, 2, 3, 2),
            _ => (1, 1, 1, 1),
        };
        return (Limit(x - left), Limit(y - top), Limit(x + right), Limit(y + bottom));

        static byte Limit(int value) => (byte)Math.Clamp(value, byte.MinValue, byte.MaxValue);
    }
}
