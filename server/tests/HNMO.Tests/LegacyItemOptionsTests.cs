// <copyright file="LegacyItemOptionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ServerImporter;
using HNMO.Persistence.InMemory;

/// <summary>
/// Behavioral tests for <see cref="LegacyItemOptions"/>.
/// </summary>
[TestFixture]
public class LegacyItemOptionsTests
{
    /// <summary>
    /// Verifies <see cref="LegacyItemOptions.Add"/> adds luck, normal option (clamped to 7),
    /// excellent bits, wing upper bits, and Fenrir color bits.
    /// </summary>
    [Test]
    public void AddAppliesLuckNormalExcellentWingAndFenrirOptions()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var optionDef = context.CreateNew<ItemOptionDefinition>();
        var luck = CreateOption(context, ItemOptionTypes.Luck, 0);
        var wingOpt1 = CreateOption(context, ItemOptionTypes.Option, 1);
        wingOpt1.LevelDependentOptions.Add(context.CreateNew<ItemOptionOfLevel>());
        var wingOpt2 = CreateOption(context, ItemOptionTypes.Option, 2);
        wingOpt2.LevelDependentOptions.Add(context.CreateNew<ItemOptionOfLevel>());
        var wingExc = CreateOption(context, ItemOptionTypes.Wing, 2);
        var blueFenrir = CreateOption(context, ItemOptionTypes.BlueFenrir, 0);
        optionDef.PossibleOptions.Add(luck);
        optionDef.PossibleOptions.Add(wingOpt1);
        optionDef.PossibleOptions.Add(wingOpt2);
        optionDef.PossibleOptions.Add(wingExc);
        optionDef.PossibleOptions.Add(blueFenrir);

        var def = context.CreateNew<ItemDefinition>();
        def.PossibleItemOptions.Add(optionDef);

        var item = context.CreateNew<Item>();
        item.Definition = def;

        // excellentBits: bit 1 (0x02) -> Wing #2, upper bits (0x20 >> 4 = 2) -> wingOpt2, bit 1 also -> BlueFenrir.
        LegacyItemOptions.Add(context, item, luck: true, optionLevel: 9, excellentBits: 0x22);

        Assert.Multiple(() =>
        {
            Assert.That(item.ItemOptions.Any(o => o.ItemOption == luck), Is.True);
            Assert.That(item.ItemOptions.Single(o => o.ItemOption == wingOpt2).Level, Is.EqualTo(7));
            Assert.That(item.ItemOptions.Any(o => o.ItemOption == wingExc), Is.True);
            Assert.That(item.ItemOptions.Any(o => o.ItemOption == blueFenrir), Is.True);
        });
    }

    /// <summary>
    /// Verifies <see cref="LegacyItemOptions.AddStored"/> applies ancient set + bonus level,
    /// guardian option, Harmony option (ignoring invalid levels), and sockets (ignoring all-zero).
    /// </summary>
    [Test]
    public void AddStoredAppliesAncientGuardianHarmonyAndSockets()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var optionDef = context.CreateNew<ItemOptionDefinition>();
        var guardian = CreateOption(context, ItemOptionTypes.GuardianOption, 1);
        var harmony = CreateOption(context, ItemOptionTypes.HarmonyOption, 2);
        var harmonyLevel = context.CreateNew<ItemOptionOfLevel>();
        harmonyLevel.Level = 3;
        harmony.LevelDependentOptions.Add(harmonyLevel);
        var socketOpt = CreateOption(context, ItemOptionTypes.SocketOption, 0);
        socketOpt.SubOptionType = 0;
        var socketBonus = CreateOption(context, ItemOptionTypes.SocketBonusOption, 1);
        optionDef.PossibleOptions.Add(guardian);
        optionDef.PossibleOptions.Add(harmony);
        optionDef.PossibleOptions.Add(socketOpt);
        optionDef.PossibleOptions.Add(socketBonus);

        var def = context.CreateNew<ItemDefinition>();
        def.PossibleItemOptions.Add(optionDef);

        var ancientBonus = CreateOption(context, ItemOptionTypes.AncientBonus, 1);
        var itemOfSet = context.CreateNew<ItemOfItemSet>();
        itemOfSet.ItemDefinition = def;
        itemOfSet.AncientSetDiscriminator = 1;
        itemOfSet.BonusOption = ancientBonus;
        var setGroup = context.CreateNew<ItemSetGroup>();
        setGroup.Items.Add(itemOfSet);
        def.PossibleItemSetGroups.Add(setGroup);

        var normalItem = context.CreateNew<Item>();
        normalItem.Definition = def;
        LegacyItemOptions.AddStored(
            context,
            normalItem,
            new LegacyDecodedItem { AncientFlags = 0x09, HasGuardianOption = true, HarmonyByte = 0x23, SocketBytes = [0, 0, 0, 0, 0] });

        Assert.Multiple(() =>
        {
            Assert.That(normalItem.ItemSetGroups, Contains.Item(itemOfSet));
            Assert.That(normalItem.ItemOptions.Single(o => o.ItemOption == ancientBonus).Level, Is.EqualTo(2));
            Assert.That(normalItem.ItemOptions.Any(o => o.ItemOption == guardian), Is.True);
            Assert.That(normalItem.ItemOptions.Single(o => o.ItemOption == harmony).Level, Is.EqualTo(3));
        });

        // Invalid Harmony level is ignored.
        var badHarmonyItem = context.CreateNew<Item>();
        badHarmonyItem.Definition = def;
        LegacyItemOptions.AddStored(
            context,
            badHarmonyItem,
            new LegacyDecodedItem { HarmonyByte = 0x25, SocketBytes = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF] });
        Assert.That(badHarmonyItem.ItemOptions, Is.Empty);

        // Socketed item: seed 0 (level 1, element 0, number 0), empty 0xFE, 0xFF ignored, bonus 1.
        def.MaximumSockets = 3;
        var socketItem = context.CreateNew<Item>();
        socketItem.Definition = def;
        LegacyItemOptions.AddStored(
            context,
            socketItem,
            new LegacyDecodedItem { HarmonyByte = 1, SocketBytes = [0, 0xFE, 0xFF, 0xFF, 0xFF] });

        Assert.Multiple(() =>
        {
            Assert.That(socketItem.SocketCount, Is.EqualTo(2));
            Assert.That(socketItem.ItemOptions.Single(o => o.ItemOption == socketOpt).Level, Is.EqualTo(1));
            Assert.That(socketItem.ItemOptions.Any(o => o.ItemOption == socketBonus), Is.True);
        });
    }

    private static IncreasableItemOption CreateOption(Persistence.IContext context, ItemOptionType type, int number)
    {
        var opt = context.CreateNew<IncreasableItemOption>();
        opt.OptionType = type;
        opt.Number = number;
        return opt;
    }
}
