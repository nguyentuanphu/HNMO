// <copyright file="IConfigurationChangePublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Is told about changes of the configuration, so that running servers can take them over.</summary>
public interface IConfigurationChangePublisher
{
    /// <summary>Gets a publisher which does nothing.</summary>
    static IConfigurationChangePublisher None { get; } = new NoPublisher();

    /// <summary>Publishes that an object was changed.</summary>
    /// <param name="type">The type of the object.</param>
    /// <param name="id">The identifier of the object.</param>
    /// <param name="configuration">The object.</param>
    /// <returns>The task.</returns>
    Task ConfigurationChangedAsync(Type type, Guid id, object configuration);

    /// <summary>Publishes that an object was added.</summary>
    /// <param name="type">The type of the object.</param>
    /// <param name="id">The identifier of the object.</param>
    /// <param name="configuration">The object.</param>
    /// <returns>The task.</returns>
    Task ConfigurationAddedAsync(Type type, Guid id, object configuration);

    /// <summary>Publishes that an object was removed.</summary>
    /// <param name="type">The type of the object.</param>
    /// <param name="id">The identifier of the object.</param>
    /// <returns>The task.</returns>
    Task ConfigurationRemovedAsync(Type type, Guid id);

    private sealed class NoPublisher : IConfigurationChangePublisher
    {
        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration) => Task.CompletedTask;

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => Task.CompletedTask;

        public Task ConfigurationRemovedAsync(Type type, Guid id) => Task.CompletedTask;
    }
}
