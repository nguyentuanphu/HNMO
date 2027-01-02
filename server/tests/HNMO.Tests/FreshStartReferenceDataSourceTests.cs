// <copyright file="FreshStartReferenceDataSourceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies fresh-start and post-initialization behavior of <see cref="GameConfigurationDataSource"/>:
/// empty store does not throw a logger error, discarding on database initialization drops stale config,
/// and a second access/start loads the newly created configuration cleanly.
/// </summary>
[TestFixture]
public sealed class FreshStartReferenceDataSourceTests
{
    [Test]
    public async Task EmptyStore_ThenDatabaseInitialized_ThenSecondStart_NeverKeepsStaleConfigAsync()
    {
        GameConfiguration? committed = null;
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var snapshot = committed;
            var ctx = new Mock<IContext>();
            ctx.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => snapshot is null ? Array.Empty<GameConfiguration>() : [snapshot]);
            return ctx.Object;
        });

        // 1. Fresh start with empty database: throws OwnerNotFoundException (no config), NOT ArgumentNullException(logger).
        var firstSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider.Object);
        var ex = Assert.ThrowsAsync<OwnerNotFoundException>(async () => await firstSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false));
        Assert.That(ex, Is.Not.Null);

        // 2. Runtime initialization creates initial configuration (e.g., ExperienceRate = 1.0f).
        var initialCfg = new HNMO.Persistence.BasicModel.GameConfiguration { ExperienceRate = 1.0f };
        committed = initialCfg;
        await firstSource.ForceDiscardChangesAsync().ConfigureAwait(false);
        var loaded1 = (GameConfiguration)await firstSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        Assert.That(loaded1.ExperienceRate, Is.EqualTo(1.0f));

        // 3. Database recreated anew with different config (ExperienceRate = 5.0f):
        //    discarding old source guarantees we never keep the stale config.
        committed = new HNMO.Persistence.BasicModel.GameConfiguration { ExperienceRate = 5.0f };
        await firstSource.ForceDiscardChangesAsync().ConfigureAwait(false);
        var loaded2 = (GameConfiguration)await firstSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(loaded2.ExperienceRate, Is.EqualTo(5.0f));
            Assert.That(loaded2, Is.Not.SameAs(loaded1));
        });

        // 4. Second start on the same persisted data loads cleanly with the latest config.
        var secondStartSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider.Object);
        var loadedOnRestart = (GameConfiguration)await secondStartSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        Assert.That(loadedOnRestart.ExperienceRate, Is.EqualTo(5.0f));
    }
}
