// <copyright file="ByteArrayFieldBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.ComponentBuilders;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>
/// A <see cref="IComponentBuilder" /> for an array of bytes.
/// </summary>
public class ByteArrayFieldBuilder : BaseComponentBuilder, IComponentBuilder
{
    /// <inheritdoc/>
    public int BuildComponent(object model, PropertyInfo propertyInfo, RenderTreeBuilder builder, int currentIndex, IChangeNotificationService notificationService)
    {
        var fieldType = model is Character
            ? propertyInfo.Name switch
            {
                nameof(Character.KeyConfiguration) => typeof(KeyConfigurationField),
                nameof(Character.MuHelperConfiguration) => typeof(MuHelperConfigurationField),
                _ => typeof(ByteArrayField),
            }
            : typeof(ByteArrayField);

        return this.BuildField<byte[]>(model, fieldType, propertyInfo, builder, currentIndex, notificationService);
    }

    /// <inheritdoc/>
    public bool CanBuildComponent(PropertyInfo propertyInfo) => propertyInfo.PropertyType == typeof(byte[]);
}