// <copyright file="LegacyItemOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ServerImporter;

using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;

/// <summary>
/// Gives an imported item all its options, as the old server stored or sold it. Options the item cannot have here
/// are left out.
/// </summary>
internal static class LegacyItemOptions
{
    private const byte EmptySocket = 0xFE;
    private const byte NoSocket = 0xFF;
    private const int SocketOptionsPerLevel = 50;

    /// <summary>The first index of each element's seeds in the numbering of the socket bytes.</summary>
    private static readonly int[] SocketOptionIndexOffsets = [0, 10, 16, 21, 29, 36];

    /// <summary>The bits of the colours of a Fenrir, which take the place of the excellent options.</summary>
    private static readonly (int Bit, ItemOptionType Type)[] FenrirOptions =
    [
        (1, ItemOptionTypes.BlackFenrir),
        (2, ItemOptionTypes.BlueFenrir),
        (4, ItemOptionTypes.GoldFenrir),
    ];

    /// <summary>Adds the luck, the normal option and the excellent options (of wings and Fenrirs: their own kinds).</summary>
    /// <param name="context">The context which creates the option links.</param>
    /// <param name="item">The item with its definition.</param>
    /// <param name="luck">Whether the item has luck.</param>
    /// <param name="optionLevel">The level of the normal option (0: none); of a Dinorant the bits of its options.</param>
    /// <param name="excellentBits">The excellent bits (bit n-1 for option n).</param>
    public static void Add(IContext context, Item item, bool luck, byte optionLevel, byte excellentBits)
    {
        var possible = PossibleOptions(item);
        if (luck)
        {
            AddLink(context, item, possible.FirstOrDefault(o => o.OptionType == ItemOptionTypes.Luck));
        }

        var isWing = possible.Any(o => o.OptionType == ItemOptionTypes.Wing);
        AddNormalOption(context, item, possible, optionLevel, isWing ? (excellentBits >> 4) & 0b11 : 0);

        // The upper two bits of wings choose the kind of their normal option.
        var numberedBits = isWing ? excellentBits & 0x0F : excellentBits;
        foreach (var option in possible.Where(o => (o.OptionType == ItemOptionTypes.Excellent || o.OptionType == ItemOptionTypes.Wing) && o.Number is >= 1 and <= 6))
        {
            if ((numberedBits & (1 << (option.Number - 1))) != 0)
            {
                AddLink(context, item, option);
            }
        }

        foreach (var (bit, type) in FenrirOptions)
        {
            if ((excellentBits & bit) != 0)
            {
                AddLink(context, item, possible.FirstOrDefault(o => o.OptionType == type));
            }
        }
    }

    /// <summary>
    /// Adds what only a stored item has: its ancient set with the bonus, the level 380 option, the Jewel of Harmony option
    /// and its sockets with their seed spheres.
    /// </summary>
    /// <param name="context">The context which creates the option links.</param>
    /// <param name="item">The item with its definition.</param>
    /// <param name="decoded">The stored item.</param>
    public static void AddStored(IContext context, Item item, LegacyDecodedItem decoded)
    {
        var possible = PossibleOptions(item);
        AddAncientSet(context, item, decoded.AncientFlags);

        if (decoded.HasGuardianOption)
        {
            foreach (var option in possible.Where(o => o.OptionType == ItemOptionTypes.GuardianOption))
            {
                AddLink(context, item, option);
            }
        }

        if (item.Definition!.MaximumSockets > 0)
        {
            AddSockets(context, item, possible, decoded.SocketBytes);
            if (decoded.HarmonyByte is not (0 or 0x0F or 0xFF) && item.SocketCount > 0)
            {
                AddLink(context, item, possible.FirstOrDefault(o => o.OptionType == ItemOptionTypes.SocketBonusOption && o.Number == decoded.HarmonyByte));
            }
        }
        else if (decoded.HarmonyByte is not (0 or 0xFF))
        {
            var number = decoded.HarmonyByte >> 4;
            var level = decoded.HarmonyByte & 0x0F;
            var harmony = possible.FirstOrDefault(o => o.OptionType == ItemOptionTypes.HarmonyOption && o.Number == number);
            if (harmony?.LevelDependentOptions.Any(l => l.Level == level) is true)
            {
                AddLink(context, item, harmony, level);
            }
        }
        else
        {
            // No Jewel of Harmony was used.
        }
    }

    private static List<IncreasableItemOption> PossibleOptions(Item item)
        => item.Definition!.PossibleItemOptions.SelectMany(o => o.PossibleOptions).ToList();

    private static void AddNormalOption(IContext context, Item item, List<IncreasableItemOption> possible, byte optionLevel, int optionNumber)
    {
        if (optionLevel == 0)
        {
            return;
        }

        var normal = possible.Where(o => o.OptionType == ItemOptionTypes.Option).ToList();
        var bitOptions = normal.Count > 1 ? normal.Where(o => o.IsFixedOption()).ToList() : [];
        if (bitOptions.Count > 0)
        {
            foreach (var option in bitOptions.Where(o => (optionLevel & o.Number) != 0))
            {
                AddLink(context, item, option);
            }

            return;
        }

        AddLink(context, item, normal.FirstOrDefault(o => o.Number == optionNumber) ?? normal.FirstOrDefault(), Math.Min((int)optionLevel, 7));
    }

    private static void AddAncientSet(IContext context, Item item, byte ancientFlags)
    {
        var discriminator = ancientFlags & 0b0011;
        var bonusLevel = (ancientFlags & 0b1100) >> 2;
        if (discriminator == 0
            || item.Definition!.PossibleItemSetGroups
                .SelectMany(g => g.Items)
                .FirstOrDefault(i => i.ItemDefinition == item.Definition && i.AncientSetDiscriminator == discriminator) is not { } itemOfSet)
        {
            return;
        }

        item.ItemSetGroups.Add(itemOfSet);
        if (bonusLevel > 0)
        {
            AddLink(context, item, itemOfSet.BonusOption, bonusLevel);
        }
    }

    private static void AddSockets(IContext context, Item item, List<IncreasableItemOption> possible, byte[] socketBytes)
    {
        // An old slot without any socket data is all zero. As socket bytes that would be the same seed five times,
        // which no item can have.
        if (socketBytes.All(b => b == 0))
        {
            return;
        }

        foreach (var socket in socketBytes.Where(b => b != NoSocket).Take(item.Definition!.MaximumSockets))
        {
            var index = item.SocketCount++;
            if (socket == EmptySocket)
            {
                continue;
            }

            var optionIndex = socket % SocketOptionsPerLevel;
            var element = Array.FindLastIndex(SocketOptionIndexOffsets, offset => offset <= optionIndex);
            var number = optionIndex - SocketOptionIndexOffsets[element];
            AddLink(
                context,
                item,
                possible.FirstOrDefault(o => o.OptionType == ItemOptionTypes.SocketOption && o.SubOptionType == element && o.Number == number),
                (socket / SocketOptionsPerLevel) + 1,
                index);
        }
    }

    private static void AddLink(IContext context, Item item, IncreasableItemOption? option, int level = 0, int index = 0)
    {
        if (option is null)
        {
            return;
        }

        var link = context.CreateNew<ItemOptionLink>();
        link.ItemOption = option;
        link.Level = level;
        link.Index = index;
        item.ItemOptions.Add(link);
    }
}
