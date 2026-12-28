// <copyright file="FlagsEnumFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="FlagsEnumField{TEnum}"/> for <c>[Flags]</c> enum properties (§5.1.1).</summary>
public sealed class FlagsEnumFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType.IsEnum && propertyInfo.PropertyType.IsDefined(typeof(FlagsAttribute), inherit: false);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
        var componentType = typeof(FlagsEnumField<>).MakeGenericType(propertyInfo.PropertyType);
        return BuildGenericField(componentType, propertyInfo.PropertyType, model, propertyInfo, treeBuilder, currentIndex, notificationService);
    }
}
