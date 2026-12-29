// <copyright file="ClassicDefaultSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;

/// <summary>
/// The default settings which the admin panel restores are those of the realm, like in a new installation.
/// </summary>
[TestFixture]
public class ClassicDefaultSettingsTests
{
    /// <summary>Resets the realm.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>In Classic, the helper and Ultimate Autoplay are off, and the missions name no event of a later version.</summary>
    /// <param name="isClassic">Whether the realm is Classic.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void DefaultsFollowTheRealm(bool isClassic)
    {
        ClassicRules.ActiveOverride = isClassic;

        var helper = (MuHelperConfiguration)new MuHelperFeaturePlugIn().CreateDefaultConfig();
        var autoPlay = (UltimateAutoPlayConfiguration)new UltimateAutoPlayPlugIn().CreateDefaultConfig();
        var missions = (MissionsConfiguration)new MissionsPlugIn().CreateDefaultConfig();
        Assert.Multiple(() =>
        {
            Assert.That(helper.Enabled, Is.EqualTo(!isClassic));
            Assert.That(helper.MaxLevel, Is.EqualTo(isClassic ? 350 : 400));
            Assert.That(autoPlay.Enabled, Is.EqualTo(!isClassic));
            Assert.That(missions.Missions.Single(m => m.Id == "daily-event").TitleEn.Contains("Chaos Castle", StringComparison.Ordinal), Is.EqualTo(!isClassic));
        });
    }
}
