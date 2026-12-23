// <copyright file="ItemSockets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;

/// <summary>What is in the sockets of an item.</summary>
/// <remarks>The index of an option is its socket, and its sub type is the element, in the order which the client uses.</remarks>
internal static class ItemSockets
{
    private const byte SeedSphereGroup = 12;
    private const int FirstSeedSphere = 100;
    private const int LastSeedSphere = 129;

    private static readonly SocketElement[] Elements =
        [SocketElement.Fire, SocketElement.Water, SocketElement.Ice, SocketElement.Wind, SocketElement.Lightning, SocketElement.Earth];

    /// <summary>Gets the elements.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The element of each socket.</returns>
    public static SocketElement[] GetElements(Item item)
        => [.. Enumerable.Range(0, item.SocketCount).Select(slot => Find(item, slot)?.ItemOption is { } option ? Elements.ElementAtOrDefault(option.SubOptionType) : SocketElement.None)];

    /// <summary>Finds what is in a socket.</summary>
    /// <param name="item">The item.</param>
    /// <param name="slot">The number of the socket, from 0 on.</param>
    /// <returns>The option; <c>null</c> if the socket is empty.</returns>
    public static ItemOptionLink? Find(Item item, int slot) => item.ItemOptions.FirstOrDefault(x => x.Index == slot && x.ItemOption.GetKind() == ItemOptionKind.Socket);

    /// <summary>Finds the option which a seed sphere gives to an item. The seed decides the element, its level the option, and the sphere the level.</summary>
    /// <param name="options">The socket options which the item can have.</param>
    /// <param name="seedSphere">The seed sphere.</param>
    /// <returns>The option and its level; <c>null</c> if the item can't have it.</returns>
    /// <remarks>Unconfirmed: that the level of the seed is the number of the option, and that levels start with 1.</remarks>
    public static (IncreasableItemOption Option, int Level)? FindOption(IEnumerable<IncreasableItemOption> options, Item seedSphere)
    {
        if (seedSphere.Definition is not { Group: SeedSphereGroup, Number: >= FirstSeedSphere and <= LastSeedSphere and var number })
        {
            return null;
        }

        var (sphere, element) = Math.DivRem(number - FirstSeedSphere, Elements.Length);
        return options.FirstOrDefault(x => x.SubOptionType == element && x.Number == seedSphere.Level) is { } option ? (option, sphere + 1) : null;
    }
}
