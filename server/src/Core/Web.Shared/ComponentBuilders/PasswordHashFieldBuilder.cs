// <copyright file="PasswordHashFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="PasswordHashField"/> for <c>PasswordHash</c> string properties (§5.1.1).</summary>
public sealed class PasswordHashFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(string)
           && string.Equals(propertyInfo.Name, "PasswordHash", StringComparison.Ordinal);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => BuildField<string, PasswordHashField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
