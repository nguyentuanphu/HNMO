// <copyright file="SharedCoinsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>The coins which the realms share.</summary>
[TestFixture]
[NonParallelizable]
internal class SharedCoinsTests : CashShopTestBase
{
    /// <summary>Season 6 has no store again.</summary>
    [TearDown]
    public void ForgetStore() => SharedAccountStore.Current = null;

    /// <summary>A purchase counts only if the shared coins count, too. If nobody knows it, the player leaves.</summary>
    /// <param name="result">What becomes of the save.</param>
    /// <param name="log">What the player sees.</param>
    /// <param name="coins">The coins afterwards.</param>
    /// <returns>The task.</returns>
    [TestCase(true, "buy Success", 777)]
    [TestCase(false, "buy SaveFailed", 1000)]
    [TestCase(null, null, 900)]
    public async Task PurchaseAsync(bool? result, string? log, int coins)
    {
        var shared = new Shared();
        this.World.SharedCoins = shared;
        this.Package(1, Product(10, this.Thing()));
        await this.OpenAsync().ConfigureAwait(false);
        shared.Result = result;
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().FirstOrDefault(x => x.StartsWith("buy", StringComparison.Ordinal)), Is.EqualTo(log));
        Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(coins));
        Assert.That(this.Player.SavesDisabled, Is.EqualTo(result is null));
        Assert.That(shared.Log, Is.EqualTo(new[] { "grants", "save 900" }));
        shared.Result = true;
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Granted coins of the shared account are there before the points are shown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GrantsAsync()
    {
        this.World.SharedCoins = new Shared { Granted = 25 };
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "coins 1025 1000 1000" }));
    }

    /// <summary>With a shared store nothing is saved without it. Without one, and for accounts which share nothing, the realm saves alone.</summary>
    /// <param name="hasStore">Whether there is a store.</param>
    /// <param name="canPrepare">Whether it can prepare changes.</param>
    /// <param name="account">The kind of the account.</param>
    /// <param name="isSaved">Whether it's saved.</param>
    /// <returns>The task.</returns>
    [TestCase(false, false, "normal", true)]
    [TestCase(true, false, "normal", false)]
    [TestCase(true, true, "normal", false)]
    [TestCase(true, true, "bot", true)]
    [TestCase(true, true, "template", true)]
    [TestCase(true, false, "nameless", true)]
    [TestCase(true, false, "short", false)]
    public async Task StoreAsync(bool hasStore, bool canPrepare, string account, bool isSaved)
    {
        var stored = this.Player.Account!;
        (stored.IsBot, stored.IsTemplate, stored.LoginName) = (account == "bot", account == "template", account switch { "nameless" => string.Empty, "short" => "x", _ => "login" });
        SharedAccountStore.Current = !hasStore ? null : canPrepare ? DispatchProxy.Create<ICoordinatedSharedCoinStore, NoStore>() : DispatchProxy.Create<ISharedAccountStore, NoStore>();
        var saves = 0;
        var result = await SharedCoins.Instance.SaveAsync(this.Player, () =>
        {
            saves++;
            return new(true);
        }).ConfigureAwait(false);
        Assert.That((result, saves), Is.EqualTo(((bool?)isSaved, isSaved ? 1 : 0)));
        await SharedCoins.Instance.ApplyGrantsAsync(this.Player).ConfigureAwait(false);
        Assert.That(await this.Player.SaveProgressAsync().ConfigureAwait(false), Is.EqualTo(isSaved));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>The balances of an account, and their difference.</summary>
    [Test]
    public void Balances()
    {
        var account = new Model.Account { WCoinC = 5, WCoinP = 6, GoblinPoints = 7 };
        var before = CoinBalances.Of(account);
        new CoinBalances(1, 20, 7).ApplyTo(account);
        var change = CoinBalances.Of(account) - before;
        Assert.That(change, Is.EqualTo(new CoinBalances(-4, 14, 0)));
        Assert.That((change.IsZero, (before - before).IsZero), Is.EqualTo((false, true)));
    }

    private sealed class Shared : ISharedCoins
    {
        public bool? Result { get; set; } = true;

        public int Granted { get; init; }

        public List<string> Log { get; } = [];

        public async ValueTask<bool?> SaveAsync(Player player, Func<ValueTask<bool>> save)
        {
            this.Log.Add($"save {player.Account!.WCoinC}");
            if (this.Result is true)
            {
                Assert.That(await save().ConfigureAwait(false), Is.True);
                player.Account.WCoinC = 777;
            }

            return this.Result;
        }

        public ValueTask ApplyGrantsAsync(Player player)
        {
            this.Log.Add("grants");
            player.Account!.WCoinC += this.Granted;
            return default;
        }
    }

    /// <summary>A store which nobody may ask in these tests.</summary>
    private class NoStore : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new InvalidOperationException(targetMethod?.Name);
    }
}
