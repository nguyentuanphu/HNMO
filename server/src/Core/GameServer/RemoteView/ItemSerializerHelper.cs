// <copyright file="ItemSerializerHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>The parts of the bytes of an item which several clients share.</summary>
public static class ItemSerializerHelper
{
    /// <summary>The byte of a socket which the item doesn't have.</summary>
    internal const byte NoSocket = 0xFF;

    /// <summary>The byte of a socket without a sphere.</summary>
    internal const byte EmptySocket = 0xFE;

    /// <summary>The number of sockets for which there is space.</summary>
    internal const int MaximumSockets = 5;

    /// <summary>The distance between two levels of a sphere.</summary>
    internal const int SphereLevelSize = 50;

    private const int MaximumSphereLevelIndex = 4;

    /// <summary>Gets the first number of each element: fire, water, ice, wind, lightning and earth.</summary>
    internal static ReadOnlySpan<byte> ElementOffsets => [0, 10, 16, 21, 29, 36];

    /// <summary>Gets the excellent options, or the special options of wings.</summary>
    /// <param name="item">The item.</param>
    /// <returns>One bit for each option.</returns>
    public static byte GetExcellentByte(Item item) => (byte)(GetBits(item, ItemOptionTypes.Excellent) | GetBits(item, ItemOptionTypes.Wing));

    /// <summary>Gets the kind of a Fenrir.</summary>
    /// <param name="item">The item.</param>
    /// <returns>1 for a black one, 2 for a blue one, 4 for a golden one; 0 for everything else.</returns>
    public static byte GetFenrirByte(Item item)
        => (byte)((item.Find(ItemOptionTypes.BlackFenrir) is null ? 0 : 1)
                | (item.Find(ItemOptionTypes.BlueFenrir) is null ? 0 : 2)
                | (item.Find(ItemOptionTypes.GoldFenrir) is null ? 0 : 4));

    /// <summary>Gets the harmony option.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The number of the option in the upper half, its level in the lower one; 0 if there is none.</returns>
    public static byte GetHarmonyByte(Item item)
        => item.Find(ItemOptionTypes.HarmonyOption) is { } link ? (byte)((link.ItemOption!.Number << 4) | (link.Level & 0x0F)) : (byte)0;

    /// <summary>Gets the bonus of the sockets.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The number of the bonus; 255 if there is none; 0 for an item without sockets.</returns>
    public static byte GetSocketBonusByte(Item item)
        => item.SocketCount == 0 ? (byte)0 : (byte)(item.Find(ItemOptionTypes.SocketBonusOption)?.ItemOption!.Number ?? 0xFF);

    /// <summary>Writes the sockets.</summary>
    /// <param name="target">Where they are written, one byte for each.</param>
    /// <param name="item">The item.</param>
    public static void SetSocketBytes(Span<byte> target, Item item)
    {
        for (var i = 0; i < target.Length; i++)
        {
            target[i] = i >= item.SocketCount ? NoSocket
                : item.ItemOptions.FirstOrDefault(x => x.Index == i && x.ItemOption?.OptionType == ItemOptionTypes.SocketOption) is not { } link ? EmptySocket
                : (byte)((Math.Clamp(link.Level - 1, 0, MaximumSphereLevelIndex) * SphereLevelSize) + ElementOffsets[link.ItemOption!.SubOptionType] + link.ItemOption.Number);
        }
    }

    /// <summary>Gets the first option of a type.</summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The type.</param>
    /// <returns>The option; <c>null</c> if the item has none.</returns>
    internal static ItemOptionLink? Find(this Item item, ItemOptionType type) => item.ItemOptions.FirstOrDefault(x => x.ItemOption?.OptionType == type);

    /// <summary>Gets the numbers of all options of a type.</summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The type.</param>
    /// <returns>One bit for each option.</returns>
    internal static byte GetBits(Item item, ItemOptionType type)
        => (byte)item.ItemOptions.Where(x => x.ItemOption?.OptionType == type).Aggregate(0, (bits, x) => bits | ((1 << (x.ItemOption!.Number - 1)) & 0x3F));

    /// <summary>Gets the first set with an ancient item to which the item belongs.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The item of the set; <c>null</c> if the item isn't ancient.</returns>
    internal static ItemOfItemSet? FindAncientSet(this Item item) => item.ItemSetGroups.FirstOrDefault(x => x.AncientSetDiscriminator != 0);

    /// <summary>Gets the level which the client is told. It learns the one of a pet in another way.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The level.</returns>
    internal static byte GetShownLevel(this Item item) => item.IsTrainablePet() ? (byte)0 : item.Level;

    /// <summary>Determines whether an option is fixed: a normal option without levels.</summary>
    /// <param name="option">The option.</param>
    /// <returns><c>true</c> if it is.</returns>
    internal static bool IsFixedOption(this IncreasableItemOption option)
        => option.OptionType == ItemOptionTypes.Option && option.LevelDependentOptions.Count == 0;

    /// <summary>Gets the normal option.</summary>
    /// <param name="item">The item.</param>
    /// <returns>Its number and level; <c>null</c> if there is none. Fixed options have the number 0, and their numbers together are the level.</returns>
    internal static (int Number, int Level)? GetNormalOption(this Item item)
    {
        ItemOptionLink[] links = [.. item.ItemOptions.Where(x => x.ItemOption?.OptionType == ItemOptionTypes.Option)];
        return links.FirstOrDefault(x => !x.ItemOption!.IsFixedOption()) is { } link ? (link.ItemOption!.Number, link.Level)
            : links.Length > 0 ? (0, links.Aggregate(0, (bits, x) => bits | x.ItemOption!.Number))
            : null;
    }

    /// <summary>Gets the byte with the skill, the level, the luck and the lower part of the normal option.</summary>
    /// <param name="item">The item.</param>
    /// <param name="level">The level.</param>
    /// <param name="optionLevel">The level of the normal option.</param>
    /// <returns>The byte.</returns>
    internal static byte GetLevelByte(Item item, int level, int optionLevel)
        => (byte)((item.HasSkill ? 0x80 : 0) | ((level << 3) & 0x78) | (item.Find(ItemOptionTypes.Luck) is null ? 0 : 0x04) | (optionLevel & 0x03));

    /// <summary>Gets the definition of an item, which has to be there.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">The item has no definition.</exception>
    internal static ItemDefinition GetNeededDefinition(this Item item) => item.Definition ?? throw new ArgumentException("The item has no definition.", nameof(item));
}
