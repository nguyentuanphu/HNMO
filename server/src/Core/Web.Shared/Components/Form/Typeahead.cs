// <copyright file="Typeahead.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Linq.Expressions;
using System.Threading;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Debounced single- or multi-select typeahead input (§2.1.3, §4.2).</summary>
/// <typeparam name="TItem">The suggestion item type.</typeparam>
/// <typeparam name="TValue">The bound value type.</typeparam>
public class Typeahead<TItem, TValue> : ComponentBase, IDisposable
{
    private CancellationTokenSource? _debounceCts;

    /// <summary>Gets or sets the debounce delay in milliseconds.</summary>
    [Parameter]
    public int DebounceTime { get; set; } = 300;

    /// <summary>Gets or sets the DOM element id.</summary>
    [Parameter]
    public string? Id { get; set; }

    /// <summary>Gets or sets the input placeholder.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>Gets or sets the asynchronous suggestion search callback.</summary>
    [Parameter]
    public Func<string, Task<IEnumerable<TItem>>>? SearchMethod { get; set; }

    /// <summary>Gets or sets the value selector from a suggestion item.</summary>
    [Parameter]
    public Func<TItem, TValue>? ValueSelector { get; set; }

    /// <summary>Gets or sets the item selector from a bound value.</summary>
    [Parameter]
    public Func<TValue, Task<TItem?>>? ItemSelector { get; set; }

    /// <summary>Gets or sets the display text selector.</summary>
    [Parameter]
    public Func<TItem, string>? TextSelector { get; set; }

    /// <summary>Gets or sets the single selected value.</summary>
    [Parameter]
    public TValue? Value { get; set; }

    /// <summary>Gets or sets the callback invoked when <see cref="Value"/> changes.</summary>
    [Parameter]
    public EventCallback<TValue?> ValueChanged { get; set; }

    /// <summary>Gets or sets the expression identifying <see cref="Value"/>.</summary>
    [Parameter]
    public Expression<Func<TValue?>>? ValueExpression { get; set; }

    /// <summary>Gets or sets the multi-selected values.</summary>
    [Parameter]
    public IList<TValue>? Values { get; set; }

    /// <summary>Gets or sets the callback invoked when <see cref="Values"/> changes.</summary>
    [Parameter]
    public EventCallback<IList<TValue>?> ValuesChanged { get; set; }

    /// <summary>Gets or sets the expression identifying <see cref="Values"/>.</summary>
    [Parameter]
    public Expression<Func<IList<TValue>?>>? ValuesExpression { get; set; }

    /// <summary>Gets or sets a value indicating whether the dropdown toggle is enabled.</summary>
    [Parameter]
    public bool EnableDropDown { get; set; }

    /// <summary>Gets or sets a value indicating whether focus opens suggestions immediately.</summary>
    [Parameter]
    public bool ShowDropDownOnFocus { get; set; }

    /// <summary>Gets or sets the maximum number of suggestions to display.</summary>
    [Parameter]
    public int MaximumSuggestions { get; set; } = 10;

    /// <summary>Gets or sets the template for selected values.</summary>
    [Parameter]
    public RenderFragment<TValue>? SelectedTemplate { get; set; }

    /// <summary>Gets or sets the template for suggestion items.</summary>
    [Parameter]
    public RenderFragment<TItem>? ResultTemplate { get; set; }

    /// <summary>Gets the current search suggestions.</summary>
    public IReadOnlyList<TItem> Suggestions { get; private set; } = [];

    /// <summary>Executes a debounced search for <paramref name="searchText"/> (§4.2).</summary>
    /// <param name="searchText">The query text.</param>
    /// <returns>A <see cref="Task"/> representing the search operation.</returns>
    public async Task SearchAsync(string searchText)
    {
        if (this._debounceCts is not null)
        {
            await this._debounceCts.CancelAsync().ConfigureAwait(false);
            this._debounceCts.Dispose();
        }

        var cts = new CancellationTokenSource();
        this._debounceCts = cts;

        if (this.DebounceTime > 0)
        {
            try
            {
                await Task.Delay(this.DebounceTime, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (cts.IsCancellationRequested || this.SearchMethod is null)
        {
            return;
        }

        var results = await this.SearchMethod(searchText).ConfigureAwait(false);
        if (!cts.IsCancellationRequested)
        {
            this.Suggestions = results.Take(this.MaximumSuggestions).ToList();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._debounceCts?.Cancel();
        this._debounceCts?.Dispose();
        this._debounceCts = null;
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "blazored-typeahead");
        builder.OpenElement(2, "input");
        builder.AddAttribute(3, "id", this.Id);
        builder.AddAttribute(4, "class", "blazored-typeahead__input form-control");
        builder.AddAttribute(5, "placeholder", this.Placeholder);
        builder.CloseElement();
        builder.CloseElement();
    }
}
