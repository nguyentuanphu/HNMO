// <copyright file="ServerCoverage151To165Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.ServerImporter;
using HNMO.GameServer.RemoteView.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Security.Core;
using Moq;

/// <summary>Behavioral tests for server coverage audit rows 151-165 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage151To165Tests
{
    private static readonly MethodInfo AddSocketsMethod = typeof(LegacyItemOptions)
        .GetMethod("AddSockets", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo NameEmptyValuesMethod = typeof(S6EventsMonstersAndItemsUpdatePlugIn)
        .GetMethod("NameEmptyValues", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Row 151: <see cref="LegacyItemOptions"/> <c>AddSockets</c> ignores all-zero legacy bytes, counts empty sockets, and resolves seed options and levels.</summary>
    [Test]
    public void Row151_LegacyItemOptions_AddSockets_ResolvesSocketsAndIgnoresAllZero()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var def = context.CreateNew<ItemDefinition>();
        def.MaximumSockets = 3;

        var optSet = context.CreateNew<ItemOptionDefinition>();
        var seedOpt = context.CreateNew<IncreasableItemOption>();
        seedOpt.OptionType = ItemOptionTypes.SocketOption;
        seedOpt.SubOptionType = 1;
        seedOpt.Number = 2;
        optSet.PossibleOptions.Add(seedOpt);
        def.PossibleItemOptions.Add(optSet);

        var zeroItem = context.CreateNew<Item>();
        zeroItem.Definition = def;
        AddSocketsMethod.Invoke(null, [context, zeroItem, new List<IncreasableItemOption> { seedOpt }, new byte[] { 0, 0, 0, 0, 0 }]);
        Assert.That(zeroItem.SocketCount, Is.EqualTo(0));

        var socketItem = context.CreateNew<Item>();
        socketItem.Definition = def;
        // Byte 0xFE = EmptySocket (slot 0), Byte 62 = level 2 (62/50 + 1), offset index 1 (10) + number 2 = 12 (slot 1), 0xFF = NoSocket
        AddSocketsMethod.Invoke(null, [context, socketItem, new List<IncreasableItemOption> { seedOpt }, new byte[] { 0xFE, 62, 0xFF, 0xFF, 0xFF }]);

        Assert.That(socketItem.SocketCount, Is.EqualTo(2));
        var link = socketItem.ItemOptions.Single();
        Assert.That(link.Index, Is.EqualTo(1));
        Assert.That(link.Level, Is.EqualTo(2));
        Assert.That(link.ItemOption, Is.SameAs(seedOpt));
    }

    /// <summary>Row 153: <see cref="ShowCashShopPricesExtendedPlugIn.ShowPricesAsync"/> chunks large catalogs into 200-item messages and skips oversized lists.</summary>
    [Test]
    public async Task Row153_ShowCashShopPricesExtendedPlugIn_ShowPricesAsync_ChunksOverTwoHundredPrices()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var plugin = new ShowCashShopPricesExtendedPlugIn(player);

        var prices = Enumerable.Range(1, 205)
            .Select(i => new CashShopPrice(i, i * 10, i * 100, CashShopCoinType.WCoinC))
            .ToList();

        await plugin.ShowPricesAsync(7, prices);

        var bytes = output.ToArray();
        Assert.That(bytes.Length, Is.GreaterThan(0));
        // Packet 1 has 200 entries, Packet 2 has 5 entries -> two C2 packets
        var firstLen = (bytes[1] << 8) | bytes[2];
        Assert.That(bytes[0], Is.EqualTo(0xC2));
        Assert.That(bytes.Length, Is.GreaterThan(firstLen));
        Assert.That(bytes[firstLen], Is.EqualTo(0xC2));
    }

    /// <summary>Row 158: <see cref="S6EventsMonstersAndItemsUpdatePlugIn"/> <c>NameEmptyValues</c> matches defaults, keeps a single custom value, and resets ambiguous ones.</summary>
    [Test]
    public void Row158_S6EventsMonstersAndItemsUpdatePlugIn_NameEmptyValues_AssignsMissingStatsAndKeepsSingleCustomValue()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var gameConfig = context.CreateNew<GameConfiguration>();
        var hpAttr = context.CreateNew<AttributeDefinition>();
        hpAttr.Id = Stats.MaximumHealth.Id;
        hpAttr.Designation = "MaximumHealth";
        var dmgAttr = context.CreateNew<AttributeDefinition>();
        dmgAttr.Id = Stats.MinimumPhysBaseDmg.Id;
        dmgAttr.Designation = "MinimumPhysBaseDmg";
        gameConfig.Attributes.Add(hpAttr);
        gameConfig.Attributes.Add(dmgAttr);

        var monster = context.CreateNew<MonsterDefinition>();
        var a1 = context.CreateNew<MonsterAttribute>();
        a1.Value = 500f; // matches default HP
        var a2 = context.CreateNew<MonsterAttribute>();
        a2.Value = 999f; // custom damage, only 1 stat left -> kept!
        monster.Attributes.Add(a1);
        monster.Attributes.Add(a2);

        (AttributeDefinition Stat, float Value)[] stats = [(Stats.MaximumHealth, 500f), (Stats.MinimumPhysBaseDmg, 40f)];
        NameEmptyValuesMethod.Invoke(null, [monster, gameConfig, stats]);

        Assert.That(a1.AttributeDefinition, Is.SameAs(hpAttr));
        Assert.That(a1.Value, Is.EqualTo(500f));
        Assert.That(a2.AttributeDefinition, Is.SameAs(dmgAttr));
        Assert.That(a2.Value, Is.EqualTo(999f));
    }

    /// <summary>Row 159: <see cref="LicenceHeartbeatVerifier.BuildProofMessage"/> formats canonical domain lines, omits matching legacy machine, and encodes real-machine flag.</summary>
    [Test]
    public void Row159_LicenceHeartbeatVerifier_BuildProofMessage_FormatsCanonicalLines()
    {
        var msgSameLegacy = Encoding.UTF8.GetString(LicenceHeartbeatVerifier.BuildProofMessage(
            " lic-1 ",
            "MACH-A",
            "mach-a",
            " BOOT-1 ",
            " 2026-12-28T00:00:00Z ",
            hasRealMachineId: true));

        Assert.That(msgSameLegacy, Does.EndWith("lic-1\nmach-a\n\nboot-1\n2026-12-28T00:00:00Z\n1"));

        var msgDiffLegacy = Encoding.UTF8.GetString(LicenceHeartbeatVerifier.BuildProofMessage(
            "lic-1",
            "mach-a",
            " LEGACY-B ",
            "boot-1",
            "2026-12-28T00:00:00Z",
            hasRealMachineId: false));

        Assert.That(msgDiffLegacy, Does.EndWith("lic-1\nmach-a\nlegacy-b\nboot-1\n2026-12-28T00:00:00Z\n0"));
    }

    /// <summary>Row 163: <see cref="GmGiftCommandGate.RecordOutcomeAsync"/> skips blank/null logins and forwards trimmed outcomes to the configured authority.</summary>
    [Test]
    public async Task Row163_GmGiftCommandGate_RecordOutcomeAsync_ForwardsToAuthorityWhenLoginPresent()
    {
        var previous = GmGiftCommandGate.Authority;
        try
        {
            var authority = new Mock<IGmGiftAuthority>();
            authority.Setup(a => a.RecordOutcomeAsync(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<long>(),
                    It.IsAny<long>(),
                    It.IsAny<bool>(),
                    It.IsAny<string?>()))
                .Returns(ValueTask.CompletedTask);
            GmGiftCommandGate.Authority = authority.Object;

            var (gm, _) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
            await GmGiftCommandGate.RecordOutcomeAsync(gm, "/item", "Hero", "14 13", "  event  ", 1, 0, true);
            authority.VerifyNoOtherCalls();

            var provider = new InMemoryPersistenceContextProvider();
            using var context = provider.CreateNewContext();
            var account = context.CreateNew<Account>();
            account.LoginName = "gm_user";
            gm.Account = account;

            await GmGiftCommandGate.RecordOutcomeAsync(gm, "/item", "Hero", "14 13", "  event  ", 2, 50, false, "denied");
            authority.Verify(
                a => a.RecordOutcomeAsync("gm_user", "/item", "Hero", "14 13", "event", 2, 50, false, "denied"),
                Times.Once);
        }
        finally
        {
            GmGiftCommandGate.Authority = previous;
        }
    }
}
