// <copyright file="ServerCoverageRow65Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ServerImporter;
using HNMO.Persistence.InMemory;

/// <summary>
/// Unit tests for <see cref="LegacyItemOptions.AddStored"/> covering ancient sets, level 380 guardian options,
/// socket options + socket bonus, and Jewel of Harmony options.
/// </summary>
[TestFixture]
internal sealed class ServerCoverageRow65Tests
{
    [Test]
    public void AddStored_AddsGuardianOptionAndAncientSetBonus()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var def = context.CreateNew<ItemDefinition>();
        def.MaximumSockets = 0;

        var guardianOpt = context.CreateNew<IncreasableItemOption>();
        guardianOpt.OptionType = ItemOptionTypes.GuardianOption;
        guardianOpt.Number = 1;

        var optDef = context.CreateNew<ItemOptionDefinition>();
        optDef.PossibleOptions.Add(guardianOpt);
        def.PossibleItemOptions.Add(optDef);

        var bonusOpt = context.CreateNew<IncreasableItemOption>();
        bonusOpt.OptionType = ItemOptionTypes.Option;
        bonusOpt.Number = 2;

        var setItem = context.CreateNew<ItemOfItemSet>();
        setItem.ItemDefinition = def;
        setItem.AncientSetDiscriminator = 1;
        setItem.BonusOption = bonusOpt;

        var setGroup = context.CreateNew<ItemSetGroup>();
        setGroup.Items.Add(setItem);
        def.PossibleItemSetGroups.Add(setGroup);

        var item = context.CreateNew<Item>();
        item.Definition = def;

        LegacyItemOptions.AddStored(context, item, new LegacyDecodedItem
        {
            AncientFlags = 0b0101, // discriminator=1, bonusLevel=1
            HasGuardianOption = true,
            HarmonyByte = 0,
        });

        Assert.That(item.ItemSetGroups, Contains.Item(setItem));
        Assert.That(item.ItemOptions.Any(l => l.ItemOption == guardianOpt), Is.True);
        Assert.That(item.ItemOptions.Any(l => l.ItemOption == bonusOpt && l.Level == 1), Is.True);
    }

    [Test]
    public void AddStored_SocketItem_IgnoresAllZeroBytes_AndAddsSocketAndBonusWhenPresent()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var def = context.CreateNew<ItemDefinition>();
        def.MaximumSockets = 3;

        var socketOpt = context.CreateNew<IncreasableItemOption>();
        socketOpt.OptionType = ItemOptionTypes.SocketOption;
        socketOpt.SubOptionType = 0; // Fire
        socketOpt.Number = 0;

        var bonusOpt = context.CreateNew<IncreasableItemOption>();
        bonusOpt.OptionType = ItemOptionTypes.SocketBonusOption;
        bonusOpt.Number = 1;

        var optDef = context.CreateNew<ItemOptionDefinition>();
        optDef.PossibleOptions.Add(socketOpt);
        optDef.PossibleOptions.Add(bonusOpt);
        def.PossibleItemOptions.Add(optDef);

        // All-zero socket bytes: ignored, no socket count, no bonus option
        var zeroItem = context.CreateNew<Item>();
        zeroItem.Definition = def;
        LegacyItemOptions.AddStored(context, zeroItem, new LegacyDecodedItem
        {
            HarmonyByte = 1,
            SocketBytes = [0, 0, 0, 0, 0],
        });
        Assert.That(zeroItem.SocketCount, Is.Zero);
        Assert.That(zeroItem.ItemOptions, Is.Empty);

        // Populated socket (0xFE = empty, 50 = level 2 Fire#0, 0xFF = none) + valid bonus byte
        var socketed = context.CreateNew<Item>();
        socketed.Definition = def;
        LegacyItemOptions.AddStored(context, socketed, new LegacyDecodedItem
        {
            HarmonyByte = 1,
            SocketBytes = [0xFE, 50, 0xFF, 0xFF, 0xFF],
        });
        Assert.That(socketed.SocketCount, Is.EqualTo(2));
        Assert.That(socketed.ItemOptions.Any(l => l.ItemOption == socketOpt && l.Level == 2 && l.Index == 1), Is.True);
        Assert.That(socketed.ItemOptions.Any(l => l.ItemOption == bonusOpt), Is.True);

        // Ignored HarmonyByte values (0, 0x0F, 0xFF) add no SocketBonusOption
        foreach (byte ignored in new byte[] { 0, 0x0F, 0xFF })
        {
            var noBonus = context.CreateNew<Item>();
            noBonus.Definition = def;
            LegacyItemOptions.AddStored(context, noBonus, new LegacyDecodedItem
            {
                HarmonyByte = ignored,
                SocketBytes = [0xFE, 0xFF, 0xFF, 0xFF, 0xFF],
            });
            Assert.That(noBonus.SocketCount, Is.EqualTo(1));
            Assert.That(noBonus.ItemOptions.Any(l => l.ItemOption == bonusOpt), Is.False);
        }
    }

    [Test]
    public void AddStored_NonSocketItem_AddsMatchingHarmonyOptionOnlyWhenLevelExists()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var def = context.CreateNew<ItemDefinition>();
        def.MaximumSockets = 0;

        var harmonyOpt = context.CreateNew<IncreasableItemOption>();
        harmonyOpt.OptionType = ItemOptionTypes.HarmonyOption;
        harmonyOpt.Number = 2;
        var levelOpt = context.CreateNew<ItemOptionOfLevel>();
        levelOpt.Level = 3;
        harmonyOpt.LevelDependentOptions.Add(levelOpt);

        var optDef = context.CreateNew<ItemOptionDefinition>();
        optDef.PossibleOptions.Add(harmonyOpt);
        def.PossibleItemOptions.Add(optDef);

        // Valid harmony byte (number=2, level=3 -> 0x23)
        var valid = context.CreateNew<Item>();
        valid.Definition = def;
        LegacyItemOptions.AddStored(context, valid, new LegacyDecodedItem { HarmonyByte = 0x23 });
        Assert.That(valid.ItemOptions.Any(l => l.ItemOption == harmonyOpt && l.Level == 3), Is.True);

        // Unknown level (number=2, level=9 -> 0x29)
        var unknownLevel = context.CreateNew<Item>();
        unknownLevel.Definition = def;
        LegacyItemOptions.AddStored(context, unknownLevel, new LegacyDecodedItem { HarmonyByte = 0x29 });
        Assert.That(unknownLevel.ItemOptions, Is.Empty);

        // Ignored values (0, 0xFF)
        foreach (byte ignored in new byte[] { 0, 0xFF })
        {
            var none = context.CreateNew<Item>();
            none.Definition = def;
            LegacyItemOptions.AddStored(context, none, new LegacyDecodedItem { HarmonyByte = ignored });
            Assert.That(none.ItemOptions, Is.Empty);
        }
    }
}
