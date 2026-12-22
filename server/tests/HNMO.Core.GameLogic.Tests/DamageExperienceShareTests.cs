// <copyright file="DamageExperienceShareTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the experience of attackers who share a monster by damage.
/// </summary>
[TestFixture]
internal class DamageExperienceShareTests
{
    /// <summary>GL-EXP-015: two players share a monster by damage, rounded half to even.</summary>
    [Test]
    public void SharesOfTwoPlayers()
    {
        var shares = Split(true, new("A", null, 700), new("B", null, 300))!;

        Assert.That(shares.Select(group => group.Share), Is.EqualTo(new[] { 0.7, 0.3 }));
        Assert.That(shares.Select(group => DamageExperienceShare.Scale(1005, group.Share)), Is.EqualTo(new[] { 704, 302 }));
    }

    [TestCase(5, 0.5, 2)]
    [TestCase(7, 0.5, 4)]
    [TestCase(1000, 1.5, 1000)]
    [TestCase(1000, 1.0, 1000)]
    [TestCase(1000, -0.5, 0)]
    [TestCase(1_000_000_007, 0.7, 700_000_005)]
    public void ScaledExperience(int experience, double share, int expected)
    {
        Assert.That(DamageExperienceShare.Scale(experience, share), Is.EqualTo(expected));
    }

    [Test]
    public void DamageIsOnlySharedByAtLeastTwoAndWhenConfigured()
    {
        Assert.That(Split(false, new("A", null, 700), new("B", null, 300)), Is.Null);
        Assert.That(Split(true, new DamageDealt<string>("A", null, 700)), Is.Null);
        Assert.That(Split(true), Is.Null);
    }

    [Test]
    public void ThePartySharesItsDamage()
    {
        var party = new object();
        var shares = Split(true, new("A", party, 100), new("B", null, 500), new("C", party, 400))!;

        Assert.That(shares.Select(group => string.Concat(group.Members)), Is.EqualTo(new[] { "AC", "B" }));
        Assert.That(shares.Select(group => group.IsParty), Is.EqualTo(new[] { true, false }));
        Assert.That(shares.Select(group => group.Share), Is.EqualTo(new[] { 0.5, 0.5 }));

        // Two members of one party are still two attackers.
        Assert.That(Split(true, new("A", party, 1), new("C", party, 3))!.Single().Share, Is.EqualTo(1.0));
    }

    [Test]
    public void EqualPartyIdsAreOneParty()
    {
        var shares = Split(true, new("A", 7, 100), new("B", 8, 500), new("C", 7, 400))!;

        Assert.That(shares.Select(group => string.Concat(group.Members)), Is.EqualTo(new[] { "AC", "B" }));
        Assert.That(shares.Select(group => group.IsParty), Is.All.True);
    }

    [Test]
    public void TheMemberWithTheMostDamageRepresentsTheParty()
    {
        var shares = Split(true, new("A", 7, 100), new("B", null, 900), new("C", 7, 400), new("D", 7, 400))!;

        Assert.That(shares.Select(group => group.Representative), Is.EqualTo(new[] { "C", "B" }));
    }

    [Test]
    public void EqualEntriesWithoutPartyStayApart()
    {
        var entry = new DamageDealt<string>("A", null, 100);

        Assert.That(Split(true, entry, entry)!.Select(group => group.Share), Is.EqualTo(new[] { 0.5, 0.5 }));
    }

    [Test]
    public void NoDamageGivesNoShare()
    {
        var shares = Split(true, new("A", null, 0), new("B", null, 0))!;

        Assert.That(shares.Select(group => group.Share), Is.EqualTo(new[] { 0.0, 0.0 }));
    }

    [Test]
    public void SharesAddUpToOne()
    {
        var input = new Random(43);
        for (var round = 0; round < 1000; round++)
        {
            var parties = Enumerable.Range(0, 3).Select(_ => new object()).Append(null).ToArray();
            var damages = Enumerable.Range(0, input.Next(2, 12))
                .Select(i => new DamageDealt<int>(i, parties[input.Next(4)], input.NextInt64(1, 5_000_000_000)))
                .ToArray();
            var shares = DamageExperienceShare.Split(damages, true)!;

            Assert.That(shares.Sum(group => group.Share), Is.EqualTo(1.0).Within(1e-9));
            Assert.That(shares.SelectMany(group => group.Members), Is.EquivalentTo(damages.Select(damage => damage.Attacker)));
        }
    }

    private static IReadOnlyList<DamageGroup<string>>? Split(bool isConfigured, params DamageDealt<string>[] damages)
    {
        return DamageExperienceShare.Split(damages, isConfigured);
    }
}
