// <copyright file="ExitGateFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ExitGateField"/> for non-aggregate <see cref="ExitGate"/> properties (§5.1.1).</summary>
public sealed class ExitGateFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => typeof(ExitGate).IsAssignableFrom(propertyInfo.PropertyType)
           && !propertyInfo.IsDefined(typeof(MemberOfAggregateAttribute), inherit: true);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => BuildField<ExitGate?, ExitGateField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
