// <copyright file="ItemStorageFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ItemStorageField"/> for <see cref="ItemStorage"/> properties (§5.1.1).</summary>
public sealed class ItemStorageFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => typeof(ItemStorage).IsAssignableFrom(propertyInfo.PropertyType);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => BuildField<ItemStorage?, ItemStorageField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
