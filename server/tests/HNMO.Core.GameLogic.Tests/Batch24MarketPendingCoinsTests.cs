// <copyright file="Batch24MarketPendingCoinsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Verifies MarketPlugIn.SendStateAsync always emits a non-null pendingCoins object.</summary>
[TestFixture]
internal sealed class Batch24MarketPendingCoinsTests
{
    /// <summary>pendingCoins is emitted as a non-null zeroed balance when empty and reflects queued balances when present.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SendStateAlwaysIncludesPendingCoinsObjectAsync()
    {
        var world = new PlayerWorld();
        var store = new MemoryStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { FileName = "b24-market.json" },
            StateStore = store,
        };
        var (player, innerViews) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var capturing = new MarketViewCapture(innerViews);
        try
        {
            player.Account!.LoginName = "buyer_b24";

            await using var capturedPlayer = new Player(world, capturing);
            capturedPlayer.Account = player.Account;
            await market.SendStateAsync(capturedPlayer).ConfigureAwait(false);

            using (var docEmpty = JsonDocument.Parse(capturing.LastJson))
            {
                var coins = docEmpty.RootElement.GetProperty("pendingCoins");
                Assert.That(coins.ValueKind, Is.EqualTo(JsonValueKind.Object));
                Assert.That(coins.GetProperty("wCoinC").GetInt64(), Is.Zero);
                Assert.That(coins.GetProperty("wCoinP").GetInt64(), Is.Zero);
                Assert.That(coins.GetProperty("goblinPoints").GetInt64(), Is.Zero);
            }

            store.Update<MarketPlugIn.MarketState>("b24-market.json", MarketPlugIn.SectionKey, existing =>
            {
                var state = existing ?? new MarketPlugIn.MarketState();
                state.PendingCoinsByAccount["buyer_b24"] = new MarketPlugIn.PendingCoinBalance { WCoinC = 120, WCoinP = 30, GoblinPoints = 45 };
                return state;
            });

            await market.SendStateAsync(capturedPlayer).ConfigureAwait(false);
            using (var docFilled = JsonDocument.Parse(capturing.LastJson))
            {
                var coins = docFilled.RootElement.GetProperty("pendingCoins");
                Assert.That(coins.GetProperty("wCoinC").GetInt64(), Is.EqualTo(120));
                Assert.That(coins.GetProperty("wCoinP").GetInt64(), Is.EqualTo(30));
                Assert.That(coins.GetProperty("goblinPoints").GetInt64(), Is.EqualTo(45));
            }
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class MarketViewCapture(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoMarketViewPlugIn
    {
        public string LastJson { get; private set; } = string.Empty;

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowMarketAsync(string json, bool requested)
        {
            this.LastJson = json;
            return default;
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var next = mutator(this.Read<T>(fileName, sectionKey));
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
