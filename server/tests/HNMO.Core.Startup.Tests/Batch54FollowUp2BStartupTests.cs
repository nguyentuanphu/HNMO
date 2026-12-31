// <copyright file="Batch54FollowUp2BStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Startup DI tests for Batch #54 Group 2 follow-up Track F2B (Item 10).</summary>
[TestFixture]
internal sealed class Batch54FollowUp2BStartupTests
{
    /// <summary>Resets <see cref="ItemTraceRegistry"/> after each test.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>Item 10: <see cref="RealmServices.AddRealm"/> registers a <see cref="FilePendingItemOriginOutbox"/> and configures <see cref="ItemTraceRegistry.Outbox"/> in non-demo mode.</summary>
    [Test]
    public void Item10_RealmServicesRegistersAndConfiguresPendingItemOriginOutbox()
    {
        ItemTraceRegistry.ResetForTests();
        var config = new ConfigurationBuilder().Build();
        var options = new StartupOptions([], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), [], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        var outbox = sp.GetRequiredService<IPendingItemOriginOutbox>();

        Assert.Multiple(() =>
        {
            Assert.That(outbox, Is.InstanceOf<FilePendingItemOriginOutbox>());
            Assert.That(ItemTraceRegistry.Outbox, Is.SameAs(outbox));
        });
    }

    /// <summary>Item 10: <see cref="RealmHost.ConfigureAndFlushItemOriginsAsync"/> configures any DI-registered <see cref="IItemTraceStore"/> before flushing staged batches at boot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item10_RealmHostConfiguresStoreAndFlushesOutboxBeforeStartAsync()
    {
        ItemTraceRegistry.ResetForTests();
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-boot-outbox-{Guid.NewGuid():N}.json");
        try
        {
            var outbox = new FilePendingItemOriginOutbox(tempPath);
            var origin = new ItemOriginRecord(
                Serial: Guid.NewGuid(),
                SourceKind: "mix",
                SourceDetail: "boot",
                MapName: "Lorencia",
                MonsterName: null,
                AdminUser: null,
                GiftId: null,
                Reason: "craft",
                OwnerAccount: "alice",
                OwnerCharacter: "Hero",
                CreatedAtUtc: DateTimeOffset.UtcNow,
                Group: 12,
                Number: 15,
                Level: 0,
                ItemName: "Jewel of Chaos");
            await outbox.StageAsync(Guid.NewGuid(), [origin], System.Threading.CancellationToken.None).ConfigureAwait(false);

            var traceStore = new RecordingTraceStore();
            var services = new ServiceCollection()
                .AddSingleton<IPendingItemOriginOutbox>(outbox)
                .AddSingleton<IItemTraceStore>(traceStore)
                .BuildServiceProvider();
            ItemTraceRegistry.ConfigureOutbox(outbox);

            var flushed = await RealmHost.ConfigureAndFlushItemOriginsAsync(services, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, System.Threading.CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ItemTraceRegistry.Store, Is.SameAs(traceStore));
                Assert.That(flushed, Is.EqualTo(1));
                Assert.That(traceStore.Origins, Has.Count.EqualTo(1));
            });
        }
        finally
        {
            if (System.IO.File.Exists(tempPath))
            {
                System.IO.File.Delete(tempPath);
            }
        }
    }

    private sealed class RecordingTraceStore : IItemTraceStore
    {
        public List<ItemOriginRecord> Origins { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, System.Threading.CancellationToken cancellationToken = default)
        {
            this.Origins.AddRange(origins);
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, System.Threading.CancellationToken cancellationToken)
            => Task.FromResult<ItemOriginRecord?>(null);

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, System.Threading.CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, System.Threading.CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, System.Threading.CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
    }
}
