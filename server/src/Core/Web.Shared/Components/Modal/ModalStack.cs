// <copyright file="ModalStack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Modal;

using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Renders active dialogs from <see cref="IModalService"/> (§2.1.3).</summary>
public sealed class ModalStack : ComponentBase, IDisposable
{
    [Inject]
    private IModalService ModalService { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        if (this.ModalService is not null)
        {
            this.ModalService.StateChanged -= this.OnStateChanged;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this.ModalService.StateChanged += this.OnStateChanged;
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        foreach (var state in this.ModalService.States)
        {
            builder.OpenRegion(0);
            builder.OpenElement(1, "div");
            builder.AddAttribute(2, "class", "modal show d-block");
            builder.AddAttribute(3, "role", "dialog");
            builder.OpenElement(4, "div");
            builder.AddAttribute(5, "class", "modal-dialog");
            builder.OpenElement(6, "div");
            builder.AddAttribute(7, "class", "modal-content");
            builder.OpenElement(8, "div");
            builder.AddAttribute(9, "class", "modal-header");
            builder.OpenElement(10, "h5");
            builder.AddAttribute(11, "class", "modal-title");
            builder.AddContent(12, state.Title);
            builder.CloseElement();
            builder.CloseElement();
            builder.CloseElement();
            builder.CloseElement();
            builder.CloseElement();
            builder.CloseRegion();
        }
    }

    private void OnStateChanged() => _ = this.InvokeAsync(this.StateHasChanged);
}
