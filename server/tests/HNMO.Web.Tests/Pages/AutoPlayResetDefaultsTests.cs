// <copyright file="AutoPlayResetDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Reflection;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Web.AdminPanel.Pages;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage row 105 (<see cref="AutoPlay"/> <c>ResetUltimateDefaults</c>).
/// </summary>
[TestFixture]
public sealed class AutoPlayResetDefaultsTests
{
    /// <summary>
    /// Verifies that <c>ResetUltimateDefaults</c> resets all Ultimate Auto Play configuration defaults
    /// back to their safe baseline values.
    /// </summary>
    [Test]
    public void Row105_AutoPlay_ResetUltimateDefaults_RestoresBaselineValues()
    {
        var cfg = new UltimateAutoPlayConfiguration
        {
            DefaultPreset = "boss",
            DefaultReturnWhenBagFull = true,
            DefaultReturnWhenOutOfPotions = true,
            DefaultPotionsToBuy = 50,
            DefaultSellJunk = true,
            DefaultStopAfterMinutes = 120,
            DefaultAlertOnDeath = true,
            DefaultAlertOnBagFull = true,
            DefaultUseManaPotion = true,
            DefaultManaThreshold = 40,
            DefaultManaPotionsToBuy = 30,
            DefaultUseSdPotion = true,
            DefaultSdThreshold = 60,
            DefaultAutoDepositJewels = true,
            DefaultTargetPriority = "lowest-hp",
            DefaultPrioritizeRareDrops = true,
            DefaultPatrolEnabled = true,
            DefaultPatrolIdleSeconds = 15,
            DefaultRetreatHpPercent = 25,
            DefaultAutoReturnAfterDeath = true,
            DefaultShowUltimateHud = true,
            DefaultSparkleGuide = true,
            DefaultBossFocus = true,
        };

        var method = typeof(AutoPlay).GetMethod("ResetUltimateDefaults", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, [cfg]);

        Assert.Multiple(() =>
        {
            Assert.That(cfg.DefaultPreset, Is.EqualTo("custom"));
            Assert.That(cfg.DefaultReturnWhenBagFull, Is.False);
            Assert.That(cfg.DefaultReturnWhenOutOfPotions, Is.False);
            Assert.That(cfg.DefaultPotionsToBuy, Is.Zero);
            Assert.That(cfg.DefaultSellJunk, Is.False);
            Assert.That(cfg.DefaultStopAfterMinutes, Is.Zero);
            Assert.That(cfg.DefaultAlertOnDeath, Is.False);
            Assert.That(cfg.DefaultAlertOnBagFull, Is.False);
            Assert.That(cfg.DefaultUseManaPotion, Is.False);
            Assert.That(cfg.DefaultManaThreshold, Is.Zero);
            Assert.That(cfg.DefaultManaPotionsToBuy, Is.Zero);
            Assert.That(cfg.DefaultUseSdPotion, Is.False);
            Assert.That(cfg.DefaultSdThreshold, Is.Zero);
            Assert.That(cfg.DefaultAutoDepositJewels, Is.False);
            Assert.That(cfg.DefaultTargetPriority, Is.EqualTo("nearest"));
            Assert.That(cfg.DefaultPrioritizeRareDrops, Is.False);
            Assert.That(cfg.DefaultPatrolEnabled, Is.False);
            Assert.That(cfg.DefaultPatrolIdleSeconds, Is.Zero);
            Assert.That(cfg.DefaultRetreatHpPercent, Is.Zero);
            Assert.That(cfg.DefaultAutoReturnAfterDeath, Is.False);
            Assert.That(cfg.DefaultShowUltimateHud, Is.False);
            Assert.That(cfg.DefaultSparkleGuide, Is.False);
            Assert.That(cfg.DefaultBossFocus, Is.False);
        });
    }
}
