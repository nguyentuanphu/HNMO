// <copyright file="ItemDataExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Entities;

/// <summary>Makes the bytes of items for the packets.</summary>
internal static class ItemDataExtensions
{
    /// <summary>Gets the bytes of an item.</summary>
    /// <param name="serializer">The serializer.</param>
    /// <param name="item">The item.</param>
    /// <returns>Only the bytes which the item needs.</returns>
    public static ReadOnlyMemory<byte> GetData(this IItemSerializer serializer, Item item)
    {
        var data = new byte[serializer.NeededSpace];
        return data.AsMemory(0, serializer.SerializeItem(data, item));
    }

    /// <summary>Gets the bytes of an item with zeros behind it.</summary>
    /// <param name="serializer">The serializer.</param>
    /// <param name="item">The item. Without one, there are only zeros.</param>
    /// <returns>As many bytes as the biggest item needs.</returns>
    /// <remarks>PARITY-QUIRK-01: Two views don't cut the unused bytes off.</remarks>
    public static ReadOnlyMemory<byte> GetPaddedData(this IItemSerializer serializer, Item? item)
    {
        var data = new byte[serializer.NeededSpace];
        if (item is not null)
        {
            serializer.SerializeItem(data, item);
        }

        return data;
    }

    /// <summary>Gets the bytes of a list of items. Each one begins with its slot.</summary>
    /// <param name="serializer">The serializer.</param>
    /// <param name="items">The items.</param>
    /// <returns>The bytes.</returns>
    public static ReadOnlyMemory<byte> GetListData(this IItemSerializer serializer, IReadOnlyCollection<Item> items)
    {
        var data = new byte[items.Count * (serializer.NeededSpace + 1)];
        var length = 0;
        foreach (var item in items)
        {
            data[length++] = item.ItemSlot;
            length += serializer.SerializeItem(data.AsSpan(length, serializer.NeededSpace), item);
        }

        return data.AsMemory(0, length);
    }
}
