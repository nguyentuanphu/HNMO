// <copyright file="PentagramTradeLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.SeasonRules;
using HNMO.GameLogic.Views.Trade;
using HNMO.Integrity;
using Moq;

/// <summary>
/// Verifies Season 9 Pentagram trade counter enforcement and <see cref="S6S9QuirksConfig.PentagramUnlimitedTrades"/>.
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
    /// <see cref="S6S9QuirksConfig.PentagramUnlimitedTrades"/> is OFF, and allows it when ON.
    /// </summary>
    [Test]
    public async Task PentagramTrade_EnforcesLimitWhenOff_AndAllowsUnlimitedWhenOnAsync()
    {
        var hubOn = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            false,
            false,
            [S6S9QuirksEvaluator.HubSwitchKey],
            [],
            [],
            0,
            string.Empty,
            string.Empty,
            string.Empty,
            DateTimeOffset.UtcNow);

        var hostOff = S6S9QuirksConfig.CreateDefault();
        var hostOn = new S6S9QuirksConfig { PentagramUnlimitedTrades = true };

        var playerA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var pentagramDef = new ItemDefinition
        {
            Group = 12,
            Number = 200,
            Name = "Muren's Book of Magic",
            Width = 1,
            Height = 1,
            Durability = 1,
            IsTradable = true,
        };
        var pentagram = new Item
        {
            Definition = pentagramDef,
            Durability = 1,
            PentagramElement = (byte)PentagramElement.Fire,
        };
        await playerA.Inventory!.AddItemAsync(12, pentagram).ConfigureAwait(false);

        // Switch OFF: trades 1..5 succeed and increment the counter; trade 6 is blocked.
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", hubOn, hostOff);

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

        // Switch ON: trade 6 succeeds and increments the counter.
        TradeButtonAction.PentagramRulesOverrideForTests = () => ("s9", hubOn, hostOn);

        var unlimitedResult = await ExecuteTradeAsync(currentOwner, currentReceiver, pentagram).ConfigureAwait(false);
        Assert.That(unlimitedResult, Is.EqualTo(TradeResult.Success));
        Assert.That(Pentagram.ReadTradeCount(pentagram), Is.EqualTo(S6S9QuirksEvaluator.StandardPentagramMaxTrades + 1));
    }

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
