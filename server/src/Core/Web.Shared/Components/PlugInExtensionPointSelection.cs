// <copyright file="PlugInExtensionPointSelection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Dropdown filter for plug-in extension point types (§2.1.3).</summary>
public sealed class PlugInExtensionPointSelection : ComponentBase
{
    /// <summary>Gets or sets the available extension point types.</summary>
    [Parameter]
    public IReadOnlyList<Type> ExtensionPoints { get; set; } = [];

    /// <summary>Gets or sets the currently selected extension point type.</summary>
    [Parameter]
    public Type? SelectedExtensionPoint { get; set; }

    /// <summary>Gets or sets the callback invoked when selection changes.</summary>
    [Parameter]
    public EventCallback<Type?> SelectedExtensionPointChanged { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "select");
        builder.AddAttribute(1, "class", "form-select");
        builder.AddAttribute(2, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, this.OnSelectionChangedAsync));
        builder.OpenElement(3, "option");
        builder.AddAttribute(4, "value", string.Empty);
        builder.AddContent(5, "All");
        builder.CloseElement();
        foreach (var point in this.ExtensionPoints)
        {
            builder.OpenRegion(6);
            builder.OpenElement(7, "option");
            builder.AddAttribute(8, "value", point.FullName);
            builder.AddAttribute(9, "selected", point == this.SelectedExtensionPoint);
            builder.AddContent(10, PlugInPointCaption.Format(point));
            builder.CloseElement();
            builder.CloseRegion();
        }

        builder.CloseElement();
    }

    private Task OnSelectionChangedAsync(ChangeEventArgs args)
    {
        var fullName = args.Value?.ToString();
        var match = string.IsNullOrEmpty(fullName)
            ? null
            : this.ExtensionPoints.FirstOrDefault(t => string.Equals(t.FullName, fullName, StringComparison.Ordinal));
        return this.SelectedExtensionPointChanged.InvokeAsync(match);
    }
}
