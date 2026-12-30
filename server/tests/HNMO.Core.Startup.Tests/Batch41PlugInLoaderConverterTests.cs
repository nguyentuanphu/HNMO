// <copyright file="Batch41PlugInLoaderConverterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Startup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Verifies <see cref="PlugInLoader"/> registers <see cref="LocalizedStringJsonConverter"/> idempotently.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch41PlugInLoaderConverterTests
{
    /// <summary>Verifies <see cref="PlugInLoader.CreateManager"/> and <see cref="PlugInLoader.LoadAsync"/> ensure <see cref="LocalizedStringJsonConverter"/> is registered exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInLoaderRegistersLocalizedStringJsonConverterIdempotentlyAsync()
    {
        var previous = JsonConverterRegistry.Converters.ToArray();
        try
        {
            JsonConverterRegistry.ClearConverters();
            var services = new ServiceCollection().BuildServiceProvider();
            var source = new EmptyGameConfigSource();
            var extensions = new NoOpExtensions();

            var manager1 = PlugInLoader.CreateManager(services, source, NullLoggerFactory.Instance, extensions);
            _ = PlugInLoader.CreateManager(services, source, NullLoggerFactory.Instance, extensions);
            Assert.That(JsonConverterRegistry.Converters.Count(c => c is LocalizedStringJsonConverter), Is.EqualTo(1));

            // Plain-string 1.0.9 LocalizedString fields deserialize through PlugInConfiguration.GetConfiguration.
            var cfg = new PlugInConfiguration { CustomConfiguration = """{"StartMessage":"Blood Castle starts soon"}""" }
                .GetConfiguration<BloodCastleStartConfiguration>();
            Assert.That(cfg?.StartMessage.Value, Is.EqualTo("Blood Castle starts soon"));

            // If cleared, LoadAsync ensures the converter is registered again.
            JsonConverterRegistry.ClearConverters();
            var loader = new PlugInLoader(manager1, source, NullLogger<PlugInLoader>.Instance);
            await loader.LoadAsync().ConfigureAwait(false);
            Assert.That(JsonConverterRegistry.Converters.Count(c => c is LocalizedStringJsonConverter), Is.EqualTo(1));
        }
        finally
        {
            JsonConverterRegistry.ClearConverters();
            foreach (var converter in previous)
            {
                JsonConverterRegistry.RegisterConverter(converter);
            }
        }
    }

    private sealed class NoOpExtensions : HostExtensions
    {
        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }
    }

    private sealed class EmptyGameConfigSource : IDataSource<GameConfiguration>
    {
        private readonly GameConfiguration _owner = new HNMO.Persistence.BasicModel.GameConfiguration();

        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._owner);

        async ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
            => await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false);

        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public bool IsSupporting(Type type) => false;

        public IEnumerable GetAll(Type type) => Array.Empty<object>();

        public IEnumerable<T> GetAll<T>() => [];

        public object? Get(Guid id) => null;

        public ValueTask DiscardChangesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ForceDiscardChangesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask InvalidateAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Dispose()
        {
        }
    }
}
