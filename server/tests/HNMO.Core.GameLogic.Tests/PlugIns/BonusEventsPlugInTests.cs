// <copyright file="BonusEventsPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;

/// <summary>Tests for <see cref="BonusEventsPlugIn"/> and <see cref="ServerAnnouncementsConfiguration"/> localization.</summary>
[TestFixture]
internal sealed class BonusEventsPlugInTests : GameContextTestBase
{
    [Test]
    public async Task BonusEvents_AppliesAdditiveMultipliersMidnightRolloverAndDropRatesAsync()
    {
        var plugIn = new BonusEventsPlugIn
        {
            Configuration = new BonusEventsConfiguration
            {
                Enabled = true,
                AnnounceInChat = true,
                TimeZone = "UTC",
                Events =
                [
                    new BonusEventEntry
                    {
                        Id = "late-night",
                        NameEn = "Night Surge",
                        NameVi = "Bùng Nổ Đêm",
                        MapNumber = null,
                        StartTimeSydney = "23:30",
                        DurationMinutes = 90,
                        ExpBonusPercent = 50,
                        ItemDropBonusPercent = 25,
                        ZenDropBonusPercent = 30,
                        DaysOfWeek = [DayOfWeek.Monday],
                    },
                    new BonusEventEntry
                    {
                        Id = "map0-only",
                        NameEn = "Lorencia Boost",
                        NameVi = "Tăng Tốc Lorencia",
                        MapNumber = 0,
                        StartTimeSydney = "00:15",
                        DurationMinutes = 60,
                        ExpBonusPercent = 100,
                        ItemDropBonusPercent = 25,
                        ZenDropBonusPercent = 20,
                        DaysOfWeek = [DayOfWeek.Tuesday],
                    },
                ],
            },
        };

        Assert.That(typeof(BonusEventsPlugIn).GUID, Is.EqualTo(Guid.Parse("7F3B4D92-1E5C-4B8A-9C64-4E2A9D1F7B50")));
        var tuesday0030 = new DateTime(2026, 12, 29, 0, 30, 0, DateTimeKind.Utc);
        this.World.Clock.Advance((tuesday0030 - this.World.Clock.UtcNow).TotalMilliseconds);

        // Tuesday 00:30 UTC: Monday's 23:30+90m window is still active AND Tuesday's 00:15+60m map0 window is active!
        var activeMap0 = plugIn.GetActiveEntries(this.World.Clock.UtcNow, 0);
        Assert.That(activeMap0.Select(e => e.Id), Is.EquivalentTo(new[] { "late-night", "map0-only" }));
        Assert.That(BonusEventsPlugIn.PercentToMultiplier(activeMap0.Sum(e => e.ItemDropBonusPercent)), Is.EqualTo(1.5).Within(0.001));
        Assert.That(BonusEventsPlugIn.PercentToMultiplier(activeMap0.Sum(e => e.ZenDropBonusPercent)), Is.EqualTo(1.5).Within(0.001));

        var player = new Player(this.Game, new PlayerViews());
        await this.EnterAsync(player, "BonusHero").ConfigureAwait(false);
        var monsterDef = Npc(1);
        var area = new HNMO.Persistence.BasicModel.MonsterSpawnArea { GameMap = (HNMO.Persistence.BasicModel.GameMapDefinition)this.World.FirstMap.Definition, MonsterDefinition = monsterDef, Quantity = 1 };
        var monster = new Monster(area, monsterDef, this.World.FirstMap, RealmKind.SeasonSix, m => new BasicMonsterIntelligence(m), this.World.Clock);
        var args = new ExperienceCalculationArgs(player, monster, 1000.0);
        await plugIn.CalculateExperienceAsync(args).ConfigureAwait(false);
        Assert.That(args.Experience, Is.EqualTo(2500.0).Within(0.001));
    }

    [Test]
    public void ServerAnnouncementsDefaultMessage_IsLocalizedInEnglishAndVietnamese()
    {
        var cfg = ServerAnnouncementsConfiguration.CreateDefault();
        Assert.That(cfg.Messages, Has.Count.EqualTo(1));
        var text = cfg.Messages.Single().Text;
        var prevCulture = CultureInfo.CurrentCulture;
        var prevMsgCulture = PlayerMessage.Culture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            var en = text.ToString();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi");
            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi");
            var vi = text.ToString();
            Assert.That(en, Is.Not.Empty);
            Assert.That(vi, Is.Not.Empty);
            Assert.That(vi, Is.Not.EqualTo(en));
        }
        finally
        {
            CultureInfo.CurrentCulture = prevCulture;
            PlayerMessage.Culture = prevMsgCulture;
        }
    }
}
