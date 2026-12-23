// <copyright file="SocketRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The rules of seed spheres and sockets.</summary>
public static class SocketRules
{
    private const int BonusSockets = 3;

    private static readonly SocketElement[][] WeaponCombinations =
    [
        [SocketElement.Fire, SocketElement.Lightning, SocketElement.Ice],
        [SocketElement.Lightning, SocketElement.Ice, SocketElement.Fire],
    ];

    private static readonly SocketElement[][] ArmorCombinations =
    [
        [SocketElement.Water, SocketElement.Earth, SocketElement.Wind],
        [SocketElement.Earth, SocketElement.Wind, SocketElement.Water],
    ];

    /// <summary>Gets the number of the seed sphere which comes out of a seed and a sphere.</summary>
    /// <param name="seedNumber">The number of the seed, from 60 to 65.</param>
    /// <param name="sphereNumber">The number of the sphere, from 70 to 74.</param>
    /// <returns>The number of the seed sphere.</returns>
    public static int GetSeedSphereNumber(int seedNumber, int sphereNumber) => 100 + (seedNumber - 60) + ((sphereNumber - 70) * 6);

    /// <summary>Determines whether a seed sphere can be mounted into a socket.</summary>
    /// <param name="sockets">The elements in the sockets of the item.</param>
    /// <param name="slot">The number of the socket, from 0 on.</param>
    /// <returns><c>true</c>, if the socket exists and is empty.</returns>
    public static bool CanMount(IReadOnlyList<SocketElement> sockets, int slot)
        => slot >= 0 && slot < sockets.Count && sockets[slot] == SocketElement.None;

    /// <summary>Determines whether a seed sphere can be taken out of a socket.</summary>
    /// <param name="sockets">The elements in the sockets of the item.</param>
    /// <param name="slot">The number of the socket, from 0 on.</param>
    /// <returns><c>true</c>, if the socket exists and isn't empty.</returns>
    public static bool CanRemove(IReadOnlyList<SocketElement> sockets, int slot)
        => slot >= 0 && slot < sockets.Count && sockets[slot] != SocketElement.None;

    /// <summary>Determines whether the first three sockets have the elements for a bonus option in the right order.</summary>
    /// <param name="isWeapon">If set to <c>true</c>, the item is a weapon, otherwise armor.</param>
    /// <param name="sockets">The elements in the sockets of the item.</param>
    /// <returns><c>true</c>, if they do.</returns>
    public static bool HasBonusCombination(bool isWeapon, IReadOnlyList<SocketElement> sockets) => GetBonusCombination(isWeapon, sockets) >= 0;

    /// <summary>Gets which of the two orders for a bonus option the first three sockets have.</summary>
    /// <param name="isWeapon">If set to <c>true</c>, the item is a weapon, otherwise armor.</param>
    /// <param name="sockets">The elements in the sockets of the item.</param>
    /// <returns>The index, or -1 for none.</returns>
    public static int GetBonusCombination(bool isWeapon, IReadOnlyList<SocketElement> sockets)
        => Array.FindIndex(isWeapon ? WeaponCombinations : ArmorCombinations, combination => combination.SequenceEqual(sockets.Take(BonusSockets)));

    /// <summary>Rolls the bonus option after a seed sphere was mounted.</summary>
    /// <param name="isWeapon">If set to <c>true</c>, the item is a weapon, otherwise armor.</param>
    /// <param name="sockets">The elements with the new one.</param>
    /// <param name="mountedSlot">The socket of the new one.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns><c>true</c>, if the item gets the bonus option.</returns>
    public static bool RollBonus(bool isWeapon, IReadOnlyList<SocketElement> sockets, int mountedSlot, IRandomizer randomizer)
        => mountedSlot < BonusSockets && HasBonusCombination(isWeapon, sockets) && randomizer.NextRandomBool(30);
}
