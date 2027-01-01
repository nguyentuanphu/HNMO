// <copyright file="InfinityArrowAmmoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using Moq;
using NUnit.Framework;

/// <summary>
/// N80: verifies that shooting consumes 1 arrow when Infinity Arrow effect is off
/// (<see cref="Stats.AmmunitionConsumptionRate"/> == 1) and consumes 0 arrows when it is on (== 0).
/// </summary>
[TestFixture]
public class InfinityArrowAmmoTests
{
    /// <summary>Shooting with Infinity Arrow on consumes 0 arrows; without it consumes 1 arrow.</summary>
    [Test]
    public void AttackWithBow_WithInfinityArrowOnUsesNoArrows_WithoutItUsesOne()
    {
        var attrs = new AttributeSystem(
            new[] { new StatAttribute(Stats.AmmunitionAmount, 10) },
            Array.Empty<IAttribute>(),
            Array.Empty<AttributeRelationship>());
        var rateElement = new SimpleElement(0, AggregateType.AddRaw);
        attrs.AddElement(rateElement, Stats.AmmunitionConsumptionRate);

        var attackerMock = new Mock<IAttacker>();
        attackerMock.SetupGet(a => a.Attributes).Returns(attrs);
        var attacker = attackerMock.Object;

        // With Infinity Arrow effect on (AmmunitionConsumptionRate == 0): 10 -> 10.
        attacker.ApplyAmmunitionConsumption(new HitInfo(10, 0, DamageAttributes.Undefined));
        Assert.That(attrs[Stats.AmmunitionAmount], Is.EqualTo(10));

        // Without Infinity Arrow effect (AmmunitionConsumptionRate == 1): 10 -> 9.
        attrs.RemoveElement(rateElement, Stats.AmmunitionConsumptionRate);
        attrs.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.AmmunitionConsumptionRate);
        attacker.ApplyAmmunitionConsumption(new HitInfo(10, 0, DamageAttributes.Undefined));
        Assert.That(attrs[Stats.AmmunitionAmount], Is.EqualTo(9));
    }
}
