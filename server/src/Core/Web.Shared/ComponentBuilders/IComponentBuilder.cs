// <copyright file="IComponentBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds Blazor form input components for reflected model properties (§2.1.2).</summary>
public interface IComponentBuilder
{
    /// <summary>Returns whether this builder handles <paramref name="propertyInfo"/>.</summary>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <returns><c>true</c> if supported.</returns>
    bool CanBuildComponent(PropertyInfo propertyInfo);

    /// <summary>Appends the component render tree fragment for <paramref name="propertyInfo"/>.</summary>
    /// <param name="model">The bound model instance.</param>
    /// <param name="propertyInfo">The property metadata.</param>
    /// <param name="treeBuilder">The Blazor render tree builder.</param>
    /// <param name="currentIndex">The starting sequence index.</param>
    /// <param name="notificationService">The change notification service.</param>
    /// <returns>The next sequence index.</returns>
    int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService);
}
