// <copyright file="LoadingOverlay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Renders a full-viewport loading indicator controlled by <see cref="LoadingOverlayService"/> (§2.1.3).</summary>
public sealed class LoadingOverlay : ComponentBase, IDisposable
{
    [Inject]
    private LoadingOverlayService OverlayService { get; set; } = null!;

    /// <inheritdoc />
    public void Dispose()
    {
        if (this.OverlayService is not null)
        {
            this.OverlayService.StateChanged -= this.OnStateChanged;
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        this.OverlayService.StateChanged += this.OnStateChanged;
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (!this.OverlayService.IsLoading)
        {
            return;
        }

        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "loading-overlay");
        builder.AddAttribute(2, "role", "status");
        builder.OpenElement(3, "div");
        builder.AddAttribute(4, "class", "spinner-border text-light");
        builder.CloseElement();
        builder.CloseElement();
    }

    private void OnStateChanged() => _ = this.InvokeAsync(this.StateHasChanged);
}
