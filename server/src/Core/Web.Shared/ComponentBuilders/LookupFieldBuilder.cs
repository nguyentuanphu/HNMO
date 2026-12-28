// <copyright file="LookupFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Collections;
using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="LookupField{TObject}"/> for non-aggregate reference properties (§5.1.1).</summary>
public sealed class LookupFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
    {
        var type = propertyInfo.PropertyType;
        return type.IsClass
               && !type.IsArray
               && type != typeof(string)
               && !typeof(IEnumerable).IsAssignableFrom(type)
               && !propertyInfo.IsDefined(typeof(MemberOfAggregateAttribute), inherit: true);
    }

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
    {
        var componentType = typeof(LookupField<>).MakeGenericType(propertyInfo.PropertyType);
        return BuildGenericField(componentType, propertyInfo.PropertyType, model, propertyInfo, treeBuilder, currentIndex, notificationService);
    }
}
