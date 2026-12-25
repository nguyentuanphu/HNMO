// <copyright file="SettingsPagesKeepOtherChangesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Text.Json;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.AspNetCore.Components;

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
    public void BotsSettings() => Check<HNMO.Web.AdminPanel.Pages.BotsSettings, IFeaturePlugIn, BotFeaturePlugIn, BotConfiguration>(_ => new(), "#bots-save", c => c.MinOnlineSharePercent = 33, c => c.MinOnlineSharePercent);

    private static void Check<TPage, TPoint, TPlugIn, TConfiguration>(Func<string, TConfiguration> create, string saveButton, Action<TConfiguration> change, Func<TConfiguration, object?> value)
        where TPage : class, IComponent
        where TPoint : class
        where TPlugIn : class, TPoint
        where TConfiguration : class
    {
        using var page = new EasyPageHarness<TPoint, TPlugIn, TConfiguration>(create);
        var cut = page.Render<TPage>(saveButton);
        var before = JsonSerializer.Serialize(value(page.Saved));
        page.ChangeElsewhere(change);
        page.PlugIn.IsActive = false;
        var changed = JsonSerializer.Serialize(value(page.Saved));
        Assert.That(changed, Is.Not.EqualTo(before));

        page.Save(cut, saveButton);
        Assert.That(JsonSerializer.Serialize(value(page.Saved)), Is.EqualTo(changed));
        Assert.That(page.PlugIn.IsActive, Is.False);
    }
}
