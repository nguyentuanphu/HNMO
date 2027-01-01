// <copyright file="Batch69SmallerItemsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;

/// <summary>Tests Batch #69 smaller items: 25/25 restart keys + DB password change detection, default free pass rewards, Classic quest defaults, and Vietnamese "server" wording.</summary>
[TestFixture]
internal sealed class Batch69SmallerItemsTests
{
    /// <summary>BuildStartupSettingsSnapshot covers all 25 startup-only keys and detects DB password changes without storing raw passwords.</summary>
    [Test]
    public void RestartSnapshotCoversAll25KeysAndDetectsDatabasePasswordChange()
    {
        var raw = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Database:Host"] = "127.0.0.1",
            ["Database:Password"] = "old-pass",
            ["Relay:Timeout"] = "5",
        };
        var baseline = HostRestartTracker.BuildStartupSettingsSnapshot(k => raw.GetValueOrDefault(k), "s6");
        var tracker = new HostRestartTracker();
        tracker.CaptureBaseline(baseline);

        raw["Database:Password"] = "new-pass";
        var updated = HostRestartTracker.BuildStartupSettingsSnapshot(k => raw.GetValueOrDefault(k), "s6");
        var banner = tracker.EvaluateBanner(updated);

        Assert.Multiple(() =>
        {
            Assert.That(baseline, Has.Count.EqualTo(25));
            Assert.That(baseline["DatabasePassword"], Is.Not.EqualTo("old-pass").And.Not.Empty);
            Assert.That(banner.ShowBanner, Is.True);
            Assert.That(banner.ChangedDomains, Does.Contain("database"));
            Assert.That(banner.MessageVi, Does.Contain("server"));
            Assert.That(banner.MessageVi, Does.Not.Contain("máy chủ"));
        });
    }

    /// <summary>Default free pass milestones (25, 50, 100 pts) carry host-editable Zen defaults and pass validation; Classic omits the reset quest.</summary>
    [Test]
    public void DefaultPassMilestonesPassValidationAndClassicOmitsResetTask()
    {
        var cfg = new EngagementConfiguration();
        cfg.ApplyRealmDefaults(RealmKind.Classic);
        cfg.EnabledRankingCategories[EngagementRankingCategory.BossKills] = false;

        var validation = EngagementConfigValidator.Validate(cfg, RealmKind.Classic);
        Assert.Multiple(() =>
        {
            Assert.That(cfg.PassMilestones.Select(m => (m.Tier, m.RequiredPoints)), Is.EqualTo(new[] { (1, 25), (2, 50), (3, 100) }));
            Assert.That(cfg.PassMilestones.All(m => m.Reward.Zen > 0), Is.True);
            Assert.That(cfg.DailyQuests.Any(q => q.Objective == EngagementQuestObjective.CharacterReset), Is.False);
            Assert.That(validation.IsValid, Is.True, string.Join("; ", validation.ErrorsEn));
        });
    }
}
