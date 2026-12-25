// <copyright file="IConfigurationChangeListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Is told about changes of the configuration after they were stored.</summary>
public interface IConfigurationChangeListener
{
    /// <summary>An object was changed.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The object.</param>
    /// <param name="parent">The object which has it in a list, if it's known.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent);

    /// <summary>An object was added.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="configuration">The object.</param>
    /// <param name="parent">The object which has it in a list, if it's known.</param>
    /// <param name="parentCollectionNavigation">The list.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, INavigationBase? parentCollectionNavigation);

    /// <summary>An object was removed.</summary>
    /// <param name="type">The stored type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="parent">The object which has it in a list, if it's known.</param>
    /// <param name="parentCollectionNavigation">The list.</param>
    /// <returns>The task.</returns>
    ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, INavigationBase? parentCollectionNavigation);
}
