// <copyright file="GameServerSelectionFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds server-selection field for <see cref="IList{Byte}"/> on <see cref="PeriodicTaskConfiguration"/> (§5.1.1).</summary>
public sealed class GameServerSelectionFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => typeof(IList<byte>).IsAssignableFrom(propertyInfo.PropertyType)
           && typeof(PeriodicTaskConfiguration).IsAssignableFrom(propertyInfo.DeclaringType);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex, typeof(ValueTable<byte>));
        treeBuilder.AddAttribute(currentIndex + 1, nameof(ValueTable<byte>.Values), propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex + 2, nameof(ValueTable<byte>.Label), model.GetType().GetPropertyCaption(propertyInfo.Name));
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex + 3;
    }
}
