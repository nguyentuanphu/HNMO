// <copyright file="ByteFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Builds <see cref="ByteField"/> for <see cref="byte"/> properties (§5.1.1).</summary>
public sealed class ByteFieldBuilder : BaseComponentBuilder
{
    /// <inheritdoc />
    public override bool CanBuildComponent(PropertyInfo propertyInfo)
        => propertyInfo.PropertyType == typeof(byte) || propertyInfo.PropertyType == typeof(byte?);

    /// <inheritdoc />
    public override int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder treeBuilder, int currentIndex, IChangeNotificationService notificationService)
        => propertyInfo.PropertyType == typeof(byte?)
            ? BuildField<byte?, NullableByteField>(model, propertyInfo, treeBuilder, currentIndex, notificationService)
            : BuildField<byte, ByteField>(model, propertyInfo, treeBuilder, currentIndex, notificationService);
}
