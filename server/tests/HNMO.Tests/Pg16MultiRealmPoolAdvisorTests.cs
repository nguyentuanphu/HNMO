// <copyright file="Pg16MultiRealmPoolAdvisorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="Pg16MultiRealmPoolAdvisor"/> (<c>HVR-110-PG16-POOL-ADVISOR</c>).
/// </summary>
[TestFixture]
public sealed class Pg16MultiRealmPoolAdvisorTests
{
    /// <summary>Verifies 4-realm baseline, 5+ realm scaling formula, safe budget check, and over-budget warning.</summary>
    [Test]
    public void Evaluate_ScalesForFivePlusRealmsAndEnforcesSafeBudget()
    {
        // 1. 4 realms -> unscaled base 55: 4*55 + 24 + 16 = 260 <= 300
        var four = Pg16MultiRealmPoolAdvisor.Evaluate(4);
        Assert.That(four.EffectivePerRealmPoolSize, Is.EqualTo(55));
        Assert.That(four.IsScaledForFivePlusRealms, Is.False);
        Assert.That(four.IsWithinSafeBudget, Is.True);
        Assert.That(four.TotalRequiredConnections, Is.EqualTo(260));

        // 2. 5 realms -> scaled: 55 * 4 / 5 = 44; 5*44 + 24 + 16 = 260 <= 300
        var five = Pg16MultiRealmPoolAdvisor.Evaluate(5);
        Assert.That(five.EffectivePerRealmPoolSize, Is.EqualTo(44));
        Assert.That(five.IsScaledForFivePlusRealms, Is.True);
        Assert.That(five.IsWithinSafeBudget, Is.True);
        Assert.That(five.GuidanceEn, Does.Contain("5+ realm scaling active"));
        Assert.That(five.GuidanceVi, Does.Contain("5+ realm"));

        // 3. 12 realms -> scaled: 55 * 4 / 12 = 18; 12*18 + 24 + 16 = 256 <= 300
        var twelve = Pg16MultiRealmPoolAdvisor.Evaluate(12);
        Assert.That(twelve.EffectivePerRealmPoolSize, Is.EqualTo(18));
        Assert.That(twelve.IsWithinSafeBudget, Is.True);

        // 4. Tight maxConnections=100 flags over-budget
        var tight = Pg16MultiRealmPoolAdvisor.Evaluate(10, maxConnections: 100);
        Assert.That(tight.IsWithinSafeBudget, Is.False);
        Assert.That(tight.GuidanceEn, Does.Contain("exceeded"));
        Assert.That(tight.GuidanceVi, Does.Contain("Vượt ngưỡng"));
    }
}
