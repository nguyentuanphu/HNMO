// <copyright file="ConfigurationChangeListenerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using Moq;

/// <summary>Tests for <see cref="ConfigurationChangeListener"/>.</summary>
[TestFixture]
public sealed class ConfigurationChangeListenerTests
{
    /// <summary>
    /// Removing a configuration entity when no <see cref="GameConfiguration"/> row exists must return early
    /// (matching <see cref="ConfigurationChangeListener.ConfigurationAddedAsync"/>) instead of throwing
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConfigurationRemovedAsync_EmptyGameConfiguration_ReturnsEarlyWithoutThrowingAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var publisher = new Mock<IConfigurationChangePublisher>(MockBehavior.Strict);
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => provider), publisher.Object);

        await listener.ConfigurationRemovedAsync(typeof(ItemDefinition), Guid.NewGuid(), Guid.NewGuid(), null).ConfigureAwait(false);

        publisher.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Positive control: when a <see cref="GameConfiguration"/> exists,
    /// <see cref="ConfigurationChangeListener.ConfigurationRemovedAsync"/> notifies the publisher.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConfigurationRemovedAsync_ExistingGameConfiguration_NotifiesPublisherAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var id = Guid.NewGuid();
        var publisher = new Mock<IConfigurationChangePublisher>();
        publisher.Setup(p => p.ConfigurationRemovedAsync(typeof(ItemDefinition), id)).Returns(Task.CompletedTask);
        var listener = new ConfigurationChangeListener(new Lazy<IPersistenceContextProvider>(() => provider), publisher.Object);

        await listener.ConfigurationRemovedAsync(typeof(ItemDefinition), id, null, null).ConfigureAwait(false);

        publisher.Verify(p => p.ConfigurationRemovedAsync(typeof(ItemDefinition), id), Times.Once);
    }
}
