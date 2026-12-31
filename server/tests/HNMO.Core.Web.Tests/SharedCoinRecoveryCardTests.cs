// <copyright file="SharedCoinRecoveryCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Reflection;
using Bunit;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Components.Dashboard;

/// <summary>Tests that <see cref="SharedCoinRecoveryCard"/> reflects live recovery passes in English and Vietnamese.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class SharedCoinRecoveryCardTests
{
    /// <summary>Clears global recovery state between tests.</summary>
    [SetUp]
    [TearDown]
    public void ResetState() => SharedCoinRecoveryStatus.ResetForTests();

    /// <summary>Point 7: Driving real <see cref="SharedCoinCoordinator.RecoverAsync"/> updates the rendered admin card in both EN and VI across passes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RecoveryCardReflectsLiveRecoverAsyncPassesInEnAndViAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount("p7_user1", "h", "s", "p7_1@x.io", HNMO.DataModel.Entities.AccountState.Normal, "en", null, new CoinBalances(100, 0, 0)));
        store.UpsertAccount(new SharedAccount("p7_user2", "h", "s", "p7_2@x.io", HNMO.DataModel.Entities.AccountState.Normal, "en", null, new CoinBalances(100, 0, 0)));
        var provider = DispatchProxy.Create<IPersistenceContextProvider, ThrowingPersistenceProxy>();
        var gid1 = SharedCoinGid.Create(Guid.NewGuid(), "classic");
        var gid2 = SharedCoinGid.Create(Guid.NewGuid(), "classic");

        await using (await store.BeginPreparedCoinChangeAsync("p7_user1", new CoinBalances(10, 0, 0), gid1, SharedCoinGid.OperationLockKey(gid1)).ConfigureAwait(false))
        {
            var firstReport = await SharedCoinCoordinator.RecoverAsync(store, provider, "s9").ConfigureAwait(false);
            Assert.That(firstReport.OtherRealmFoundCount, Is.EqualTo(1));

            using (var ctx = new BunitContext())
            {
                var cut = ctx.Render<SharedCoinRecoveryCard>();
                Assert.Multiple(() =>
                {
                    Assert.That(cut.Markup, Does.Contain("Shared Coin Recovery"));
                    Assert.That(cut.Markup, Does.Contain("Khôi phục xu dùng chung"));
                    Assert.That(cut.Markup, Does.Contain("1"));
                    Assert.That(cut.Markup, Does.Contain("another season"));
                    Assert.That(cut.Markup, Does.Contain("mùa khác"));
                });
            }

            // Second prepared transaction appears -> subsequent recovery pass must update the card (not stay stale at 1).
            await using (await store.BeginPreparedCoinChangeAsync("p7_user2", new CoinBalances(20, 0, 0), gid2, SharedCoinGid.OperationLockKey(gid2)).ConfigureAwait(false))
            {
                var secondReport = await SharedCoinCoordinator.RecoverAsync(store, provider, "s9").ConfigureAwait(false);
                Assert.That(secondReport.OtherRealmFoundCount, Is.EqualTo(2));

                using var ctx = new BunitContext();
                var cut = ctx.Render<SharedCoinRecoveryCard>();
                Assert.That(cut.Markup, Does.Contain("2"));
                Assert.That(cut.Markup, Does.Contain("Other seasons / Mùa khác: 2"));
            }

            await store.RollbackPreparedAsync(gid1).ConfigureAwait(false);
        }

        await store.RollbackPreparedAsync(gid2).ConfigureAwait(false);
        var clearedReport = await SharedCoinCoordinator.RecoverAsync(store, provider, "s9").ConfigureAwait(false);
        Assert.That(clearedReport.OtherRealmFoundCount, Is.Zero);
        using var clearedCtx = new BunitContext();
        Assert.That(clearedCtx.Render<SharedCoinRecoveryCard>().Markup.Trim(), Is.Empty);
    }

    /// <summary>Verifies that <c>max_prepared_transactions = 0</c> renders the bilingual EN + VI danger alert on the admin card.</summary>
    [Test]
    public void PreparedTransactionsDisabledWarningRendersInEnAndVi()
    {
        SharedCoinRecoveryStatus.RecordPreparedTransactionsCheck(0);
        using var ctx = new BunitContext();
        var cut = ctx.Render<SharedCoinRecoveryCard>();
        var alert = cut.Find("[data-testid='prepared-tx-disabled-warning']");

        Assert.Multiple(() =>
        {
            Assert.That(alert.TextContent, Does.Contain("max_prepared_transactions = 0"));
            Assert.That(alert.TextContent, Does.Contain("two-phase commit is disabled"));
            Assert.That(alert.TextContent, Does.Contain("Giao dịch hai pha của PostgreSQL đang bị tắt"));
        });
    }

    private class ThrowingPersistenceProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException();
    }
}
