// <copyright file="ObjectCollectionFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ItemTable{TItem}"/> for collections of reference types (§5.1.1).</summary>
public sealed class ObjectCollectionFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => TryGetElementType(propertyInfo.PropertyType, out var elementType)
           && elementType!.IsClass
           && elementType != typeof(string);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
        TryGetElementType(propertyInfo.PropertyType, out var elementType);
#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex, typeof(ItemTable<>).MakeGenericType(elementType!));
        treeBuilder.AddAttribute(currentIndex + 1, nameof(ItemTable<object>.Items), propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex + 2, nameof(ItemTable<object>.Label), model.GetType().GetPropertyCaption(propertyInfo.Name));
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex + 3;
    }

    private static bool TryGetElementType(Type propertyType, out Type? elementType)
    {
        if (propertyType.IsGenericType)
        {
            var args = propertyType.GetGenericArguments();
            if (args.Length == 1 && typeof(IEnumerable<>).MakeGenericType(args[0]).IsAssignableFrom(propertyType))
            {
                elementType = args[0];
                return true;
            }
        }

        elementType = null;
        return false;
    }
}
