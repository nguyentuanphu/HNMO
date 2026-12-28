// <copyright file="ModalContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Modal;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Renders <see cref="ChildContent"/> alongside <see cref="ModalStack"/> so modal changes never re-render page content (§2.1.3).</summary>
public sealed class ModalContainer : ComponentBase
{
    /// <summary>Gets or sets the wrapped page content.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.AddContent(0, this.ChildContent);
        builder.OpenComponent<ModalStack>(1);
        builder.CloseComponent();
    }
}
