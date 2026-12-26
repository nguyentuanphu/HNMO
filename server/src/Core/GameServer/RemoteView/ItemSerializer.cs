// <copyright file="ItemSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;
using HNMO.Persistence;

/// <summary>Writes items for the clients of season 6.</summary>
/// <remarks>
/// Unconfirmed: fixed options don't use the bits for the number of the normal option.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemSerializer_Name), Description = nameof(PlugInResources.ItemSerializer_Description), ResourceType = typeof(PlugInResources))]
[Guid("3607902F-C7A8-40D0-823A-186F3BF630C7")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class ItemSerializer : IItemSerializer
{
    private const int GuardianFlag = 0x08;
    private const int FirstSocket = 7;

    /// <inheritdoc />
    public int NeededSpace => 12;

    /// <inheritdoc />
    public int SerializeItem(Span<byte> target, Item item)
    {
        var definition = item.GetNeededDefinition();
        target[..this.NeededSpace].Clear();
        var (optionNumber, optionLevel) = item.GetNormalOption() ?? default;
        target[0] = (byte)definition.Number;
        target[1] = ItemSerializerHelper.GetLevelByte(item, item.GetShownLevel(), optionLevel);
        target[2] = item.Durability();
        target[3] = (byte)(((definition.Number & 0x100) >> 1)
            | ((optionLevel & 0x04) << 4)
            | ((optionNumber & 0x03) << 4)
            | ItemSerializerHelper.GetExcellentByte(item)
            | ItemSerializerHelper.GetFenrirByte(item));
        if (item.FindAncientSet() is { } set)
        {
            target[4] = (byte)((((item.Find(ItemOptionTypes.AncientBonus)?.Level ?? 0) << 2) & 0x0C) | (set.AncientSetDiscriminator & 0x03));
        }

        target[5] = (byte)((definition.Group << 4) | (item.Find(ItemOptionTypes.GuardianOption) is null ? 0 : GuardianFlag));
        target[6] = (byte)(ItemSerializerHelper.GetHarmonyByte(item) | ItemSerializerHelper.GetSocketBonusByte(item));
        ItemSerializerHelper.SetSocketBytes(target.Slice(FirstSocket, ItemSerializerHelper.MaximumSockets), item);
        return this.NeededSpace;
    }

    /// <inheritdoc />
    public Item DeserializeItem(Span<byte> source, GameConfiguration gameConfiguration, IContext persistenceContext)
    {
        // Known mistake of the format, kept on purpose: the highest bit of the number is in the fourth byte, but it's taken from the first one.
        var reader = new ItemReader(gameConfiguration, persistenceContext, source[5] >> 4, source[0] + ((source[0] & 0x80) << 1));
        reader.ReadLevelByte(source[1]);
        reader.Item.Durability = source[2];
        var isWing = reader.Item.IsWing();
        var optionLevel = (source[1] & 0x03) | ((source[3] & 0x40) >> 4);
        if (optionLevel > 0)
        {
            reader.AddNormalOption(isWing ? (source[3] >> 4) & 0x03 : null, optionLevel);
        }

        AddSpecialOptions(reader, source[3] & (isWing ? 0x0F : 0x3F));
        if ((source[4] & 0x03) != 0)
        {
            reader.AddAncientSet(source[4] & 0x03, (source[4] >> 2) & 0x03);
        }

        if ((source[5] & GuardianFlag) != 0)
        {
            reader.Add(ItemOptionTypes.GuardianOption);
        }

        reader.AddSockets(source.Slice(FirstSocket, ItemSerializerHelper.MaximumSockets));
        AddHarmonyOrSocketBonus(reader, source[6]);
        return reader.Item;
    }

    private static void AddSpecialOptions(ItemReader reader, int bits)
    {
        if (reader.Item.Definition is { Group: 13, Number: 37 })
        {
            ItemOptionType[] types = [ItemOptionTypes.BlackFenrir, ItemOptionTypes.BlueFenrir, ItemOptionTypes.GoldFenrir];
            for (var i = 0; i < types.Length; i++)
            {
                if ((bits & (1 << i)) != 0)
                {
                    reader.Add(types[i]);
                }
            }
        }
        else
        {
            reader.AddExcellentOptions(bits);
        }
    }

    private static void AddHarmonyOrSocketBonus(ItemReader reader, byte value)
    {
        if (reader.Item.SocketCount == 0 && value != 0)
        {
            reader.AddHarmonyOption(value);
        }
        else if (reader.Item.SocketCount > 0 && value != ItemSerializerHelper.NoSocket)
        {
            reader.Add(ItemOptionTypes.SocketBonusOption, value, 0);
        }
        else
        {
            // There is none.
        }
    }
}
