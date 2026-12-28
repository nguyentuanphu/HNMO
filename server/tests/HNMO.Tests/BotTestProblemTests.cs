// <copyright file="BotTestProblemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// Unit tests for <see cref="BotTestProblem"/>.
/// </summary>
[TestFixture]
public sealed class BotTestProblemTests
{
    /// <summary>Verifies constructor initializes all properties and <see cref="BotTestProblem.Count"/> starts at 1.</summary>
    [Test]
    public void Constructor_InitializesPropertiesAndCount()
    {
        var first = TimeSpan.FromSeconds(12);
        var problem = new BotTestProblem(isError: true, "Trade", "Missing item", first, "BotOne", "Lorencia");

        Assert.Multiple(() =>
        {
            Assert.That(problem.IsError, Is.True);
            Assert.That(problem.Source, Is.EqualTo("Trade"));
            Assert.That(problem.Text, Is.EqualTo("Missing item"));
            Assert.That(problem.FirstAfter, Is.EqualTo(first));
            Assert.That(problem.LastAfter, Is.EqualTo(first));
            Assert.That(problem.Bot, Is.EqualTo("BotOne"));
            Assert.That(problem.Map, Is.EqualTo("Lorencia"));
            Assert.That(problem.Count, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies null bot/map and <see cref="BotTestProblem.CountAgain"/> updates Count and LastAfter only.</summary>
    [Test]
    public void CountAgain_IncrementsCountAndUpdatesLastAfter()
    {
        var first = TimeSpan.FromSeconds(5);
        var second = TimeSpan.FromSeconds(30);
        var problem = new BotTestProblem(isError: false, "World", "Tick slow", first, null, null);

        problem.CountAgain(second);

        Assert.Multiple(() =>
        {
            Assert.That(problem.IsError, Is.False);
            Assert.That(problem.Bot, Is.Null);
            Assert.That(problem.Map, Is.Null);
            Assert.That(problem.Count, Is.EqualTo(2));
            Assert.That(problem.FirstAfter, Is.EqualTo(first));
            Assert.That(problem.LastAfter, Is.EqualTo(second));
        });
    }

    /// <summary>Verifies concurrent <see cref="BotTestProblem.CountAgain"/> calls do not lose increments.</summary>
    [Test]
    public async Task CountAgain_ConcurrentCalls_PreservesTotalCountAsync()
    {
        var problem = new BotTestProblem(isError: true, "Pairs", "Timeout", TimeSpan.Zero, "A", "Noria");

        await Task.WhenAll(Enumerable.Range(1, 50).Select(i => Task.Run(() => problem.CountAgain(TimeSpan.FromSeconds(i))))).ConfigureAwait(false);

        Assert.That(problem.Count, Is.EqualTo(51));
    }
}
