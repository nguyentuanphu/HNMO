// <copyright file="BotTestPlanTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Unit tests for <see cref="BotTestPlan"/>.
/// </summary>
[TestFixture]
public sealed class BotTestPlanTests
{
    /// <summary>Verifies properties and cancellation before <see cref="BotTestPlan.End"/>.</summary>
    [Test]
    public void Cancel_BeforeEnd_CancelsToken()
    {
        var settings = new BotTestSettings([16], 1, 100, null, TimeSpan.FromMinutes(10), BotTestParts.Pairs);
        var startsAt = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        var plan = new BotTestPlan(settings, speed: 5, startsAt);

        Assert.Multiple(() =>
        {
            Assert.That(plan.Settings, Is.SameAs(settings));
            Assert.That(plan.Speed, Is.EqualTo(5));
            Assert.That(plan.StartsAtUtc, Is.EqualTo(startsAt));
            Assert.That(plan.IsOver, Is.False);
            Assert.That(plan.IsWaitingForTurn, Is.False);
            Assert.That(plan.Failure, Is.Null);
            Assert.That(plan.CancellationToken.IsCancellationRequested, Is.False);
        });

        plan.IsWaitingForTurn = true;
        plan.Cancel();

        Assert.Multiple(() =>
        {
            Assert.That(plan.IsWaitingForTurn, Is.True);
            Assert.That(plan.CancellationToken.IsCancellationRequested, Is.True);
        });
    }

    /// <summary>Verifies <see cref="BotTestPlan.Cancel"/> is a no-op after <see cref="BotTestPlan.End"/>.</summary>
    [Test]
    public void Cancel_AfterEnd_DoesNotCancelToken()
    {
        var plan = new BotTestPlan(new BotTestSettings([16], 1, 100, null, TimeSpan.FromMinutes(10), BotTestParts.Pairs), speed: 1, DateTime.UtcNow);
        plan.End();
        plan.Cancel();

        Assert.Multiple(() =>
        {
            Assert.That(plan.IsOver, Is.True);
            Assert.That(plan.CancellationToken.IsCancellationRequested, Is.False);
        });
    }
}
