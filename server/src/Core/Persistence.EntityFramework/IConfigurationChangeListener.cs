// <copyright file="IConfigurationChangeListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Is told about changes of the configuration after they were stored.</summary>
/// <remarks>Unconfirmed: the parameters. The spec has only the names.</remarks>
public interface IConfigurationChangeListener
{
    /// <summary>An object was changed.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The object.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration);

    /// <summary>An object was added.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The object.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration);

    /// <summary>An object was removed.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationRemovedAsync(Type type, Guid id);
}
