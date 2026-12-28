// <copyright file="SkillListFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ItemTable{TItem}"/> for <see cref="SkillEntry"/> collections (§5.1.1).</summary>
public sealed class SkillListFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => typeof(ICollection<SkillEntry>).IsAssignableFrom(propertyInfo.PropertyType);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex, typeof(ItemTable<SkillEntry>));
        treeBuilder.AddAttribute(currentIndex + 1, nameof(ItemTable<SkillEntry>.Items), propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex + 2, nameof(ItemTable<SkillEntry>.Label), model.GetType().GetPropertyCaption(propertyInfo.Name));
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex + 3;
    }
}
