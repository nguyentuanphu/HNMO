// <copyright file="PlayerRulesExtrasTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.Views;

/// <summary>
/// Tests for the functions which a host can switch on: experience for kills in a row, the warning about a very low
/// price, and the count of defeated players.
/// </summary>
[TestFixture]
public class PlayerRulesExtrasTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>Nothing of it changes a server whose host didn't switch it on.</summary>
    [Test]
    public void EverythingIsOffByDefault()
    {
        var rules = new PlayerRulesConfiguration();
        Assert.That(rules.KillStreakExperienceEnabled, Is.False);
        Assert.That(rules.LowStorePriceWarningEnabled, Is.False);
        Assert.That(rules.DefeatCountCommandEnabled, Is.False);
    }

    /// <summary>The bonus rises with the kills, and is told once per step.</summary>
    [Test]
    public void TheBonusRisesWithTheKills()
    {
        var streak = new KillStreak();
        var results = Enumerable.Range(1, 101).Select(i => streak.Add("A", Now.AddSeconds(i))).ToList();
        Assert.That(new[] { 9, 10, 24, 25, 49, 50, 99, 100, 101 }.Select(i => results[i - 1].BonusPercent), Is.EqualTo(new[] { 0, 5, 5, 10, 10, 15, 15, 25, 25 }));
        Assert.That(results.Where(r => r.IsNewTier).Select(r => r.Kills), Is.EqualTo(new[] { 10, 25, 50, 100 }));
    }

    /// <summary>A pause, a death and another character start the row again.</summary>
    [Test]
    public void TheRowEnds()
    {
        var streak = new KillStreak();
        Assert.That(streak.Add("A", Now).Kills, Is.EqualTo(1));
        Assert.That(streak.Add("A", Now + KillStreak.Window).Kills, Is.EqualTo(2));
        Assert.That(streak.Add("A", Now + (KillStreak.Window * 2) + TimeSpan.FromSeconds(1)).Kills, Is.EqualTo(1));
        Assert.That(streak.Add("B", Now + (KillStreak.Window * 2) + TimeSpan.FromSeconds(2)).Kills, Is.EqualTo(1));
        Assert.That(streak.Add("B", Now + (KillStreak.Window * 2) + TimeSpan.FromSeconds(3)).Kills, Is.EqualTo(2));
        streak.End();
        Assert.That(streak.Add("B", Now + (KillStreak.Window * 2) + TimeSpan.FromSeconds(4)).Kills, Is.EqualTo(1));
    }

    /// <summary>Only with the switch of the host the tenth kill gives more, and a death ends it.</summary>
    /// <param name="isOn">Whether the host switched it on.</param>
    [Test]
    public async Task TheTenthKillGivesMoreOnlyWhenSwitchedOnAsync([Values] bool isOn)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new PlayerRulesPlugIn { Configuration = new PlayerRulesConfiguration { KillStreakExperienceEnabled = isOn } };
        var monster = (Monster)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Monster));

        async Task<double> KillAsync(IAttackable killed)
        {
            var args = new ExperienceCalculationArgs(killed, false, 1000);
            await plugIn.CalculateExperienceAsync(player, args).ConfigureAwait(false);
            return args.Experience;
        }

        for (var i = 0; i < 9; i++)
        {
            Assert.That(await KillAsync(monster).ConfigureAwait(false), Is.EqualTo(1000));
        }

        Assert.That(await KillAsync(Mock.Of<IAttackable>()).ConfigureAwait(false), Is.EqualTo(1000), "Not a monster.");
        Assert.That(await KillAsync(monster).ConfigureAwait(false), Is.EqualTo(isOn ? 1050 : 1000).Within(0.001));
        await plugIn.AttackableGotKilledAsync(player, null).ConfigureAwait(false);
        Assert.That(await KillAsync(monster).ConfigureAwait(false), Is.EqualTo(1000));
    }

    /// <summary>Prices which are probably typing errors are found; usual ones are not.</summary>
    [Test]
    public void LowPricesAreFound()
    {
        var coin = Enum.GetValues<CashShopCoinType>()[0];
        var valuable = CreateItem(9);
        var plain = CreateItem(0);
        Assert.That(LowStorePrice.IsSuspicious(valuable, new ShopPrice(LowStorePrice.LowZen)), Is.True);
        Assert.That(LowStorePrice.IsSuspicious(valuable, new ShopPrice(2_000_000_000)), Is.False);
        Assert.That(LowStorePrice.IsSuspicious(valuable, new ShopPrice(1, null, coin)), Is.True);
        Assert.That(LowStorePrice.IsSuspicious(valuable, new ShopPrice(2, null, coin)), Is.False);
        Assert.That(LowStorePrice.IsSuspicious(valuable, new ShopPrice(1, new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13 })), Is.False, "One jewel is a usual price.");

        var merchantPays = (int)new ItemPriceCalculator().CalculateSellingPrice(plain);
        Assert.That(merchantPays, Is.GreaterThan(1));
        Assert.That(LowStorePrice.IsSuspicious(plain, new ShopPrice(merchantPays - 1)), Is.True);
        Assert.That(LowStorePrice.IsSuspicious(plain, new ShopPrice(merchantPays)), Is.False);
    }

    /// <summary>The row of defeated players ends with the own defeat; the total and the best row stay, also after a restart.</summary>
    [Test]
    public void TheBestRowOfDefeatedPlayersStays()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-defeats-");
        try
        {
            var file = Path.Combine(folder.FullName, "state.json");
            var store = new PlayerRankingStatsStore(file);
            store.RecordDefeatedPlayer("Hero", Now);
            store.RecordDefeatedPlayer("Hero", Now.AddMinutes(1));
            store.EndStreak("Hero");
            store.EndStreak("Nobody");
            store.RecordDefeatedPlayer("Hero", Now.AddMinutes(2));

            foreach (var stats in new[] { store.GetCharacter("Hero")!, new PlayerRankingStatsStore(file).GetCharacter("Hero")! })
            {
                Assert.That((stats.DefeatedPlayers, stats.CurrentStreak, stats.BestStreak), Is.EqualTo((3, 1, 2)));
            }

            Assert.That(store.GetCharacter("Nobody"), Is.Null);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>The command answers in both languages, and tells when the host didn't switch it on.</summary>
    /// <param name="isOn">Whether the host switched it on.</param>
    [Test]
    public async Task TheCommandShowsTheCountAsync([Values] bool isOn)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        player.GameContext.FeaturePlugIns.AddPlugIn(new PlayerRulesPlugIn { Configuration = new PlayerRulesConfiguration { DefeatCountCommandEnabled = isOn } }, true);
        var rankings = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration() };
        player.GameContext.FeaturePlugIns.AddPlugIn(rankings, true);
        rankings.GetStatsStore().ForgetCharacter("Hero");
        rankings.GetStatsStore().RecordDefeatedPlayer("Hero", Now, 7);

        string? shown = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<HNMO.Interfaces.MessageType>()))
            .Callback<string, HNMO.Interfaces.MessageType>((text, _) => shown = text)
            .Returns(ValueTask.CompletedTask);
        await new DefeatCountChatCommandPlugIn().HandleCommandAsync(player, "/pkcount").ConfigureAwait(false);
        rankings.GetStatsStore().ForgetCharacter("Hero");
        Assert.That(shown, isOn ? Does.Contain("7") : Does.Not.Contain("7"));
        Assert.That(shown, Is.Not.Empty);
    }

    private static Item CreateItem(byte level)
    {
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 3, DropLevel = 60, Width = 1, Height = 3, Durability = 50, Name = "Sword" };
        return new HNMO.Persistence.BasicModel.Item { Definition = definition, Level = level, Durability = 50 };
    }
}
