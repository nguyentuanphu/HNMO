// <copyright file="ItemSerializerExtended.cs" company="HNMO">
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

/// <summary>Writes items for the extended clients: 5 bytes, and more only for what the item has.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemSerializerExtended_Name), Description = nameof(PlugInResources.ItemSerializerExtended_Description), ResourceType = typeof(PlugInResources))]
[Guid("9EBB4761-93D4-49DE-AC53-BD8744315439")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ItemSerializerExtended : IItemSerializer
{
    private const int HeaderLength = 5;
    private const int NoBonus = 0x0F;

    [Flags]
    private enum OptionFlags : byte
    {
        Option = 0x01,
        Luck = 0x02,
        Skill = 0x04,
        Excellent = 0x08,
        Ancient = 0x10,
        Harmony = 0x20,
        Guardian = 0x40,
        Sockets = 0x80,
    }

    /// <inheritdoc />
    public int NeededSpace => 15;

    /// <inheritdoc />
    public int SerializeItem(Span<byte> target, Item item)
    {
        var definition = item.GetNeededDefinition();
        target[..Math.Min(target.Length, this.NeededSpace)].Clear();
        var normalOption = item.GetNormalOption();
        var excellent = ItemSerializerHelper.GetExcellentByte(item) | ItemSerializerHelper.GetFenrirByte(item);
        var set = item.FindAncientSet();
        var harmony = item.Find(ItemOptionTypes.HarmonyOption);
        var flags = (normalOption is null ? default : OptionFlags.Option)
            | (item.Find(ItemOptionTypes.Luck) is null ? default : OptionFlags.Luck)
            | (item.HasSkill ? OptionFlags.Skill : default)
            | (excellent == 0 ? default : OptionFlags.Excellent)
            | (set is null ? default : OptionFlags.Ancient)
            | (harmony is null ? default : OptionFlags.Harmony)
            | (item.Find(ItemOptionTypes.GuardianOption) is null ? default : OptionFlags.Guardian)
            | (item.SocketCount > 0 ? OptionFlags.Sockets : default);
        target[0] = (byte)((definition.Group << 4) | ((definition.Number >> 8) & 0x0F));
        target[1] = (byte)definition.Number;
        target[2] = item.GetShownLevel();
        target[3] = item.Durability();
        target[4] = (byte)flags;
        var length = HeaderLength;
        if (normalOption is { } option)
        {
            target[length++] = (byte)((option.Number << 4) | (option.Level & 0x0F));
        }

        if (excellent != 0)
        {
            target[length++] = (byte)excellent;
        }

        if (set is not null)
        {
            target[length++] = (byte)(((item.Find(ItemOptionTypes.AncientBonus)?.Level ?? 0) << 4) | (set.AncientSetDiscriminator & 0x0F));
        }

        if (harmony is not null)
        {
            target[length++] = ItemSerializerHelper.GetHarmonyByte(item);
        }

        if (item.SocketCount > 0)
        {
            var count = Math.Min(item.SocketCount, ItemSerializerHelper.MaximumSockets);
            target[length++] = (byte)((ItemSerializerHelper.GetSocketBonusByte(item) << 4) | count);
            ItemSerializerHelper.SetSocketBytes(target.Slice(length, count), item);
            length += count;
        }

        return length;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Known mistake, kept on purpose: the kind of a Fenrir is read as an excellent option, which a Fenrir doesn't have. So that's an
    /// <see cref="InvalidOperationException"/>.
    /// </remarks>
    public Item DeserializeItem(Span<byte> source, GameConfiguration gameConfiguration, IContext persistenceContext)
    {
        var reader = new ItemReader(gameConfiguration, persistenceContext, source[0] >> 4, ((source[0] & 0x0F) << 8) | source[1]);
        var flags = (OptionFlags)source[4];
        reader.Item.Level = source[2];
        reader.Item.Durability = source[3];
        reader.Item.HasSkill = flags.HasFlag(OptionFlags.Skill);
        var position = HeaderLength;
        if (flags.HasFlag(OptionFlags.Option))
        {
            reader.AddNormalOption(source[position] >> 4, source[position] & 0x0F);
            position++;
        }

        if (flags.HasFlag(OptionFlags.Luck))
        {
            reader.Add(ItemOptionTypes.Luck);
        }

        if (flags.HasFlag(OptionFlags.Excellent))
        {
            reader.AddExcellentOptions(source[position++]);
        }

        if (flags.HasFlag(OptionFlags.Ancient))
        {
            reader.AddAncientSet(source[position] & 0x0F, source[position] >> 4);
            position++;
        }

        if (flags.HasFlag(OptionFlags.Harmony))
        {
            reader.AddHarmonyOption(source[position++]);
        }

        if (flags.HasFlag(OptionFlags.Guardian))
        {
            reader.Add(ItemOptionTypes.GuardianOption);
        }

        if (flags.HasFlag(OptionFlags.Sockets))
        {
            var (bonus, count) = (source[position] >> 4, source[position] & 0x0F);
            reader.AddSockets(source.Slice(position + 1, count));
            if (bonus != NoBonus)
            {
                reader.Add(ItemOptionTypes.SocketBonusOption, bonus, 0);
            }
        }

        return reader.Item;
    }
}
