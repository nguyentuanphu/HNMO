// <copyright file="PersistenceRegistriesResetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Interfaces;
using Moq;

/// <summary>
/// The tests with a real database clean up what the database access registered for the whole program. Otherwise a later test asks a
/// database which is deleted already.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PersistenceRegistriesResetTests
{
    /// <summary>The auction house of a deleted database isn't asked again, neither by its page nor before an account is deleted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheAuctionStoreIsForgottenAsync()
    {
        var store = new Mock<IAuctionStore>();
        store.Setup(s => s.HasOpenExposureForAccountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        AuctionStoreRegistry.Configure(store.Object);
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("someone").ConfigureAwait(false), Is.True);

        SecondaryPostgresStartupTests.ResetStaticPersistenceRegistries();

        Assert.That(AuctionStoreRegistry.Current, Is.Null);
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("someone").ConfigureAwait(false), Is.False);
    }
}
