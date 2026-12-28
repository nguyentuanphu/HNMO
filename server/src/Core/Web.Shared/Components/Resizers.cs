// <copyright file="Resizers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;

/// <summary>Eight-handle resize overlay for map editor areas (§2.1.3).</summary>
public sealed class Resizers : ComponentBase
{
    /// <summary>Gets or sets the callback invoked when a resize handle drag starts.</summary>
    [Parameter]
    public EventCallback<(string Handle, MouseEventArgs Args)> ResizeStart { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        string[] handles = ["nw", "n", "ne", "e", "se", "s", "sw", "w"];
        foreach (var handle in handles)
        {
            builder.OpenRegion(0);
            builder.OpenElement(1, "div");
            builder.AddAttribute(2, "class", $"resizer resizer-{handle}");
            builder.AddAttribute(3, "onmousedown", EventCallback.Factory.Create<MouseEventArgs>(this, e => this.ResizeStart.InvokeAsync((handle, e))));
            builder.CloseElement();
            builder.CloseRegion();
        }
    }
}
