// <copyright file="EmptySchemaRecoveryEvaluatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="EmptySchemaRecoveryEvaluator"/> (<c>HVR-110-W3-EMPTY-SCHEMA-RECOVERY</c>).
/// </summary>
[TestFixture]
public sealed class EmptySchemaRecoveryEvaluatorTests
{
    /// <summary>Verifies empty schema and partial first-start config-only states recover safely while populated DBs are never wiped.</summary>
    [Test]
    public void Evaluate_AllowsEmptySchemaRecoveryAndNeverWipesPopulatedDatabase()
    {
        // 1. Completely empty schema (interrupted Building the schema on the empty existing database...)
        var empty = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(0, 0, 0, 0, 0));
        Assert.That(empty.ShouldResumeInitialSeeding, Is.True);
        Assert.That(empty.IsPopulatedDatabase, Is.False);
        Assert.That(empty.IsPartialSeededConfigOnly, Is.False);

        // 2. Interrupted partial GameConfiguration without GameClientDefinition / ConfigurationUpdateState
        var partial = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(0, 0, 1, 0, 0));
        Assert.That(partial.ShouldResumeInitialSeeding, Is.True);
        Assert.That(partial.IsPopulatedDatabase, Is.False);
        Assert.That(partial.IsPartialSeededConfigOnly, Is.True);

        // 3. Populated DB with accounts MUST NEVER be wiped or auto-reseeded
        var withAccount = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(1, 0, 0, 0, 0));
        Assert.That(withAccount.ShouldResumeInitialSeeding, Is.False);
        Assert.That(withAccount.IsPopulatedDatabase, Is.True);

        // 4. Populated DB with characters MUST NEVER be wiped
        var withChar = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(0, 1, 0, 0, 0));
        Assert.That(withChar.ShouldResumeInitialSeeding, Is.False);
        Assert.That(withChar.IsPopulatedDatabase, Is.True);

        // 5. Populated DB with client definition or update state MUST NEVER be wiped
        var withClientDef = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(0, 0, 1, 1, 0));
        Assert.That(withClientDef.ShouldResumeInitialSeeding, Is.False);
        Assert.That(withClientDef.IsPopulatedDatabase, Is.True);

        var withUpdateState = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(0, 0, 1, 0, 1));
        Assert.That(withUpdateState.ShouldResumeInitialSeeding, Is.False);
        Assert.That(withUpdateState.IsPopulatedDatabase, Is.True);

        // 6. Negative counts fail closed
        var negative = EmptySchemaRecoveryEvaluator.Evaluate(new EmptySchemaRowCounts(-1, 0, 0, 0, 0));
        Assert.That(negative.ShouldResumeInitialSeeding, Is.False);
        Assert.That(negative.IsPopulatedDatabase, Is.True);
    }

    /// <summary>
    /// The check runs at every start. On the database of a host it must not read the players: that loads all their items,
    /// and the server stopped there when two storages held the same kind of item.
    /// </summary>
    /// <param name="clientDefinitions">The number of client definitions.</param>
    /// <param name="updateStates">The number of update states.</param>
    /// <returns>A task.</returns>
    [TestCase(1, 1)]
    [TestCase(1, 0)]
    [TestCase(0, 1)]
    public async Task AHostWithDataStartsWithoutReadingThePlayersAsync(int clientDefinitions, int updateStates)
    {
        // Strict: any other read fails the test.
        var context = new Mock<IContext>(MockBehavior.Strict);
        context.Setup(c => c.GetAsync<GameClientDefinition>(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, clientDefinitions).Select(_ => new GameClientDefinition()).ToList());
        context.Setup(c => c.GetAsync<ConfigurationUpdateState>(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, updateStates).Select(_ => new ConfigurationUpdateState()).ToList());

        var decision = await EmptySchemaRecoveryEvaluator.ProbeAsync(context.Object).ConfigureAwait(false);

        Assert.That(decision.IsPopulatedDatabase, Is.True);
        Assert.That(decision.ShouldResumeInitialSeeding, Is.False);
    }
}
