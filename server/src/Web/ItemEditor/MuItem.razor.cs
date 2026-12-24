// <copyright file="MuItem.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

/// <summary>
/// Component for an <see cref="Item"/>.
/// </summary>
public partial class MuItem
{
    private const int BoxSize = 42;

    /// <summary>
    /// Gets or sets the item data.
    /// </summary>
    [Parameter]
    [Required]
    public ItemViewModel Model { get; set; } = null!;

    /// <summary>
    /// Gets or sets the on click callback.
    /// </summary>
    [Parameter]
    public EventCallback<MouseEventArgs> OnClick { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when the selected item moved.
    /// </summary>
    [Parameter]
    public EventCallback OnItemMoved { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when an item starts being dragged.
    /// </summary>
    [Parameter]
    public EventCallback<(Item Item, byte ColumnOffset, byte RowOffset)> OnDragStarted { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when dragging ends.
    /// </summary>
    [Parameter]
    public EventCallback OnDragEnded { get; set; }

    /// <summary>
    /// Gets or sets the callback which is called when the item should be deleted.
    /// </summary>
    [Parameter]
    public EventCallback OnDelete { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this instance is selected.
    /// </summary>
    [Parameter]
    public bool IsSelected { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the storage is only shown, so that its items can't be moved.
    /// </summary>
    [CascadingParameter(Name = "IsReadOnly")]
    public bool IsReadOnly { get; set; }

    private int Height => this.Model.Item.Definition?.Height ?? 1;
    private int Width => this.Model.Item.Definition?.Width ?? 1;

    private async Task OnDragStartAsync(DragEventArgs args)
    {
        var columnOffset = (byte)Math.Clamp((int)(args.OffsetX / BoxSize), 0, this.Width - 1);
        var rowOffset = (byte)Math.Clamp((int)(args.OffsetY / BoxSize), 0, this.Height - 1);
        await this.OnDragStarted.InvokeAsync((this.Model.Item, columnOffset, rowOffset)).ConfigureAwait(false);
    }

    private Task OnDragEndAsync()
    {
        return this.OnDragEnded.InvokeAsync();
    }

    private async Task OnKeyPressAsync(KeyboardEventArgs obj)
    {
        if (!this.IsSelected)
        {
            return;
        }

        switch (obj.Key)
        {
            case "w" or "ArrowUp":
                await this.MoveAsync(0, -1).ConfigureAwait(false);
                break;
            case "s" or "ArrowDown":
                await this.MoveAsync(0, 1).ConfigureAwait(false);
                break;
            case "d" or "ArrowRight":
                await this.MoveAsync(1, 0).ConfigureAwait(false);
                break;
            case "a" or "ArrowLeft":
                await this.MoveAsync(-1, 0).ConfigureAwait(false);
                break;
            case "Delete" when !this.IsReadOnly:
                await this.OnDelete.InvokeAsync().ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    private async Task MoveAsync(int columnStep, int rowStep)
    {
        if (!this.IsReadOnly
            && this.Model.Parent is { } section
            && InventoryPlacementService.TryStepItem(this.Model.Item, section, columnStep, rowStep))
        {
            await this.RaiseOnItemMovedAsync().ConfigureAwait(false);
        }
    }

    private async Task RaiseOnItemMovedAsync()
    {
        if (this.OnItemMoved.HasDelegate)
        {
            await this.OnItemMoved.InvokeAsync().ConfigureAwait(false);
        }
    }
}
