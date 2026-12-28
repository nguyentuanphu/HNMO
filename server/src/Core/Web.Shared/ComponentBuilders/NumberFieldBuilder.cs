// <copyright file="NumberFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Numerics;
using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="NumberField{TNumber}"/> for <typeparamref name="TNumber"/> properties (§5.1.1).</summary>
/// <typeparam name="TNumber">The numeric type.</typeparam>
public sealed class NumberFieldBuilder<TNumber> : BaseComponentBuilder
    where TNumber : struct, INumber<TNumber>
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(TNumber) || propertyInfo.PropertyType == typeof(TNumber?);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => propertyInfo.PropertyType == typeof(TNumber?)
            ? BuildField<TNumber?, NullableNumberField<TNumber>>(model, propertyInfo, treeBuilder, currentIndex, notificationService)
            : BuildField<TNumber, NumberField<TNumber>>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
