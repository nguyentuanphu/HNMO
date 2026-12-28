// <copyright file="TimeZoneIdFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="TimeZoneIdField"/> for <c>TimeZoneId</c> string properties (§5.1.1).</summary>
public sealed class TimeZoneIdFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(string)
           && string.Equals(propertyInfo.Name, "TimeZoneId", StringComparison.Ordinal);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => BuildField<string, TimeZoneIdField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
