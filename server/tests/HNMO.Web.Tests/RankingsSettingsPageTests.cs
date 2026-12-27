// <copyright file="RankingsSettingsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Text.Json;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Configuration persistence tests for <see cref="RankingsSettings"/> and <see cref="PlayerRankingPlugIn"/>.
/// </summary>
[TestFixture]
public class RankingsSettingsPageTests
{
    /// <summary>Verifies <see cref="PlayerRankingConfiguration"/> round-trips cleanly via <see cref="PlugInSettings"/>.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task RoundTripsPlayerRankingConfigurationAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(PlayerRankingPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration
            {
                EnableRankings = true,
                EnableBulkAddStats = false,
                TopCount = 35,
                CacheSeconds = 45,
                ShowOnlineLeaderboard = true,
                ShowGuildRankings = false,
                ShowEventRankings = true,
                ShowOnlineStatus = true,
                ShowClassRankings = false,
                ShowDefeatedRankings = false,
                ShowPlayTimeRankings = true,
            });
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<PlayerRankingConfiguration>(
            persistence,
            typeof(PlayerRankingPlugIn),
            default).ConfigureAwait(false);

        Assert.That(exists, Is.True);
        Assert.That(isActive, Is.True);
        Assert.That(saved, Is.Not.Null);
        Assert.That(saved!.EnableRankings, Is.True);
        Assert.That(saved.EnableBulkAddStats, Is.False);
        Assert.That(saved.TopCount, Is.EqualTo(35));
        Assert.That(saved.CacheSeconds, Is.EqualTo(45));
        Assert.That(saved.ShowGuildRankings, Is.False);
        Assert.That(saved.ShowClassRankings, Is.False);
        Assert.That(saved.ShowDefeatedRankings, Is.False);
        Assert.That(saved.ShowPlayTimeRankings, Is.True);
    }

    /// <summary>Verifies <see cref="RankingsSettings"/> states in EN and VI that tracked rankings are counted from the update on.</summary>
    [Test]
    public void ShowsUpdateStartEmptyNoteInEnglishAndVietnamese()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            using var page = new EasyPageHarness<IFeaturePlugIn, PlayerRankingPlugIn, PlayerRankingConfiguration>(_ => new());

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var enCut = page.Render<RankingsSettings>("#rk-update-note");
            var enText = enCut.Find("#rk-update-note").TextContent;
            Assert.That(enText, Does.Contain("counted from the update on"));
            Assert.That(enText, Does.Contain("empty"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var viCut = page.Render<RankingsSettings>("#rk-update-note");
            var viText = viCut.Find("#rk-update-note").TextContent;
            Assert.That(viText, Does.Contain("tính từ khi cập nhật"));
            Assert.That(viText, Does.Contain("trống"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
