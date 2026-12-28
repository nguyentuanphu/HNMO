// <copyright file="LocalizedStringFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Interfaces;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="LocalizedStringField"/> for <see cref="LocalizedString"/> properties (§5.1.1).</summary>
public sealed class LocalizedStringFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(LocalizedString);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => BuildField<LocalizedString, LocalizedStringField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
