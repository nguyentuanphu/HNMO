// <copyright file="ChangePublisherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Tests that a save tells about the configuration (INM-09, section 4.3).</summary>
[TestFixture]
internal class ChangePublisherTests
{
    /// <summary>INM-09: a context for a type publishes the objects of this type.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm09TypedContextPublishesItsTypeAsync()
    {
        var publisher = new Publisher();
        var provider = new InMemoryPersistenceContextProvider(publisher);
        using var context = provider.CreateNewTypedContext(typeof(GameServerConfiguration), useCache: true);
        var configuration = context.CreateNew<GameServerConfiguration>();
        Assert.That(publisher.Calls, Is.Empty);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(publisher.Calls, Is.EqualTo(new[] { (typeof(GameServerConfiguration), configuration.GetId(), (object)configuration) }));
    }

    /// <summary>Other contexts publish each plug-in configuration with each save, changed or not.</summary>
    /// <param name="withConfiguration">If set to <c>true</c>, the context belongs to a configuration.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PlugInConfigurationsArePublishedAsync(bool withConfiguration)
    {
        var publisher = new Publisher();
        var provider = new InMemoryPersistenceContextProvider { ChangePublisher = publisher };
        using var context = withConfiguration ? provider.CreateNewContext(new BasicModel.GameConfiguration()) : provider.CreateNewContext();
        context.CreateNew<GameServerConfiguration>();
        var first = context.CreateNew<PlugInConfiguration>();
        var second = context.CreateNew<PlugInConfiguration>();
        await context.SaveChangesAsync().ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(publisher.Calls.Select(x => x.Object), Is.EqualTo(new[] { first, second, first, second }));
        Assert.That(publisher.Calls.Select(x => x.Type), Has.All.EqualTo(typeof(PlugInConfiguration)));
    }

    /// <summary>The contexts of the configuration and of a trade publish nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherContextsPublishNothingAsync()
    {
        var publisher = new Publisher();
        var provider = new InMemoryPersistenceContextProvider(publisher);
        using var trade = provider.CreateNewTradeContext();
        using var configuration = provider.CreateNewConfigurationContext();
        trade.CreateNew<PlugInConfiguration>();
        await trade.SaveChangesAsync().ConfigureAwait(false);
        await configuration.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(publisher.Calls, Is.Empty);
    }

    /// <summary>An error of the publisher doesn't reach the one who saves, whether it comes at once or later.</summary>
    /// <param name="later">If set to <c>true</c>, the error comes later.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ErrorOfThePublisherIsIgnoredAsync(bool later)
    {
        var publisher = new Publisher { Error = later ? () => Task.FromException(new InvalidOperationException()) : () => throw new InvalidOperationException() };
        var provider = new InMemoryPersistenceContextProvider(publisher);
        using var context = provider.CreateNewContext();
        context.CreateNew<PlugInConfiguration>();
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(publisher.Calls, Has.Count.EqualTo(1));
    }

    private sealed class Publisher : IConfigurationChangePublisher
    {
        public List<(Type Type, Guid Id, object Object)> Calls { get; } = [];

        public Func<Task> Error { get; init; } = () => Task.CompletedTask;

        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration)
        {
            this.Calls.Add((type, id, configuration));
            return this.Error();
        }

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => throw new NotSupportedException();

        public Task ConfigurationRemovedAsync(Type type, Guid id) => throw new NotSupportedException();
    }
}
