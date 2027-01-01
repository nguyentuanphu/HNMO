// <copyright file="Batch70CoinExchangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.PlugIns.CoinExchange;

/// <summary>Tests Batch #70 Point 4: coin-only refusals, mixed exchange omission notice, and waiting-coin store-before-handout.</summary>
[TestFixture]
internal sealed class Batch70CoinExchangeTests
{
    /// <summary>Covers shop-off and bound-token refusals, mixed exchange omission, and waiting-coin store failure aborting handout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CoinExchangeEnforcesAllOrderingAndRefusalRulesAsync()
    {
        var handedOut = 0;

        var shopOffOnly = await CoinExchangeService.ExecuteAsync(
            new CoinExchangeRequest("r1", ShopEnabled: false, TokensBoundToCharacter: false, Coins: 50, Zen: 0, ItemCount: 0),
            _ => new ValueTask<bool>(true),
            _ => { handedOut++; return default; }).ConfigureAwait(false);

        var boundOnly = await CoinExchangeService.ExecuteAsync(
            new CoinExchangeRequest("r2", ShopEnabled: true, TokensBoundToCharacter: true, Coins: 50, Zen: 0, ItemCount: 0),
            _ => new ValueTask<bool>(true),
            _ => { handedOut++; return default; }).ConfigureAwait(false);

        var storeFailed = await CoinExchangeService.ExecuteAsync(
            new CoinExchangeRequest("r3", ShopEnabled: true, TokensBoundToCharacter: false, Coins: 50, Zen: 1000, ItemCount: 1),
            _ => new ValueTask<bool>(false),
            _ => { handedOut++; return default; }).ConfigureAwait(false);

        bool? mixedCoinsFlag = null;
        var mixedBound = await CoinExchangeService.ExecuteAsync(
            new CoinExchangeRequest("r4", ShopEnabled: true, TokensBoundToCharacter: true, Coins: 50, Zen: 1000, ItemCount: 1),
            _ => new ValueTask<bool>(true),
            grantCoins => { mixedCoinsFlag = grantCoins; handedOut++; return default; }).ConfigureAwait(false);

        var order = new List<string>();
        var happy = await CoinExchangeService.ExecuteAsync(
            new CoinExchangeRequest("r5", ShopEnabled: true, TokensBoundToCharacter: false, Coins: 50, Zen: 1000, ItemCount: 1),
            _ => { order.Add("store-waiting"); return new ValueTask<bool>(true); },
            _ => { order.Add("handout"); return default; }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That((shopOffOnly.Proceed, shopOffOnly.ErrorCode), Is.EqualTo((false, "shopDisabled")));
            Assert.That((boundOnly.Proceed, boundOnly.ErrorCode), Is.EqualTo((false, "boundTokens")));
            Assert.That((storeFailed.Proceed, storeFailed.ErrorCode), Is.EqualTo((false, "waitingCoinStoreFailed")));
            Assert.That((mixedBound.Proceed, mixedBound.CoinsSuppressed, mixedCoinsFlag), Is.EqualTo((true, true, false)));
            Assert.That(mixedBound.MessageEn, Is.Not.Empty);
            Assert.That(handedOut, Is.EqualTo(1));
            Assert.That((happy.Proceed, happy.WaitingCoinStored), Is.EqualTo((true, true)));
            Assert.That(order, Is.EqualTo(new[] { "store-waiting", "handout" }));
        });
    }
}
