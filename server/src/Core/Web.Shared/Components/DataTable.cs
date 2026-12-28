// <copyright file="DataTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using System.Threading;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;

/// <summary>Paged generic data table serialized by <see cref="SemaphoreSlim"/> (§2.1.3, §4.2).</summary>
/// <typeparam name="TItem">The row item type.</typeparam>
public class DataTable<TItem> : ComponentBase, IDisposable
{
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private bool _subscribed;

    /// <summary>Gets or sets the table header template.</summary>
    [Parameter]
    public RenderFragment? TableHeader { get; set; }

    /// <summary>Gets or sets the row template.</summary>
    [Parameter]
    public RenderFragment<TItem>? ItemTemplate { get; set; }

    /// <summary>Gets or sets the table footer template.</summary>
    [Parameter]
    public RenderFragment? TableFooter { get; set; }

    /// <summary>Gets or sets the empty state template.</summary>
    [Parameter]
    public RenderFragment? EmptyTemplate { get; set; }

    /// <summary>Gets or sets the page size (default 20).</summary>
    [Parameter]
    public int PageSize { get; set; } = 20;

    /// <summary>Gets or sets the data service.</summary>
    [Inject]
    public IDataService<TItem>? Service { get; set; }

    /// <summary>Gets the current 1-based page number.</summary>
    public int Page { get; private set; } = 1;

    /// <summary>Gets the currently loaded items.</summary>
    public IReadOnlyList<TItem> Items { get; private set; } = [];

    /// <summary>Loads items at <paramref name="offset"/>, resetting to page 1 when a positive offset returns empty (§4.2).</summary>
    /// <param name="offset">The zero-based offset.</param>
    /// <returns>The task.</returns>
    public async Task LoadItemsAsync(int offset)
    {
        if (this.Service is null)
        {
            return;
        }

        await this._loadLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var loaded = await this.Service.GetAsync(offset, this.PageSize).ConfigureAwait(false);
            if (loaded.Count == 0 && offset > 0)
            {
                this.Page = 1;
                loaded = await this.Service.GetAsync(0, this.PageSize).ConfigureAwait(false);
            }
            else
            {
                this.Page = (offset / Math.Max(1, this.PageSize)) + 1;
            }

            this.Items = loaded;
        }
        finally
        {
            this._loadLock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (!this._subscribed && this.Service is ISupportDataChangedNotification notifier)
        {
            notifier.DataChanged += this.OnDataChanged;
            this._subscribed = true;
        }
    }

    /// <summary>Disposes managed resources.</summary>
    /// <param name="disposing">Whether called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (this._subscribed && this.Service is ISupportDataChangedNotification notifier)
            {
                notifier.DataChanged -= this.OnDataChanged;
                this._subscribed = false;
            }

            this._loadLock.Dispose();
        }
    }

    private void OnDataChanged(object? sender, EventArgs e)
        => _ = this.InvokeAsync(() => this.LoadItemsAsync((this.Page - 1) * this.PageSize));
}
