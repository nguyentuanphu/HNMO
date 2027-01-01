// <copyright file="SettingsPagesKeepOtherChangesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using System.Text.Json;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Every settings page writes only what was changed on it: a value and the switch which were changed elsewhere after the page
/// was opened stay, when somebody presses its save button.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SettingsPagesKeepOtherChangesTests
{
    /// <summary>The page of <see cref="AntiCheatPlugIn"/>.</summary>
    [Test]
    public void AntiCheat() => Check<HNMO.Web.AdminPanel.Pages.AntiCheat, IFeaturePlugIn, AntiCheatPlugIn, AntiCheatConfiguration>(file => new() { FileName = file }, "#anti-cheat-save", c => c.MaxConnectionsPerIp = 9, c => c.MaxConnectionsPerIp);

    /// <summary>The page of <see cref="SeasonPlanPlugIn"/>.</summary>
    [Test]
    public void SeasonPlan() => Check<HNMO.Web.AdminPanel.Pages.SeasonPlan, IPeriodicTaskPlugIn, SeasonPlanPlugIn, SeasonPlanConfiguration>(file => new() { FileName = file }, "#sp-save", c => c.AnnounceInGame = false, c => c.AnnounceInGame);

    /// <summary>The page of <see cref="MarriagePlugIn"/>.</summary>
    [Test]
    public void Marriage() => Check<HNMO.Web.AdminPanel.Pages.Marriage, IPeriodicTaskPlugIn, MarriagePlugIn, MarriageConfiguration>(file => new() { FileName = file }, "#marriage-save", c => c.CeremonyZenCost = 7, c => c.CeremonyZenCost);

    /// <summary>The page of <see cref="MountChainPlugIn"/>.</summary>
    [Test]
    public void Mounts() => Check<HNMO.Web.AdminPanel.Pages.Mounts, IPlayerStateChangedPlugIn, MountChainPlugIn, MountChainConfiguration>(file => new() { FileName = file }, "#mc-save", c => c.ShardsPerGoldenBoss = 9, c => c.ShardsPerGoldenBoss);

    /// <summary>The page of <see cref="CombiningLeftoversPlugIn"/>.</summary>
    [Test]
    public void Leftovers() => Check<HNMO.Web.AdminPanel.Pages.Leftovers, IPlayerStateChangedPlugIn, CombiningLeftoversPlugIn, CombiningLeftoversConfiguration>(file => new() { FileName = file }, "#lo-save", c => c.MaxBoxLevel = 4, c => c.MaxBoxLevel);

    /// <summary>The page of <see cref="AccountSafetyPlugIn"/>.</summary>
    [Test]
    public void AccountSafety() => Check<HNMO.Web.AdminPanel.Pages.AccountSafety, IPlayerStateChangedPlugIn, AccountSafetyPlugIn, AccountSafetyConfiguration>(file => new() { FileName = file }, "#safety-save", c => c.MaxWrongTries = 9, c => c.MaxWrongTries);

    /// <summary>The page of <see cref="CustomRanksPlugIn"/>.</summary>
    [Test]
    public void CustomRanks() => Check<HNMO.Web.AdminPanel.Pages.CustomRanks, IPlayerStateChangedPlugIn, CustomRanksPlugIn, CustomRankConfiguration>(file => new() { FileName = file }, "#custom-ranks-save", c => c.ShowInChat = false, c => c.ShowInChat);

    /// <summary>The page of <see cref="BufferNpcPlugIn"/>.</summary>
    [Test]
    public void BufferNpc() => Check<HNMO.Web.AdminPanel.Pages.BufferNpc, IPlayerTalkToNpcPlugIn, BufferNpcPlugIn, BufferNpcConfiguration>(_ => new(), "#buf-save", c => c.ZenCost = 77, c => c.ZenCost);

    /// <summary>The page of <see cref="TalismanPlugIn"/>.</summary>
    [Test]
    public void Talismans() => Check<HNMO.Web.AdminPanel.Pages.Talismans, IPlayerStateChangedPlugIn, TalismanPlugIn, TalismanConfiguration>(file => new() { FileName = file }, "#tal-save", c => c.GlobalStatPointsCap = 777, c => c.GlobalStatPointsCap);

    /// <summary>The page of <see cref="QolPlugIn"/>.</summary>
    [Test]
    public void QolSettings() => Check<HNMO.Web.AdminPanel.Pages.QolSettings, IFeaturePlugIn, QolPlugIn, QolConfiguration>(file => new() { FileName = file }, "#qol-save", c => c.MiningCooldownSeconds = 77, c => c.MiningCooldownSeconds);

    /// <summary>The page names the command which digs: <c>/mine</c> belongs to the mines of Season 6.</summary>
    [Test]
    public void QolSettingsNamesTheRightCommand()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, QolPlugIn, QolConfiguration>(file => new() { FileName = file });
        Assert.That(page.Render<HNMO.Web.AdminPanel.Pages.QolSettings>("#qol-save").Markup, Does.Contain("/qolmine").And.Not.Contain("/mine"));
    }

    /// <summary>
    /// The fees of the escrow contracts on the economy page are all of them, not only those of the newest entries.
    /// </summary>
    [Test]
    public void EconomyDashboardShowsAllEscrowFees()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, EconomyDashboardPlugIn, EconomyConfiguration>(file => new() { FileName = file });
        AddEconomyOperations(page);
        using (var setup = page.Persistence.CreateNewContext())
        {
            var escrow = setup.CreateNew<PlugInConfiguration>();
            escrow.TypeId = typeof(EscrowContractsPlugIn).GUID;
            escrow.SetConfiguration(new EscrowConfiguration { FileName = page.File }, null);
            page.Game.PlugInConfigurations.Add(escrow);
            _ = setup.SaveChangesAsync().AsTask().GetAwaiter().GetResult();
        }

        EscrowStore.Open(page.File).Mutate(data =>
        {
            data.FeeLedger = [.. Enumerable.Range(1, 30).Select(i => new EscrowFeeLedgerEntry { ContractId = $"c{i}", Currency = "Zen", FeeAmount = 100 })];
            return (true, true);
        });

        var cut = page.Render<HNMO.Web.AdminPanel.Pages.EconomyDashboard>("#ed-escrow-fees-table");
        Assert.That(cut.Find("#ed-escrow-fees .fw-bold").TextContent, Is.EqualTo("3,000"));
        Assert.That(cut.FindAll("#ed-escrow-fees-table tbody tr"), Has.Count.EqualTo(10));
    }

    /// <summary>The page of <see cref="FixedItemOptionsPlugIn"/>.</summary>
    [Test]
    public void FixedOptions() => Check<HNMO.Web.AdminPanel.Pages.FixedOptions, IFeaturePlugIn, FixedItemOptionsPlugIn, FixedItemOptionsConfiguration>(_ => new(), "#fio-save", c => c.Rules = [new() { Id = "elsewhere" }], c => c.Rules);

    /// <summary>The page of <see cref="TeleportNpcPlugIn"/>.</summary>
    [Test]
    public void TeleportNpc() => Check<HNMO.Web.AdminPanel.Pages.TeleportNpc, IPlayerTalkToNpcPlugIn, TeleportNpcPlugIn, TeleportNpcConfiguration>(_ => new(), "#tp-save", c => c.CloseAfterWarp = false, c => c.CloseAfterWarp);

    /// <summary>The page of <see cref="BannedWordsPlugIn"/>.</summary>
    [Test]
    public void BannedWords() => Check<HNMO.Web.AdminPanel.Pages.BannedWords, IFeaturePlugIn, BannedWordsPlugIn, BannedWordsConfiguration>(_ => new(), "#bw-save", c => c.EnglishWords = ["elsewhere"], c => c.EnglishWords);

    /// <summary>The page of <see cref="PartyOptionsPlugIn"/>.</summary>
    [Test]
    public void PartyOptions() => Check<HNMO.Web.AdminPanel.Pages.PartyOptions, IPlayerStateChangedPlugIn, PartyOptionsPlugIn, PartyOptionsConfiguration>(file => new() { FileName = file }, "#po-save", c => c.MaxPasswordLength = 9, c => c.MaxPasswordLength);

    /// <summary>The page of <see cref="ArenaPlugIn"/>.</summary>
    [Test]
    public void ArenaSettings() => Check<HNMO.Web.AdminPanel.Pages.ArenaSettings, IFeaturePlugIn, ArenaPlugIn, ArenaConfiguration>(file => new() { FileName = file }, "#arena-save", c => c.PointsPerWin = 9, c => c.PointsPerWin);

    /// <summary>The page of <see cref="PlayerRankingPlugIn"/>.</summary>
    [Test]
    public void RankingsSettings() => Check<HNMO.Web.AdminPanel.Pages.RankingsSettings, IFeaturePlugIn, PlayerRankingPlugIn, PlayerRankingConfiguration>(_ => new(), "#rk-save", c => c.TopCount = 33, c => c.TopCount);

    /// <summary>The page of <see cref="BotFeaturePlugIn"/>.</summary>
    [Test]
    public void BotsSettings() => Check<HNMO.Web.AdminPanel.Pages.BotsSettings, IFeaturePlugIn, BotFeaturePlugIn, BotConfiguration>(_ => new(), "#bots-save", c => c.MinOnlineSharePercent = 33, c => c.MinOnlineSharePercent, choose: cut =>
    {
        var capacityText = cut.Find("#bots-host-capacity").TextContent;
        Assert.That(capacityText, Does.Contain("CPU"));
        Assert.That(capacityText, Does.Contain("RAM"));
    });

    /// <summary>The page of <see cref="ActivityLogPlugIn"/>.</summary>
    [Test]
    public void ActivityLog() => Check<HNMO.Web.AdminPanel.Pages.ActivityLog, IPeriodicTaskPlugIn, ActivityLogPlugIn, ActivityLogConfiguration>(file => new() { FileName = file }, "#al-save", c => c.MinValuableDropLevel = 9, c => c.MinValuableDropLevel);

    /// <summary>The page of <see cref="UltimateAutoPlayPlugIn"/>.</summary>
    [Test]
    public void AutoPlay() => Check<HNMO.Web.AdminPanel.Pages.AutoPlay, IPeriodicTaskPlugIn, UltimateAutoPlayPlugIn, UltimateAutoPlayConfiguration>(_ => new(), "#uap-admin-save", c => c.Patrol = UltimateFeatureMode.Free, c => c.Patrol);

    /// <summary>The page of <see cref="DuplicateItemsPlugIn"/>.</summary>
    [Test]
    public void DuplicateItems() => Check<HNMO.Web.AdminPanel.Pages.DuplicateItems, IPeriodicTaskPlugIn, DuplicateItemsPlugIn, DuplicateItemsConfiguration>(file => new() { FileName = file }, "#duplicate-save", c => c.ScanIntervalMinutes = 77, c => c.ScanIntervalMinutes);

    /// <summary>The page of <see cref="EconomyDashboardPlugIn"/>.</summary>
    [Test]
    public void EconomyDashboard() => Check<HNMO.Web.AdminPanel.Pages.EconomyDashboard, IFeaturePlugIn, EconomyDashboardPlugIn, EconomyConfiguration>(file => new() { FileName = file }, "#ed-save", c => c.AnomalyMinJewelDelta = 77, c => c.AnomalyMinJewelDelta, AddEconomyOperations);

    /// <summary>The page of <see cref="EventAlertsPlugIn"/>.</summary>
    [Test]
    public void EventAlerts() => Check<HNMO.Web.AdminPanel.Pages.EventAlerts, IPeriodicTaskPlugIn, EventAlertsPlugIn, EventAlertsConfiguration>(file => new() { FileName = file }, "#event-alerts-save", c => c.LeadTimeMinutes = 9, c => c.LeadTimeMinutes);

    /// <summary>The page of <see cref="HnmoStateRetentionPlugIn"/>.</summary>
    [Test]
    public void StateRetention() => Check<HNMO.Web.AdminPanel.Pages.StateRetention, IPeriodicTaskPlugIn, HnmoStateRetentionPlugIn, HnmoStateRetentionConfiguration>(file => new() { FileName = file }, "#sr-save", c => c.ArchiveFinishedDataAfterDays = 77, c => c.ArchiveFinishedDataAfterDays);

    /// <summary>The page of <see cref="WebsitePlugIn"/>.</summary>
    [Test]
    public void WebsiteAppearance() => Check<HNMO.Web.AdminPanel.Pages.WebsiteAppearance, IFeaturePlugIn, WebsitePlugIn, WebsiteConfiguration>(_ => new(), "#wa-save", c => c.GoogleClientId = "elsewhere", c => c.GoogleClientId, page => page.Context.Services.AddSingleton(new WebsiteThemePictures(Path.GetTempPath())), cut => cut.Find("#wa-theme-azure").Change("azure"));

    /// <summary>The page of <see cref="NewsPlugIn"/>.</summary>
    [Test]
    public void NewsManager() => Check<HNMO.Web.AdminPanel.Pages.NewsManager, IPlayerStateChangedPlugIn, NewsPlugIn, NewsConfiguration>(file => new() { FileName = file }, "#news-save-config", c => c.MaxVisiblePosts = 9, c => c.MaxVisiblePosts, page => page.Context.Services.AddSingleton(new NewsAdminOperations(page.Persistence, Mock.Of<IServerProvider>(), AdminOperationTestServices.CreateExecutor())));

    private static void AddEconomyOperations(EasyPageHarness<IFeaturePlugIn, EconomyDashboardPlugIn, EconomyConfiguration> page) =>
        page.Context.Services.AddSingleton(new EconomyDashboardOperations(page.Persistence, page.Source, AdminOperationTestServices.CreateExecutor(), TimeProvider.System));

    private static void Check<TPage, TPoint, TPlugIn, TConfiguration>(Func<string, TConfiguration> create, string saveButton, Action<TConfiguration> change, Func<TConfiguration, object?> value, Action<EasyPageHarness<TPoint, TPlugIn, TConfiguration>>? prepare = null, Action<IRenderedComponent<TPage>>? choose = null)
        where TPage : class, IComponent
        where TPoint : class
        where TPlugIn : class, TPoint
        where TConfiguration : class
    {
        using var page = new EasyPageHarness<TPoint, TPlugIn, TConfiguration>(create);
        prepare?.Invoke(page);
        var cut = page.Render<TPage>(saveButton);
        var before = JsonSerializer.Serialize(value(page.Saved));
        page.ChangeElsewhere(change);
        page.PlugIn.IsActive = false;
        var changed = JsonSerializer.Serialize(value(page.Saved));
        Assert.That(changed, Is.Not.EqualTo(before));

        choose?.Invoke(cut);
        page.Save(cut, saveButton);
        Assert.That(JsonSerializer.Serialize(value(page.Saved)), Is.EqualTo(changed));
        Assert.That(page.PlugIn.IsActive, Is.False);
    }
}
