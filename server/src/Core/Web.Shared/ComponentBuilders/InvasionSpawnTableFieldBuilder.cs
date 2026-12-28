// <copyright file="InvasionSpawnTableFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ItemTable{TItem}"/> for <see cref="IList{InvasionSpawnConfiguration}"/> (§5.1.1).</summary>
public sealed class InvasionSpawnTableFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => typeof(IList<InvasionSpawnConfiguration>).IsAssignableFrom(propertyInfo.PropertyType);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex, typeof(ItemTable<InvasionSpawnConfiguration>));
        treeBuilder.AddAttribute(currentIndex + 1, nameof(ItemTable<InvasionSpawnConfiguration>.Items), propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex + 2, nameof(ItemTable<InvasionSpawnConfiguration>.Label), model.GetType().GetPropertyCaption(propertyInfo.Name));
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex + 3;
    }
}
