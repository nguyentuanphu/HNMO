// <copyright file="Breadcrumb.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Navigation breadcrumb item (§2.1.3).</summary>
public sealed class Breadcrumb : ComponentBase
{
    /// <summary>Gets or sets the breadcrumb caption.</summary>
    [Parameter]
    public string Caption { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this item is first from root.</summary>
    [Parameter]
    public bool IsFirstFromRoot { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "li");
        builder.AddAttribute(1, "class", this.IsFirstFromRoot ? "breadcrumb-item active" : "breadcrumb-item");
        builder.AddContent(2, this.Caption);
        builder.CloseElement();
    }
}
