// <copyright file="OfflevelKeepsSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using NUnit.Framework;

/// <summary>
/// Unit tests for the 6 /offlevel settings carried over via C2 F5 84 / F5 85
/// (<see cref="CharacterHumanLoopPreferences"/> and <see cref="OfflinePlayerMuHelper"/> helpers).
/// </summary>
[TestFixture]
public sealed class OfflevelKeepsSettingsTests
{
    [Test]
    public void Preferences_DefaultSafeAndPreserveUnsetFields()
    {
        var charId = Guid.NewGuid();
        var defaults = HumanLoopAutoPlayService.GetCharacterPreferences(charId);
        Assert.Multiple(() =>
        {
            Assert.That(defaults.RetreatBelowHpPercent, Is.EqualTo(0));
            Assert.That(defaults.ReturnAfterDeath, Is.False);
            Assert.That(defaults.TownTripForPotionsAndRepair, Is.Null, "Unset must stay null so existing AutoRestockAndSellEnabled hosts keep town trips.");
            Assert.That(defaults.AutoStopMinutes, Is.EqualTo(0));
            Assert.That(defaults.JewelsToVault, Is.False);
            Assert.That(defaults.UseSdPotion, Is.False);
        });

        var updated = defaults with
        {
            RetreatBelowHpPercent = 35,
            ReturnAfterDeath = true,
            TownTripForPotionsAndRepair = true,
            AutoStopMinutes = 120,
            JewelsToVault = true,
            UseSdPotion = true,
        };
        Assert.That(HumanLoopAutoPlayService.SetCharacterPreferences(charId, updated), Is.True);

        var loaded = HumanLoopAutoPlayService.GetCharacterPreferences(charId);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.RetreatBelowHpPercent, Is.EqualTo(35));
            Assert.That(loaded.ReturnAfterDeath, Is.True);
            Assert.That(loaded.TownTripForPotionsAndRepair, Is.True);
            Assert.That(loaded.AutoStopMinutes, Is.EqualTo(120));
            Assert.That(loaded.JewelsToVault, Is.True);
            Assert.That(loaded.UseSdPotion, Is.True);
        });
    }

    [Test]
    public void IsJewelForVault_IdentifiesStandardJewelsOnly()
    {
        static HNMO.Persistence.BasicModel.Item MakeItem(byte group, short number, double durability = 1) => new()
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = group, Number = number, Durability = 1 },
            Durability = durability,
        };

        Assert.Multiple(() =>
        {
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(12, 15)), Is.True); // Chaos
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 13)), Is.True); // Bless
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 14)), Is.True); // Soul
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 16)), Is.True); // Life
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 22)), Is.True); // Creation
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(14, 3)), Is.False); // Healing potion
            Assert.That(OfflinePlayerMuHelper.IsJewelForVault(MakeItem(0, 1)), Is.False);  // Sword
        });
    }

    [Test]
    public async Task HasHealingPotion_ReturnsTrueOnlyWhenActivePotionExistsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.False);

        var potion = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Width = 1, Height = 1, Durability = 10 },
            Durability = 3,
        };
        await player.Inventory!.AddItemAsync(12, potion).ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.True);

        potion.Durability = 0;
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.False);

        // Apple (14/0) is in HealingHandler.HealthPotionPriority and must also count.
        var apple = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 3 },
            Durability = 1,
        };
        await player.Inventory.AddItemAsync(13, apple).ConfigureAwait(false);
        Assert.That(OfflinePlayerMuHelper.HasHealingPotion(player), Is.True);
    }
}
