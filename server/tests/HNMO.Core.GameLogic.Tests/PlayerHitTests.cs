// <copyright file="PlayerHitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests what a hit does to shield, health and mana of a player.
/// </summary>
[TestFixture]
internal class PlayerHitTests
{
    /// <summary>GL-COMBAT-021, second half.</summary>
    [Test]
    public void HealthTakesWhatTheShieldCannot()
    {
        var result = PlayerHit.Apply(RealmKind.SeasonSix, new(100, 900, default), new(2499, 500, 0, 0.2f));

        Assert.That(result, Is.EqualTo(new PlayerHitResult(500, 0, 0, true)));
    }

    /// <summary>GL-COMBAT-034.</summary>
    [TestCase(100.75f, 20u, 60f)]
    [TestCase(15.75f, 44u, 0f)]
    [TestCase(40f, 20u, 0f)]
    [TestCase(40.99f, 20u, 0f)]
    [TestCase(39.01f, 20u, 0f)]
    [TestCase(39f, 21u, 0f)]
    public void DecimalsOfTheShieldAreLost(float shield, uint healthLoss, float remaining)
    {
        var result = PlayerHit.Apply(RealmKind.SeasonSix, new(20, 40, default), new(1000, shield, 0, 0.2f));

        Assert.That((result.HealthLoss, result.Shield), Is.EqualTo((healthLoss, remaining)));
    }

    /// <summary>The burst needs a shield which breaks, and more than a fifth of the health.</summary>
    [TestCase(100f, 100u, 200u, false, true)]
    [TestCase(100f, 99u, 200u, false, false)]
    [TestCase(100f, 100u, 200u, true, false)]
    [TestCase(0f, 100u, 200u, false, false)]
    [TestCase(200f, 500u, 200u, false, false)]
    public void ShieldBurst(float shield, uint healthDamage, uint shieldDamage, bool isInChaosCastle, bool expected)
    {
        var vitals = new PlayerVitals(995, shield, 0, 0.2f);

        Assert.That(PlayerHit.Apply(RealmKind.Arena, new(healthDamage, shieldDamage, default), vitals, default, isInChaosCastle).ShowsShieldBurst, Is.EqualTo(expected));
    }

    /// <summary>The limit is a <c>float</c>: 0.9 x 10 is exactly 9, which isn't exceeded.</summary>
    [Test]
    public void LimitOfTheBurstIsAFloat()
    {
        Assert.That(PlayerHit.Apply(RealmKind.SeasonSix, new(8, 2, default), new(10, 1, 0, 0.9f)).ShowsShieldBurst, Is.False);
    }

    /// <summary>Unconfirmed: damage which the scroll absorbs doesn't count for the burst.</summary>
    [Test]
    public void AbsorbedDamageShowsNoBurst()
    {
        var result = PlayerHit.Apply(RealmKind.SeasonNine, new(500, 101, default), new(995, 100, 0, 0.2f), new ScrollEffects { AbsorbsHealthDamage = true });

        Assert.That((result.HealthLoss, result.ShowsShieldBurst), Is.EqualTo((1u, false)));
    }

    [Test]
    public void SoulBarrierCostsMana()
    {
        Assert.That(PlayerHit.Apply(RealmKind.SeasonSix, new(1, 0, default, 25.5f), new(10, 0, 100, 1)).Mana, Is.EqualTo(74.5f));
    }

    /// <summary>GL-COMBAT-026.</summary>
    [TestCase(1234f, 15, 186)]
    [TestCase(1234f, 0, 13)]
    [TestCase(1234f, 500, 1234)]
    [TestCase(0f, 50, 0)]
    public void ShieldBurnIsRoundedUp(float shield, int percent, int expected)
    {
        Assert.That(PlayerHit.GetShieldBurn(shield, percent), Is.EqualTo(expected));
    }

    /// <summary>GL-COMBAT-026: the scrolls exist only in Season 9.</summary>
    [TestCase(RealmKind.SeasonSix, 100u, 900f)]
    [TestCase(RealmKind.SeasonNine, 0u, 765f)]
    [TestCase(RealmKind.Arena, 100u, 900f)]
    [TestCase(RealmKind.Classic, 100u, 900f)]
    public void ScrollsAbsorbAndBurn(RealmKind realm, uint healthLoss, float shield)
    {
        var result = PlayerHit.Apply(realm, new(100, 100, default), new(1000, 1000, 0, 0.2f), new(true, 15));

        Assert.That((result.HealthLoss, result.Shield), Is.EqualTo((healthLoss, shield)));
    }

    [Test]
    public void ReadsTheAttributes()
    {
        var attributes = new TestAttributes
        {
            { CombatAttribute.MaximumHealth, 1 },
            { CombatAttribute.CurrentShield, 2 },
            { CombatAttribute.CurrentMana, 3 },
            { CombatAttribute.OverShieldBurstDamageRatio, 4 },
        };

        Assert.That(PlayerVitals.From(attributes), Is.EqualTo(new PlayerVitals(1, 2, 3, 4)));
    }

    /// <summary>Nothing of a hit gets lost: shield and health lose together what the hit has.</summary>
    [Test]
    public void ShieldAndHealthTakeTheWholeHit()
    {
        var input = new Random(31);
        for (var round = 0; round < 50_000; round++)
        {
            var shield = input.Next(2000);
            var hit = new HitInfo((uint)input.Next(3000), (uint)input.Next(3000), default);
            var result = PlayerHit.Apply(RealmKind.SeasonSix, hit, new(5000, shield, 0, 0.2f));

            Assert.That(shield - result.Shield + result.HealthLoss, Is.EqualTo(hit.TotalDamage));
            Assert.That(result.Shield, Is.GreaterThanOrEqualTo(0));
            Assert.That(result.HealthLoss == hit.HealthDamage || result.Shield == 0, Is.True);
        }
    }
}
