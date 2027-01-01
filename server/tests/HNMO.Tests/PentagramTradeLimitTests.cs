// <copyright file="PentagramTradeLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.SeasonRules;
using HNMO.GameLogic.Views.Trade;
using HNMO.Integrity;
using HNMO.Persistence;
using HNMO.Security.Core;
using Moq;

/// <summary>
/// Verifies Season 9 Pentagram trade counter enforcement, default-unlimited compatibility, and rollback on failed trades.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PentagramTradeLimitTests
{
    [TearDown]
    public void TearDown()
    {
        TradeButtonAction.PentagramRulesOverrideForTests = null;
    }

    /// <summary>
    /// Verifies that each completed trade increments the pentagram's trade count, blocks the 6th trade when
    /// explicitly configured OFF, and allows unlimited trades by default (even when legacy saved config says false).
    /// </summary>
    [Test]
    public async Task PentagramTrade_EnforcesLimitWhenConfiguredOff_AndDefaultsToUnlimitedAsync()
    {
        var hubOn = MakeHubPolicy();
        var hostLimitOn = new S6S9QuirksConfig { PentagramUnlimitedTrades = false, PentagramTradeLimitConfigured = true };
        var legacyFalse = new S6S9QuirksConfig { PentagramUnlimitedTrades = false, PentagramTradeLimitConfigured = false };
        var hostUnlimited = new S6S9QuirksConfig { PentagramUnlimitedTrades = true, PentagramTradeLimitConfigured = true };

        var playerA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pentagram = CreatePentagram();
        await playerA.Inventory!.AddItemAsync(12, pentagram).ConfigureAwait(false);

        // Host explicitly sets limit: trades 1..5 succeed; trade 6 is blocked.
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", hubOn, hostLimitOn);

        var currentOwner = playerA;
        var currentReceiver = playerB;
        for (var i = 1; i <= S6S9QuirksEvaluator.StandardPentagramMaxTrades; i++)
        {
            var result = await ExecuteTradeAsync(currentOwner, currentReceiver, pentagram).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(TradeResult.Success), $"Trade #{i} should succeed.");
            Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(i));
            (currentOwner, currentReceiver) = (currentReceiver, currentOwner);
        }

        // Errtel slot writes must preserve the trade counter.
        Pentagram.WriteSlots(pentagram, new ErrtelInfo?[Pentagram.SlotCount]);
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades));

        var blockedResult = await ExecuteTradeAsync(currentOwner, currentReceiver, pentagram).ConfigureAwait(false);
        Assert.That(blockedResult, Is.EqualTo(TradeResult.Cancelled));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades));

        // Legacy unconfigured false keeps unlimited trades by default.
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", hubOn, legacyFalse);
        var legacyResult = await ExecuteTradeAsync(currentOwner, currentReceiver, pentagram).ConfigureAwait(false);
        Assert.That(legacyResult, Is.EqualTo(TradeResult.Success));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades + 1));
        (currentOwner, currentReceiver) = (currentReceiver, currentOwner);

        // Explicit unlimited ON also allows beyond limit.
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", hubOn, hostUnlimited);
        var unlimitedResult = await ExecuteTradeAsync(currentOwner, currentReceiver, pentagram).ConfigureAwait(false);
        Assert.That(unlimitedResult, Is.EqualTo(TradeResult.Success));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades + 2));
    }

    /// <summary>
    /// Verifies that when a trade fails due to full inventory or failed persistence write,
    /// the pentagram's trade counter remains unchanged in memory.
    /// </summary>
    [Test]
    public async Task PentagramTrade_FailedByFullInventoryOrFailedWrite_LeavesCounterUnchangedInMemoryAsync()
    {
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", MakeHubPolicy(), S6S9QuirksConfig.CreateDefault());

        // 1. Full inventory failure
        var sender = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var fullReceiver = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pentagram = CreatePentagram();
        Pentagram.WriteTradeCount(pentagram, 2);
        await sender.Inventory!.AddItemAsync(12, pentagram).ConfigureAwait(false);

        // Fill every bag slot of fullReceiver (slots 12..75).
        var fillerDef = new ItemDefinition { Group = 14, Number = 0, Name = "Apple", Width = 1, Height = 1, Durability = 1 };
        for (byte slot = 12; slot < 76; slot++)
        {
            await fullReceiver.Inventory!.AddItemAsync(slot, new Item { Definition = fillerDef, Durability = 1 }).ConfigureAwait(false);
        }

        var fullResult = await ExecuteTradeAsync(sender, fullReceiver, pentagram).ConfigureAwait(false);
        Assert.That(fullResult, Is.EqualTo(TradeResult.FailedByFullInventory));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(2));

        // 2. Failed SaveChangesAsync write failure
        var realPersistence = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        var failingContext = new Mock<IContext>();
        failingContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var failingProvider = new Mock<IPersistenceContextProvider>();
        failingProvider.Setup(p => p.CreateNewContext()).Returns(() => realPersistence.CreateNewContext());
        failingProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns((HNMO.DataModel.Configuration.GameConfiguration gc) => realPersistence.CreateNewPlayerContext(gc));
        failingProvider.Setup(p => p.CreateNewTradeContext()).Returns(failingContext.Object);

        var failGameConfig = PlayerTestHelper.CreateGameConfiguration();
        var failMapInit = new HNMO.GameLogic.MapInitializer(failGameConfig, new Microsoft.Extensions.Logging.Abstractions.NullLogger<HNMO.GameLogic.MapInitializer>(), HNMO.GameLogic.NullDropGenerator.Instance, null);
        var failGameContext = new GameContext(
            failGameConfig,
            failingProvider.Object,
            failMapInit,
            new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory(),
            new HNMO.PlugIns.PlugInManager(null, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory(), null, null),
            HNMO.GameLogic.NullDropGenerator.Instance,
            new HNMO.GameLogic.ConfigurationChangeMediator());
        failMapInit.PlugInManager = failGameContext.PlugInManager;
        failMapInit.PathFinderPool = failGameContext.PathFinderPool;

        var writerFailSender = await PlayerTestHelper.CreatePlayerAsync(failGameContext).ConfigureAwait(false);
        var writerFailReceiver = await PlayerTestHelper.CreatePlayerAsync(failGameContext).ConfigureAwait(false);
        var pentagram2 = CreatePentagram();
        Pentagram.WriteTradeCount(pentagram2, 3);
        await writerFailSender.Inventory!.AddItemAsync(12, pentagram2).ConfigureAwait(false);

        var writeFailResult = await ExecuteTradeAsync(writerFailSender, writerFailReceiver, pentagram2).ConfigureAwait(false);
        Assert.That(writeFailResult, Is.EqualTo(TradeResult.Cancelled));
        Assert.That(Pentagram.ReadTradeCount(pentagram2), Is.EqualTo(3));
    }

    /// <summary>
    /// Verifies that outside Season 9 the pentagram trade limit neither blocks the 6th trade
    /// nor increments the counter, and that IncrementTradeCount caps at MaxStoredTradeCount.
    /// </summary>
    [Test]
    public async Task PentagramTrade_NonSeasonNineDoesNotCountOrBlock_AndCounterIsCappedAsync()
    {
        var hubOn = MakeHubPolicy();
        var hostLimitOn = new S6S9QuirksConfig { PentagramUnlimitedTrades = false, PentagramTradeLimitConfigured = true };
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s6", hubOn, hostLimitOn);

        var playerA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var pentagram = CreatePentagram();
        Pentagram.WriteTradeCount(pentagram, S6S9QuirksEvaluator.StandardPentagramMaxTrades);
        await playerA.Inventory!.AddItemAsync(12, pentagram).ConfigureAwait(false);

        var s6Result = await ExecuteTradeAsync(playerA, playerB, pentagram).ConfigureAwait(false);
        Assert.That(s6Result, Is.EqualTo(TradeResult.Success));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades));
        Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s6", hubOn, hostLimitOn, 99), Is.True);

        // Counter cap prevents overflow.
        Pentagram.WriteTradeCount(pentagram, Pentagram.MaxStoredTradeCount);
        Assert.That(Pentagram.IncrementTradeCount(pentagram), Is.EqualTo(Pentagram.MaxStoredTradeCount));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(Pentagram.MaxStoredTradeCount));
    }

    private static EffectiveFeaturePolicyState MakeHubPolicy() => new(
        FeaturePolicyStatus.Valid,
        IsVerified: true,
        EnforceFeatureGates: true,
        GlobalDisable: Array.Empty<string>(),
        EnabledFeatures: [S6S9QuirksEvaluator.HubSwitchKey],
        DisabledFeatures: Array.Empty<string>(),
        Revision: 1,
        IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
        ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
        Message: "ok");

    private static Item CreatePentagram() => new()
    {
        Definition = new ItemDefinition
        {
            Group = 12,
            Number = 200,
            Name = "Muren's Book of Magic",
            Width = 1,
            Height = 1,
            Durability = 1,
            IsTradable = true,
        },
        Durability = 1,
        PentagramElement = (byte)PentagramElement.Fire,
    };

    private static async Task<TradeResult> ExecuteTradeAsync(Player sender, Player receiver, Item item)
    {
        await new TradeRequestAction().RequestTradeAsync(sender, receiver).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(receiver, true).ConfigureAwait(false);

        await sender.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await sender.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(sender, TradeButtonState.Checked).ConfigureAwait(false);
        await button.TradeButtonChangedAsync(receiver, TradeButtonState.Checked).ConfigureAwait(false);

        var succeeded = Mock.Get(sender.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Invocations
            .LastOrDefault(inv => inv.Method.Name == nameof(ITradeFinishedPlugIn.TradeFinishedAsync))
            ?.Arguments[0];
        return succeeded is TradeResult res ? res : TradeResult.Cancelled;
    }
}
