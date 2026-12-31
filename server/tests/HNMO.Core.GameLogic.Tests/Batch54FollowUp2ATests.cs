// <copyright file="Batch54FollowUp2ATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #54 Group 2 Follow-Up Track F2A (Items 8, 12, and 14).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54FollowUp2ATests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Resets shared static state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        SharedCoinRecoveryStatus.ResetForTests();
    }

    /// <summary>Restores shared static state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        SharedCoinRecoveryStatus.ResetForTests();
    }

    /// <summary>
    /// Item 8: Without a known load-time starting coin baseline, <see cref="SharedCoins.SaveAsync"/> refuses on both
    /// coordinated and non-coordinated stores instead of adopting the modified balance as baseline.
    /// </summary>
    /// <param name="coordinated">Whether the configured store implements <see cref="ICoordinatedSharedCoinStore"/>.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Item8_SharedCoinsRefusesWhenNoBaselineRecordedAsync(bool coordinated)
    {
        var world = new PlayerWorld();
        var inner = new InMemorySharedAccountStore();
        SharedAccountStore.Current = coordinated ? inner : new NonCoordinatedAdapter(inner);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        // Swap in a fresh account instance after Load() with modified coins -> no recorded load baseline.
        player.Account = new Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "nobase_user",
            LanguageIsoCode = "en",
            WCoinC = 999,
        };
        inner.UpsertAccount(new SharedAccount("nobase_user", "h", "s", "n@x.io", AccountState.Normal, "en", null, new CoinBalances(100, 0, 0)));

        var localSaves = 0;
        var saveResult = await SharedCoins.Instance.SaveAsync(player, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);

        var progressResult = await player.SaveProgressAsync().ConfigureAwait(false);
        var stored = await inner.FindAsync("nobase_user").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saveResult, Is.False);
            Assert.That(progressResult, Is.False);
            Assert.That(localSaves, Is.Zero);
            Assert.That(stored!.Coins.WCoinC, Is.EqualTo(100));
            Assert.That(world.Logger.Errors, Is.Not.Empty);
        });
        world.Logger.Errors.Clear();
    }

    /// <summary>
    /// Item 12: Repeated consecutive save conflicts notify the player in their language (English or Vietnamese)
    /// before disconnecting without saving, and expose the tracked task for shutdown awaiting.
    /// </summary>
    /// <param name="language">The player language code (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Item12_RepeatedConflictsSendLocalizedMessageBeforeDisconnectAsync(string language)
    {
        var world = new PlayerWorld();
        world.PersistenceContextProvider = ConflictProvider.Create();

        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Account!.LanguageIsoCode = language;
        player.Account = player.Account;
        views.TakeLog();

        for (var i = 0; i < PlayerPersistence.MaxConsecutiveConflicts; i++)
        {
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);
        }

        await player.PendingConflictDisconnectTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var log = views.TakeLog();
        var expectedFragment = language == "vi" ? "xung đột dữ liệu liên tiếp" : "repeated conflicts";

        Assert.Multiple(() =>
        {
            Assert.That(player.SavesDisabled, Is.True);
            Assert.That(player.DisconnectedWithoutSave, Is.True);
            Assert.That(player.LastSaveFailed, Is.True);
            Assert.That(log.Any(x => x.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", log));
        });
        world.Logger.Errors.Clear();
    }

    /// <summary>
    /// Item 14: <see cref="SharedCoinRecoveryStatus"/> surfaces PostgreSQL <c>max_prepared_transactions = 0</c> as a
    /// localized English and Vietnamese operator warning, and clears it once positive or unknown.
    /// </summary>
    [Test]
    public void Item14_PreparedTransactionsDisabledNoticeInEnAndVi()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.IsPreparedTransactionsDisabled, Is.False);
            Assert.That(SharedCoinRecoveryStatus.BuildPreparedTransactionsWarning(), Is.Null);
        });

        SharedCoinRecoveryStatus.RecordPreparedTransactionsCheck(0);
        var warning = SharedCoinRecoveryStatus.BuildPreparedTransactionsWarning();

        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.IsPreparedTransactionsDisabled, Is.True);
            Assert.That(SharedCoinRecoveryStatus.MaxPreparedTransactions, Is.Zero);
            Assert.That(warning, Is.Not.Null);
            Assert.That(warning!.Value.TextEn, Does.Contain("max_prepared_transactions = 0").And.Contain("disabled"));
            Assert.That(warning.Value.TextVi, Does.Contain("max_prepared_transactions = 0").And.Contain("đang bị tắt"));
        });

        SharedCoinRecoveryStatus.RecordPreparedTransactionsCheck(64);
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.IsPreparedTransactionsDisabled, Is.False);
            Assert.That(SharedCoinRecoveryStatus.MaxPreparedTransactions, Is.EqualTo(64));
            Assert.That(SharedCoinRecoveryStatus.BuildPreparedTransactionsWarning(), Is.Null);
        });

        SharedCoinRecoveryStatus.RecordPreparedTransactionsCheck(null);
        Assert.Multiple(() =>
        {
            Assert.That(SharedCoinRecoveryStatus.MaxPreparedTransactions, Is.Null);
            Assert.That(SharedCoinRecoveryStatus.BuildPreparedTransactionsWarning(), Is.Null);
        });
    }

    private sealed class NonCoordinatedAdapter(InMemorySharedAccountStore inner) : ISharedAccountStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => inner.AddCoinsAndReportAsync(loginName, change, cancellationToken);

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
            => inner.ApplyPendingGrantsAsync(loginName, nowUtc, cancellationToken);
    }

    private class ConflictProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;

        public static IPersistenceContextProvider Create()
        {
            var proxy = DispatchProxy.Create<IPersistenceContextProvider, ConflictProvider>();
            ((ConflictProvider)(object)proxy)._inner = new InMemoryPersistenceContextProvider();
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                return ConflictContext.Wrap((IPlayerContext)targetMethod.Invoke(this._inner, args)!);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class ConflictContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;

        public static IPlayerContext Wrap(IPlayerContext inner)
        {
            var proxy = DispatchProxy.Create<IPlayerContext, ConflictContext>();
            ((ConflictContext)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                throw new PersistenceConflictException("Simulated concurrent modification.");
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
