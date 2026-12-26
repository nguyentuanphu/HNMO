// <copyright file="BotAccountItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;

/// <summary>
/// What the game and the saved data both tell about an item, so that the two can be compared.
/// </summary>
/// <param name="Slot">Its place.</param>
/// <param name="Group">The group of its definition.</param>
/// <param name="Number">The number of its definition.</param>
/// <param name="Level">Its level.</param>
/// <param name="Durability">Its durability, or how many pieces a stack has.</param>
internal sealed record BotAccountItem(byte Slot, byte Group, ushort Number, byte Level, byte Durability)
{
    private const byte HasOption = 0x01;
    private const byte HasExcellent = 0x08;
    private const byte HasAncient = 0x10;
    private const byte HasHarmony = 0x20;
    private const byte HasSockets = 0x80;

    /// <summary>
    /// Reads a saved item.
    /// </summary>
    /// <param name="item">The saved item.</param>
    /// <returns>The item.</returns>
    public static BotAccountItem From(Item item)
        => new(item.ItemSlot, (byte)(item.Definition?.Group ?? 0), (ushort)(item.Definition?.Number ?? 0), item.IsTrainablePet() ? (byte)0 : (byte)item.Level, item.Durability());

    /// <summary>
    /// Reads an item as the game sends it.
    /// </summary>
    /// <param name="slot">Its place.</param>
    /// <param name="data">The bytes, beginning at the item. There may be more behind it.</param>
    /// <param name="length">How many bytes belong to it.</param>
    /// <returns>The item.</returns>
    public static BotAccountItem Read(byte slot, ReadOnlySpan<byte> data, out int length)
    {
        var options = data[4];
        length = 5;
        foreach (var flag in (ReadOnlySpan<byte>)[HasOption, HasExcellent, HasAncient, HasHarmony])
        {
            length += (options & flag) != 0 ? 1 : 0;
        }

        if ((options & HasSockets) != 0)
        {
            // One byte with the bonus and the number of sockets, then one byte for each socket.
            length += 1 + (data[length] & 0xF);
        }

        return new(slot, (byte)(data[0] >> 4), (ushort)(((data[0] & 0xF) << 8) + data[1]), data[2], data[3]);
    }

    /// <inheritdoc />
    public override string ToString() => $"{this.Group}:{this.Number}+{this.Level} ({this.Durability}) @{this.Slot}";
}
