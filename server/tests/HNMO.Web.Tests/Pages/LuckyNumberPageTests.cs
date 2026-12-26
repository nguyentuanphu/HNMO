// <copyright file="LuckyNumberPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;

/// <summary>Tests for the page of the daily lucky number.</summary>
[TestFixture]
[NonParallelizable]
public sealed class LuckyNumberPageTests
{
    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<LuckyNumber>("#lucky-save");
        cut.Find("#lucky-max").Change("49");
        page.SaveAndCompare(cut, "#lucky-save", c => c.MaxNumber = 49);
    }

    /// <summary>Taking the item away keeps which item it was; the sentences follow the settings.</summary>
    [Test]
    public void ThePrizeAndTheTimeAreShownInWords()
    {
        using var page = CreatePage();
        var cut = page.Render<LuckyNumber>("#lucky-save");
        Assert.That(cut.Find("#lucky-lastdigit").TextContent, Does.Contain("3 × Jewel of Soul"));
        cut.Find("#lucky-time").Change("21:15");
        Assert.That(cut.Find("#lucky").TextContent, Does.Contain("21:15"));
        cut.FindAll("#lucky-lastdigit button").Single(b => b.TextContent.Contains("No item", StringComparison.Ordinal)).Click();
        Assert.That(cut.Find("#lucky-lastdigit").TextContent, Does.Not.Contain("Jewel of Soul"));
        page.SaveAndCompare(cut, "#lucky-save", c => (c.DrawTime, c.LastDigitJewelCount) = ("21:15", 0));
    }

    /// <summary>With the cash shop off the page offers no coins as a prize, says why, and keeps the amounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutCashShopThePrizesHaveNoCoinsAsync()
    {
        using var page = CreatePage();
        Assert.That(page.Render<LuckyNumber>("#lucky-save").FindAll("#lucky-exact .reward-fields select"), Has.Count.EqualTo(1));
        using (var setup = page.Persistence.CreateNewContext())
        {
            var shop = setup.CreateNew<PlugInConfiguration>();
            shop.TypeId = typeof(CashShopFeaturePlugIn).GUID;
            shop.IsActive = false;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var cut = page.Render<LuckyNumber>("#lucky-no-coins");
        Assert.That(cut.FindAll("#lucky-exact .reward-fields select"), Is.Empty);
        Assert.That(cut.Find("#lucky-exact").TextContent, Does.Not.Contain("200"));
        cut.Find("#lucky-max").Change("49");
        page.SaveAndCompare(cut, "#lucky-save", c => c.MaxNumber = 49);
    }

    /// <summary>
    /// "Draw now" after a day on which the server was off draws the missed round, too: the winners of both get their coins.
    /// </summary>
    [Test]
    public async Task DrawNowPaysTheWinnersOfAMissedRoundTooAsync()
    {
        using var page = CreatePage();
        page.ChangeElsewhere(c => (c.MinNumber, c.MaxNumber, c.ExactMatchCoins, c.ExactMatchCoinType) = (7, 7, 200, c.LastDigitCoinType));
        var accounts = new List<Guid>();
        using (var setup = page.Persistence.CreateNewContext())
        {
            foreach (var name in new[] { "missed", "today" })
            {
                var account = setup.CreateNew<Account>();
                account.LoginName = name;
                accounts.Add(account.GetId());
            }

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var zone = LuckyNumberEngine.ResolveTimeZone(page.Saved.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        LuckyNumberStore.Open(page.File).Mutate(data =>
        {
            data.Rounds.Add(Round(today.AddDays(-1), "missed"));
            data.Rounds.Add(Round(today, "today"));
            data.Rounds.Add(Round(today.AddDays(1), "tomorrow"));
            return (true, true);
        });

        var cut = page.Render<LuckyNumber>("#lucky-draw");
        cut.Find("#lucky-draw").Click();
        cut.WaitForState(() => page.Toasts.Invocations.Count >= 2, TimeSpan.FromSeconds(10));

        using var check = page.Persistence.CreateNewContext();
        var coins = (await check.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).Select(grant => (grant.AccountId, grant.Amount));
        Assert.That(coins, Is.EquivalentTo(accounts.Select(id => (id, 200))));
        Assert.That(LuckyNumberStore.Open(page.File).Read(data => data.Rounds.Single(r => r.DateKey == Key(today.AddDays(1))).DrawnNumber), Is.Null);

        static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        static LuckyNumberRound Round(DateOnly day, string name) => new() { DateKey = Key(day), Picks = [new LuckyNumberPickEntry { LoginName = name, CharacterName = name, Number = 7 }] };
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, LuckyNumberPlugIn, LuckyNumberConfiguration> CreatePage() =>
        new(file => new LuckyNumberConfiguration
        {
            FileName = file,
            TimeZoneId = "Asia/Ho_Chi_Minh",
            DrawTime = "19:30",
            ExactMatchJewelGroup = 15,
            ExactMatchJewelNumber = 499,
            ExactMatchJewelCount = 50,
            LastDigitJewelGroup = 14,
            LastDigitJewelNumber = 14,
            LastDigitJewelCount = 3,
        });
}
