// <copyright file="EmbeddedFormFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Collections;
using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds embedded form fields for <c>[MemberOfAggregate]</c> reference properties (§5.1.1).</summary>
public sealed class EmbeddedFormFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
    {
        var type = propertyInfo.PropertyType;
        return type.IsClass
               && !type.IsArray
               && type != typeof(string)
               && !typeof(IEnumerable).IsAssignableFrom(type)
               && propertyInfo.IsDefined(typeof(MemberOfAggregateAttribute), inherit: true);
    }

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
        var componentType = typeof(LookupField<>).MakeGenericType(propertyInfo.PropertyType);
        return BuildGenericField(componentType, propertyInfo.PropertyType, model, propertyInfo, treeBuilder, currentIndex, notificationService);
    }
}
