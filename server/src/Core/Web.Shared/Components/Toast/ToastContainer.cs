// <copyright file="ToastContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Toast;

using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Renders active toast notifications from <see cref="IToastService"/> (§2.1.3).</summary>
public sealed class ToastContainer : ComponentBase, IDisposable
{
    [Inject]
    private IToastService ToastService { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        if (this.ToastService is not null)
        {
            this.ToastService.StateChanged -= this.OnStateChanged;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this.ToastService.StateChanged += this.OnStateChanged;
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "toast-container position-fixed top-0 end-0 p-3");
        foreach (var toast in this.ToastService.Toasts)
        {
            builder.OpenRegion(2);
            builder.OpenElement(3, "div");
            builder.AddAttribute(4, "class", "toast show");
            builder.AddAttribute(5, "role", "alert");
            if (!string.IsNullOrEmpty(toast.Heading))
            {
                builder.OpenElement(6, "div");
                builder.AddAttribute(7, "class", "toast-header");
                builder.AddContent(8, toast.Heading);
                builder.CloseElement();
            }

            builder.OpenElement(9, "div");
            builder.AddAttribute(10, "class", "toast-body");
            builder.AddContent(11, toast.Message);
            builder.CloseElement();
            builder.CloseElement();
            builder.CloseRegion();
        }

        builder.CloseElement();
    }

    private void OnStateChanged() => _ = this.InvokeAsync(this.StateHasChanged);
}
