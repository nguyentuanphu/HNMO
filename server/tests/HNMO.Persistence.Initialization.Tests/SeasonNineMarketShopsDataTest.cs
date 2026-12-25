// <copyright file="SeasonNineMarketShopsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Verifies <see cref="SeasonNineMarketShopsUpdatePlugIn"/> equips the six Loren Market merchants (683–688)
/// and places them on Loren Market (map 79) only in Season 9 mode, while preserving customizations.
/// </summary>
[TestFixture]
internal class SeasonNineMarketShopsDataTest
{
    /// <summary>Merchants 683–688 get their shops and map 79 spawns in Season 9 mode, and Season 6 stays untouched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineMarketShopsAndSpawnsApplyOnlyInSeasonNineAsync()
    {
        var (s6Context, s6Config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using (s6Context)
        {
            await new SeasonNineMarketShopsUpdatePlugIn(() => false).ApplyUpdateAsync(s6Context, s6Config).ConfigureAwait(false);
            Assert.That(s6Config.Monsters.Any(m => m.Number is >= 683 and <= 688), Is.False, "Season 6 stays unchanged.");
        }

        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var update = new SeasonNineMarketShopsUpdatePlugIn(() => true);
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var lorenMarket = config.Maps.Single(m => m.Number == 79);
        Assert.Multiple(() =>
        {
            foreach (short npc in new short[] { 683, 684, 685, 688 })
            {
                var merchant = config.Monsters.Single(m => m.Number == npc);
                Assert.That(merchant.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
                Assert.That(merchant.MerchantStore, Is.Not.Null);
                Assert.That(merchant.MerchantStore!.Items, Has.Count.EqualTo(12));
                Assert.That(lorenMarket.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == npc), Is.True);
            }

            foreach (short npc in new short[] { 686, 687 })
            {
                var merchant = config.Monsters.Single(m => m.Number == npc);
                Assert.That(merchant.NpcWindow, Is.EqualTo(NpcWindow.Merchant));
                Assert.That(merchant.MerchantStore, Is.Not.Null);
                Assert.That(merchant.MerchantStore!.Items, Has.Count.EqualTo(32));
                Assert.That(lorenMarket.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == npc), Is.True);
            }
        });

        // Re-running is idempotent and preserves customized stores.
        var marce = config.Monsters.Single(m => m.Number == 683);
        var originalStore = marce.MerchantStore!;
        originalStore.Items.Clear();
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(marce.MerchantStore, Is.SameAs(originalStore));
        Assert.That(marce.MerchantStore!.Items, Is.Empty, "Customized store must be preserved.");
        Assert.That(config.Maps.Sum(m => m.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 683)), Is.EqualTo(1));

        foreach (var culture in new[] { "en", "vi", "de", "zh-CN" })
        {
            var prev = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                Assert.That(update.Name, Is.Not.Empty);
                Assert.That(update.Description, Is.Not.Empty);
            }
            finally
            {
                CultureInfo.CurrentUICulture = prev;
            }
        }
    }
}
