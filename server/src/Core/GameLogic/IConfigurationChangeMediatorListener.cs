// <copyright file="IConfigurationChangeMediatorListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Is told about every change of the stored configuration.</summary>
public interface IConfigurationChangeMediatorListener
{
    /// <summary>Is called after a configuration has changed.</summary>
    /// <param name="type">The type of the configuration.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The configuration with the new values.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration);

    /// <summary>Is called after a configuration was added.</summary>
    /// <param name="type">The type of the configuration.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The new configuration.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration);

    /// <summary>Is called after a configuration was removed.</summary>
    /// <param name="type">The type of the configuration.</param>
    /// <param name="id">The identifier.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationRemovedAsync(Type type, Guid id);
}
