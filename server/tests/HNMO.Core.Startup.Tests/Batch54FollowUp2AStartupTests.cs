// <copyright file="Batch54FollowUp2AStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;

/// <summary>Tests Batch #54 Group 2 Follow-Up Track F2A startup guard for non-coordinated shared account stores.</summary>
[TestFixture]
internal sealed class Batch54FollowUp2AStartupTests
{
    /// <summary>Item 8: Startup rejects a shared account store that does not implement <see cref="ICoordinatedSharedCoinStore"/> and accepts a coordinated one.</summary>
    [Test]
    public void Item8_StartupRefusesNonCoordinatedSharedAccountStore()
    {
        var realm = new RealmProfile("s9");
        var nonCoordinated = new NonCoordinatedStore();
        var coordinated = new InMemorySharedAccountStore();

        var ex = Assert.Throws<StartupCancelledException>(() => RealmHost.EnsureCoordinatedSharedStore(nonCoordinated, realm));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("two-phase commit"));
            Assert.That(ex.Message, Does.Contain("giao dịch hai pha"));
            Assert.That(() => RealmHost.EnsureCoordinatedSharedStore(coordinated, realm), Throws.Nothing);
        });
    }

    private sealed class NonCoordinatedStore : ISharedAccountStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedAccount?>(null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CoinBalances?>(null);
    }
}
