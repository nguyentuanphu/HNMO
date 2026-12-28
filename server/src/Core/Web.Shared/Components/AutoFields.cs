// <copyright file="AutoFields.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using HNMO.Web.Shared.ComponentBuilders;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Renders reflection-driven form fields for <see cref="Context"/> (§2.1.3).</summary>
public class AutoFields : ComponentBase
{
    /// <summary>Gets or sets the cascading edit context.</summary>
    [CascadingParameter]
    public EditContext? Context { get; set; }

    /// <summary>Gets or sets a value indicating whether generic properties are hidden.</summary>
    [Parameter]
    public bool HideCollections { get; set; }

    /// <summary>Gets or sets an optional search filter.</summary>
    [Parameter]
    public string? SearchTerm { get; set; }

    /// <summary>Gets or sets the change notification service.</summary>
    [Inject]
    protected IChangeNotificationService? NotificationService { get; set; }

    /// <summary>Gets a value indicating whether <c>[HiddenAtCreation]</c> properties are excluded.</summary>
    protected virtual bool IsCreationMode => false;

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (this.Context?.Model is not { } model || this.NotificationService is null)
        {
            return;
        }

        var properties = AutoFieldsMetadata.GetProperties(model.GetType(), this.HideCollections, this.SearchTerm, this.IsCreationMode);
        foreach (var prop in properties)
        {
            var componentBuilder = ComponentBuilderRegistry.FindBuilder(prop);
            if (componentBuilder is null)
            {
                continue;
            }

            builder.OpenRegion(0);
            builder.OpenElement(1, "div");
            builder.AddAttribute(2, "class", "mb-3");

            builder.OpenElement(3, "label");
            builder.AddAttribute(4, "class", "form-label");
            builder.AddContent(5, model.GetType().GetPropertyCaption(prop.Name));
            builder.CloseElement();

            componentBuilder.BuildComponent(model, prop, builder, 6, this.NotificationService);
            builder.CloseElement();
            builder.CloseRegion();
        }
    }
}
