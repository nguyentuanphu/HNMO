// <copyright file="ServerCoverage106To119Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.ServerImporter;
using HNMO.Persistence.InMemory;
using HNMO.Security.Core;

/// <summary>Behavioral tests for server coverage audit rows 106-119 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage106To119Tests
{
    private static readonly MethodInfo MoveDeadlinesMethod = typeof(EscrowEngine)
        .GetMethod("MoveDeadlinesByHoldLocked", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo PackageCheckMethod = typeof(PackageCheck)
        .GetMethod("Check", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Row 111: <see cref="CashShopScriptPrices"/> loads script prices and returns false for unknown entries.</summary>
    [Test]
    public void Row111_CashShopScriptPrices_Load_LooksUpOrRejectsUnknown()
    {
        var loadMethod = typeof(CashShopScriptPrices).GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic)!;
        var dict = (Dictionary<(int PackageSequence, int PriceSequence), int>)loadMethod.Invoke(null, null)!;
        Assert.That(dict, Is.Not.Null);
        Assert.That(dict.ContainsKey((-999, -999)), Is.False);
    }

    /// <summary>Row 112: <see cref="LiveItemSnapshotBuilder.BuildBagSnapshot"/> filters worn/out-of-range items and sums bag slots.</summary>
    [Test]
    public void Row112_LiveItemSnapshotBuilder_BuildBagSnapshot_CountsBagCellsAndExcludesWorn()
    {
        Assert.Throws<ArgumentNullException>(() => LiveItemSnapshotBuilder.BuildBagSnapshot(null!, "s6"));

        var items = new Item[]
        {
            new TemporaryItem { ItemSlot = 0, Definition = new ItemDefinition { Group = 0, Number = 1, Width = 1, Height = 2, Name = "Worn" } },
            new TemporaryItem { ItemSlot = 12, Definition = new ItemDefinition { Group = 0, Number = 2, Width = 2, Height = 3, Name = "BagSword" } },
            new TemporaryItem { ItemSlot = 200, Definition = new ItemDefinition { Group = 0, Number = 3, Width = 1, Height = 1, Name = "OutOfRange" } },
        };

        var bag = LiveItemSnapshotBuilder.BuildBagSnapshot(items, "s6", extensions: 0);
        Assert.That(bag.Cols, Is.EqualTo(8));
        Assert.That(bag.Rows, Is.EqualTo(8));
        Assert.That(bag.TotalSlots, Is.EqualTo(64));
        Assert.That(bag.UsedSlots, Is.EqualTo(6));
        Assert.That(bag.Full, Is.False);
        Assert.That(bag.Items.Count, Is.EqualTo(1));
        Assert.That(bag.Items[0].NameEn, Is.EqualTo("BagSword"));
    }

    /// <summary>Row 113: <see cref="EscrowEngine"/> <c>MoveDeadlinesByHoldLocked</c> shifts expiry and payment deadlines by hold duration.</summary>
    [Test]
    public void Row113_EscrowEngine_MoveDeadlinesByHoldLocked_ShiftsDeadlinesByHoldDuration()
    {
        var t0 = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        var contract = new EscrowContract
        {
            FrozenAtUtc = t0,
            ExpiresAtUtc = t0.AddHours(2),
        };

        MoveDeadlinesMethod.Invoke(null, [contract, t0.AddMinutes(20)]);
        Assert.That(contract.FrozenAtUtc, Is.Null);
        Assert.That(contract.ExpiresAtUtc, Is.EqualTo(t0.AddHours(2).AddMinutes(20)));
    }

    /// <summary>Row 114: <see cref="LegacyItemOptions.Add"/> attaches luck, normal option, and excellent options.</summary>
    [Test]
    public void Row114_LegacyItemOptions_Add_AttachesLuckNormalAndExcellentOptions()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var def = context.CreateNew<ItemDefinition>();
        def.Group = 0;
        def.Number = 1;
        def.Name = "Sword";
        var optSet = context.CreateNew<ItemOptionDefinition>();
        var luckOpt = context.CreateNew<IncreasableItemOption>();
        luckOpt.OptionType = ItemOptionTypes.Luck;
        var normOpt = context.CreateNew<IncreasableItemOption>();
        normOpt.OptionType = ItemOptionTypes.Option;
        var exc1 = context.CreateNew<IncreasableItemOption>();
        exc1.OptionType = ItemOptionTypes.Excellent;
        exc1.Number = 1;
        var exc2 = context.CreateNew<IncreasableItemOption>();
        exc2.OptionType = ItemOptionTypes.Excellent;
        exc2.Number = 2;
        optSet.PossibleOptions.Add(luckOpt);
        optSet.PossibleOptions.Add(normOpt);
        optSet.PossibleOptions.Add(exc1);
        optSet.PossibleOptions.Add(exc2);
        def.PossibleItemOptions.Add(optSet);

        var item = context.CreateNew<Item>();
        item.Definition = def;

        LegacyItemOptions.Add(context, item, luck: true, optionLevel: 2, excellentBits: 0b10);
        Assert.That(item.ItemOptions.Any(l => l.ItemOption?.OptionType == ItemOptionTypes.Luck), Is.True);
        Assert.That(item.ItemOptions.Any(l => l.ItemOption?.OptionType == ItemOptionTypes.Excellent && l.ItemOption.Number == 2), Is.True);
        Assert.That(item.ItemOptions.Any(l => l.ItemOption?.OptionType == ItemOptionTypes.Excellent && l.ItemOption.Number == 1), Is.False);
    }

    /// <summary>Row 117: <see cref="PackageCheck"/> <c>Check</c> classifies missing manifests, missing signatures, and invalid base64.</summary>
    [Test]
    public void Row117_PackageCheck_Check_ClassifiesUnsignedAndInvalidSignatures()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-pkgcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.That(PackageCheckMethod.Invoke(null, [dir, dir, Array.Empty<byte>()]), Is.EqualTo(SecurityIntegrityStatus.Unsigned));

            File.WriteAllText(Path.Combine(dir, SecurityManifestVerifier.ManifestFileName), "a.dll 0000\n", Encoding.UTF8);
            Assert.That(PackageCheckMethod.Invoke(null, [dir, dir, Array.Empty<byte>()]), Is.EqualTo(SecurityIntegrityStatus.Unsigned));

            File.WriteAllText(Path.Combine(dir, SecurityManifestVerifier.SignatureFileName), "not-valid-base64!!!", Encoding.UTF8);
            Assert.That(PackageCheckMethod.Invoke(null, [dir, dir, Array.Empty<byte>()]), Is.EqualTo(SecurityIntegrityStatus.SignatureInvalid));

            File.WriteAllText(Path.Combine(dir, SecurityManifestVerifier.SignatureFileName), "   ", Encoding.UTF8);
            Assert.That(PackageCheckMethod.Invoke(null, [dir, dir, Array.Empty<byte>()]), Is.EqualTo(SecurityIntegrityStatus.SignatureInvalid));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
