// <copyright file="Batch37BrownPandaPairTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Unit tests for Batch #37: exact Brown Panda Ring GUID and Panda pet pair EXP cap (+65% total, not +80%).</summary>
[TestFixture]
internal sealed class Batch37BrownPandaPairTests : ActionTestBase
{
    /// <summary>Stats.IsBrownPandaRingEquipped matches the canonical GUID 2C4E8A19-7F3B-4D15-8A61-9E2C4B7D1032.</summary>
    [Test]
    public void IsBrownPandaRingEquippedHasExactGuid()
    {
        Assert.That(Stats.IsBrownPandaRingEquipped.Id, Is.EqualTo(new Guid("2C4E8A19-7F3B-4D15-8A61-9E2C4B7D1032")));
    }

    /// <summary>Brown Panda Ring alone gives +30%, Panda Pet alone gives +50%, both together give +65% (not +80%), and unequipping restores the single-item bonus.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BrownPandaRingAndPandaPetPairGrantsSixtyFivePercentExpAsync()
    {
        var ringDef = this.Kind(EquipmentSlots.Ring1Slot, EquipmentSlots.Ring2Slot);
        ringDef.Group = 13;
        ringDef.Number = 77;
        ringDef.Durability = 255;

        var petDef = this.Kind(EquipmentSlots.PetSlot);
        petDef.Group = 13;
        petDef.Number = 80;
        petDef.Durability = 255;
        petDef.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.BonusExperienceRate, 0.50f));

        var baseline = this.Player.Attributes![Stats.BonusExperienceRate];

        // Ring alone: +30%.
        var ring = await this.AddAsync(EquipmentSlots.Ring1Slot, ringDef, 255).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BonusExperienceRate] - baseline, Is.EqualTo(0.30f).Within(1e-5f));

        // Ring + Pet together: +65% total (NOT +80%).
        var pet = await this.AddAsync(EquipmentSlots.PetSlot, petDef, 255).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BonusExperienceRate] - baseline, Is.EqualTo(0.65f).Within(1e-5f));

        // Unequip Ring -> Pet alone restores +50%.
        await this.Player.Inventory!.RemoveItemAsync(ring).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BonusExperienceRate] - baseline, Is.EqualTo(0.50f).Within(1e-5f));

        // Re-equip Ring -> +65% again.
        await this.Player.Inventory.AddItemAsync(EquipmentSlots.Ring1Slot, ring).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BonusExperienceRate] - baseline, Is.EqualTo(0.65f).Within(1e-5f));

        // Unequip Pet -> Ring alone restores +30%.
        await this.Player.Inventory.RemoveItemAsync(pet).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.BonusExperienceRate] - baseline, Is.EqualTo(0.30f).Within(1e-5f));
    }
}
