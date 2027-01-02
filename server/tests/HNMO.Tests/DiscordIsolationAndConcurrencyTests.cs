// <copyright file="DiscordIsolationAndConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Discord;
using HNMO.Discord.ChatBridge;
using HNMO.GameLogic;
using HNMO.GameLogic.AccountLinking;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Fail-first concurrency and isolation tests for Commit 3 <see cref="HNMO.Discord"/> fixes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DiscordIsolationAndConcurrencyTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Verifies that concurrent <see cref="DiscordMessageQueue.Enqueue"/> and <see cref="DiscordMessageQueue.DisposeAsync"/>
    /// never throw <see cref="ObjectDisposedException"/> or leave a faulted/unawaited background worker.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DiscordMessageQueue_ConcurrentEnqueueAndDispose_NeverThrowsOrLeaksFaultedWorkerAsync()
    {
        var trackedWorkers = new HashSet<Task>();
        var unobserved = new List<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (sender is not Task task)
            {
                return;
            }

            lock (trackedWorkers)
            {
                if (!trackedWorkers.Contains(task))
                {
                    return;
                }
            }

            lock (unobserved)
            {
                unobserved.Add(e.Exception);
            }

            e.SetObserved();
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var workerField = typeof(DiscordMessageQueue).GetField("_worker", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var embed = new DiscordEmbed("t", "d", 0, DateTime.UtcNow, null);

            for (var round = 0; round < 150; round++)
            {
                var messenger = new Mock<IDiscordMessenger>();
                messenger.Setup(m => m.SendAsync(It.IsAny<ulong>(), It.IsAny<IReadOnlyList<DiscordEmbed>>(), It.IsAny<CancellationToken>()))
                    .Returns(Task.CompletedTask);
                var sender = new DiscordBotChannelSender(1234UL, messenger.Object, NullLogger.Instance, 16);

                using var ready = new Barrier(2);
                var enqueueError = default(Exception);
                var enqueueTask = Task.Run(() =>
                {
                    ready.SignalAndWait();
                    try
                    {
                        for (var j = 0; j < 4; j++)
                        {
                            sender.Enqueue(embed);
                        }
                    }
                    catch (Exception ex)
                    {
                        enqueueError = ex;
                    }
                });

                var disposeTask = Task.Run(async () =>
                {
                    ready.SignalAndWait();
                    await sender.DisposeAsync().ConfigureAwait(false);
                });

                await Task.WhenAll(enqueueTask, disposeTask).WaitAsync(TestTimeout).ConfigureAwait(false);
                Assert.That(enqueueError, Is.Null, $"Round {round}: concurrent Enqueue threw {enqueueError?.GetType().Name}.");

                var worker = (Task?)workerField.GetValue(sender);
                if (worker is not null)
                {
                    lock (trackedWorkers)
                    {
                        trackedWorkers.Add(worker);
                    }

                    await Task.WhenAny(worker, Task.Delay(250)).ConfigureAwait(false);
                    Assert.That(worker.IsCompleted, Is.True, $"Round {round}: worker task remained unawaited after DisposeAsync.");
                    Assert.That(worker.IsFaulted, Is.False, $"Round {round}: worker faulted with {worker.Exception?.InnerException?.GetType().Name}.");
                }
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            lock (unobserved)
            {
                Assert.That(unobserved, Is.Empty);
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    /// <summary>
    /// Verifies that concurrent <see cref="DiscordChatQueue.Enqueue"/> and <see cref="DiscordChatQueue.DisposeAsync"/>
    /// never throw <see cref="ObjectDisposedException"/> or leave a faulted/unawaited worker.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DiscordChatQueue_ConcurrentEnqueueAndDispose_NeverThrowsOrLeaksFaultedWorkerAsync()
    {
        var workerField = typeof(DiscordChatQueue).GetField("_worker", BindingFlags.Instance | BindingFlags.NonPublic)!;

        for (var round = 0; round < 150; round++)
        {
            var messenger = new Mock<IDiscordChatMessenger>();
            messenger.Setup(m => m.SendTextAsync(It.IsAny<ulong>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var queue = new DiscordChatQueue(1234UL, messenger.Object, NullLogger.Instance, 16);

            using var ready = new Barrier(2);
            var enqueueError = default(Exception);
            var enqueueTask = Task.Run(() =>
            {
                ready.SignalAndWait();
                try
                {
                    for (var j = 0; j < 4; j++)
                    {
                        queue.Enqueue($"msg-{j}");
                    }
                }
                catch (Exception ex)
                {
                    enqueueError = ex;
                }
            });

            var disposeTask = Task.Run(async () =>
            {
                ready.SignalAndWait();
                await queue.DisposeAsync().ConfigureAwait(false);
            });

            await Task.WhenAll(enqueueTask, disposeTask).WaitAsync(TestTimeout).ConfigureAwait(false);
            Assert.That(enqueueError, Is.Null, $"Round {round}: concurrent Enqueue threw {enqueueError?.GetType().Name}.");

            var worker = (Task?)workerField.GetValue(queue);
            if (worker is not null)
            {
                await Task.WhenAny(worker, Task.Delay(250)).ConfigureAwait(false);
                Assert.That(worker.IsCompleted, Is.True, $"Round {round}: worker task remained unawaited after DisposeAsync.");
                Assert.That(worker.IsFaulted, Is.False, $"Round {round}: worker faulted with {worker.Exception?.InnerException?.GetType().Name}.");
            }
        }
    }

    /// <summary>
    /// Verifies that concurrent calls to <see cref="DiscordGameDataProvider.GetRankingAsync"/> synchronize access to
    /// the ranking cache so persistence is queried at most once instead of racing across threads.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DiscordGameDataProvider_ConcurrentGetRanking_SynchronizesCacheRefreshAsync()
    {
        var rankingDbCalls = 0;
        var playerContextMock = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContextMock
            .Setup(c => c.GetCharacterRankingAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                Interlocked.Increment(ref rankingDbCalls);
                await Task.Delay(40).ConfigureAwait(false);
                return (IReadOnlyList<CharacterSummary>)
                [
                    new CharacterSummary("Hero", "Dark Knight", 400, 10, 5),
                ];
            });

        var persistence = LoginTestSetup.CreatePersistence(playerContextMock.Object);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var dataProvider = new DiscordGameDataProvider(
            serverProvider.Object,
            persistence,
            new Mock<IFriendServer>().Object,
            new Mock<IGuildServer>().Object,
            new PlugInManager(null, NullLoggerFactory.Instance, null, null),
            () => TimeZoneInfo.Utc);

        var callers = Enumerable.Range(0, 12)
            .Select(_ => dataProvider.GetRankingAsync(10).AsTask())
            .ToArray();
        var results = await Task.WhenAll(callers).WaitAsync(TestTimeout).ConfigureAwait(false);

        Assert.That(results.All(r => r.Count == 1 && r[0].Name == "Hero"), Is.True);
        Assert.That(Volatile.Read(ref rankingDbCalls), Is.EqualTo(1), "Ranking cache refresh must be serialized so concurrent callers don't stampede DB.");
    }

    /// <summary>
    /// Verifies that <see cref="DiscordStatusFormatter"/>, <see cref="DiscordMessageFormatter"/>, and
    /// <see cref="GuildChatBindingStore"/> isolate secondary seasons (<c>s9</c>, <c>arena</c>) from Season 6.3.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task SecondarySeasons_StatusFormatterMessageFooterAndBindingStore_IsolateFromSeasonSixAsync()
    {
        var s6Status = new DiscordStatusFormatter(CultureInfo.InvariantCulture, HnmoSeasonInstance.SeasonSix);
        var s9Status = new DiscordStatusFormatter(CultureInfo.InvariantCulture, HnmoSeasonInstance.SeasonNine);
        var arenaStatus = new DiscordStatusFormatter(CultureInfo.InvariantCulture, HnmoSeasonInstance.Arena);

        var statuses = new[] { new GameServerStatus(0, "Server 0", true, 5, 100) };
        Assert.That(s9Status.StatusTitle, Does.Contain("[S9]").And.Not.EqualTo(s6Status.StatusTitle));
        Assert.That(arenaStatus.StatusTitle, Does.Contain("[Arena]").And.Not.EqualTo(s6Status.StatusTitle).And.Not.EqualTo(s9Status.StatusTitle));
        Assert.That(s9Status.CreatePresence(statuses), Does.Contain("[S9]"));
        Assert.That(arenaStatus.CreatePresence(statuses), Does.Contain("[Arena]"));
        Assert.That(s6Status.CreatePresence(statuses), Does.Not.Contain("[S9]").And.Not.Contain("[Arena]"));

        var s6Msg = new DiscordMessageFormatter(CultureInfo.InvariantCulture, id => $"GS-{id}", _ => ValueTask.FromResult<string?>("Guild"), HnmoSeasonInstance.SeasonSix);
        var s9Msg = new DiscordMessageFormatter(CultureInfo.InvariantCulture, id => $"GS-{id}", _ => ValueTask.FromResult<string?>("Guild"), HnmoSeasonInstance.SeasonNine);
        var bossEvt = new BossKilledEvent(1, DateTime.UtcNow, "Kundun", "Hero", "Lorencia");
        var s6Formatted = await s6Msg.FormatAsync(bossEvt).ConfigureAwait(false);
        var s9Formatted = await s9Msg.FormatAsync(bossEvt).ConfigureAwait(false);
        Assert.That(s6Formatted?.Embed.Footer, Is.Not.Null.And.Not.Contains("[S9]"));
        Assert.That(s9Formatted?.Embed.Footer, Does.Contain("[S9]"));

        var persistence = new InMemoryPersistenceContextProvider();
        var s6Store = new GuildChatBindingStore(() => persistence.CreateNewPlayerContext(new DataModel.Configuration.GameConfiguration()), HnmoSeasonInstance.SeasonSix);
        var s9Store = new GuildChatBindingStore(() => persistence.CreateNewPlayerContext(new DataModel.Configuration.GameConfiguration()), HnmoSeasonInstance.SeasonNine);
        var s6Guild = Guid.NewGuid();
        var s9Guild = Guid.NewGuid();
        await s6Store.SetAsync(s6Guild, GuildChatScope.Guild, 1UL, 101UL, true, "Master6", DateTime.UtcNow).ConfigureAwait(false);
        await s9Store.SetAsync(s9Guild, GuildChatScope.Guild, 1UL, 102UL, true, "Master9", DateTime.UtcNow).ConfigureAwait(false);

        await s6Store.ReloadAsync().ConfigureAwait(false);
        await s9Store.ReloadAsync().ConfigureAwait(false);

        Assert.That(s6Store.Bindings.Select(b => b.GuildId), Is.EqualTo(new[] { s6Guild }));
        Assert.That(s9Store.Bindings.Select(b => b.GuildId), Is.EqualTo(new[] { s9Guild }));
    }

    /// <summary>
    /// Verifies that <see cref="DiscordChatBridge.RemoveBindingsAsync"/> and
    /// <see cref="DiscordChatBridge.ReloadBindingsAsync"/> synchronize safely under <c>_bindingLock</c>.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DiscordChatBridge_RemoveAndReloadBindings_SynchronizeSafelyAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var store = new GuildChatBindingStore(() => persistence.CreateNewPlayerContext(new DataModel.Configuration.GameConfiguration()), HnmoSeasonInstance.SeasonSix);
        var guildId = Guid.NewGuid();
        await store.SetAsync(guildId, GuildChatScope.Guild, 10UL, 200UL, false, "Leader", DateTime.UtcNow).ConfigureAwait(false);

        var bridge = new DiscordChatBridge(
            new DiscordChatBridgeSettings(),
            store,
            new AccountLinkService(() => persistence.CreateNewPlayerContext(new DataModel.Configuration.GameConfiguration())),
            new Mock<IGuildServer>().Object,
            () => persistence.CreateNewPlayerContext(new DataModel.Configuration.GameConfiguration()),
            () => persistence.CreateNewGuildContext(),
            () => null,
            NullLogger<DiscordChatBridge>.Instance);

        await bridge.ReloadBindingsAsync().ConfigureAwait(false);
        Assert.That(store.GetByChannel(200UL), Is.Not.Null);

        var removed = await bridge.RemoveBindingsAsync(200UL, null).ConfigureAwait(false);
        Assert.That(removed, Is.EqualTo(1));
        Assert.That(store.GetByChannel(200UL), Is.Null);
    }
}
