// <copyright file="ShortFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ShortField"/> for <see cref="short"/> properties (§5.1.1).</summary>
public sealed class ShortFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(short) || propertyInfo.PropertyType == typeof(short?);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => propertyInfo.PropertyType == typeof(short?)
            ? BuildField<short?, NullableShortField>(model, propertyInfo, treeBuilder, currentIndex, notificationService)
            : BuildField<short, ShortField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
