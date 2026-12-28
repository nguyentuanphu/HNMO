// <copyright file="ValueListFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ValueTable{TValue}"/> for <see cref="IList{T}"/> of parsable structs (§5.1.1).</summary>
public sealed class ValueListFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => TryGetParsableStructType(propertyInfo.PropertyType, out _);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
        TryGetParsableStructType(propertyInfo.PropertyType, out var valueType);
#pragma warning disable ASP0006
        treeBuilder.OpenComponent(currentIndex, typeof(ValueTable<>).MakeGenericType(valueType!));
        treeBuilder.AddAttribute(currentIndex + 1, nameof(ValueTable<int>.Values), propertyInfo.GetValue(model));
        treeBuilder.AddAttribute(currentIndex + 2, nameof(ValueTable<int>.Label), model.GetType().GetPropertyCaption(propertyInfo.Name));
        treeBuilder.CloseComponent();
#pragma warning restore ASP0006
        return currentIndex + 3;
    }

    private static bool TryGetParsableStructType(Type propertyType, out Type? valueType)
    {
        if (propertyType.IsGenericType)
        {
            var args = propertyType.GetGenericArguments();
            if (args.Length == 1
                && args[0].IsValueType
                && typeof(IList<>).MakeGenericType(args[0]).IsAssignableFrom(propertyType)
                && typeof(IParsable<>).MakeGenericType(args[0]).IsAssignableFrom(args[0]))
            {
                valueType = args[0];
                return true;
            }
        }

        valueType = null;
        return false;
    }
}
