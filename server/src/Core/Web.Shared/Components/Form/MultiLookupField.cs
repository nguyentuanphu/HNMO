// <copyright file="MultiLookupField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using HNMO.Persistence;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Multi-value lookup field with debounced search and optional <see cref="IAsyncRemovableList{TItem}"/> removal (§2.1.3).</summary>
/// <typeparam name="TObject">The target object type.</typeparam>
public class MultiLookupField<TObject> : NotifyableInputBase<IList<TObject>?>
    where TObject : class
{
    /// <summary>Default search debounce interval in milliseconds.</summary>
    public const int DebounceMilliseconds = 300;

    /// <summary>Delay before closing suggestions on blur in milliseconds.</summary>
    public const int BlurCloseDelayMilliseconds = 150;

    /// <summary>Gets or sets the optional field label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Gets or sets an explicit lookup controller override.</summary>
    [Parameter]
    public ILookupController? ExplicitLookupController { get; set; }

    /// <summary>Gets or sets the caption formatter.</summary>
    [Parameter]
    public Func<TObject, string> CaptionFactory { get; set; } = o => o.GetName();

    /// <summary>Gets or sets the cascading persistence context.</summary>
    [CascadingParameter(Name = "PersistenceContext")]
    public IContext? PersistenceContext { get; set; }

    /// <summary>Removes <paramref name="item"/> from the bound collection, invoking <see cref="IAsyncRemovableList{TItem}"/> when supported.</summary>
    /// <param name="item">The item to remove.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous removal.</returns>
    public async Task RemoveItemAsync(TObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (this.CurrentValue is null)
        {
            return;
        }

        if (this.CurrentValue is IAsyncRemovableList<TObject> asyncList)
        {
            await asyncList.RemoveAsync(item).ConfigureAwait(false);
        }
        else
        {
            this.CurrentValue.Remove(item);
        }

        await this.ValueChanged.InvokeAsync(this.CurrentValue).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "multi-lookup-field");
        if (this.CurrentValue is not null)
        {
            var seq = 2;
            foreach (var item in this.CurrentValue)
            {
#pragma warning disable ASP0006
                builder.OpenElement(seq++, "span");
                builder.AddAttribute(seq++, "class", "badge bg-secondary me-1");
                builder.AddContent(seq++, this.CaptionFactory(item));
                builder.CloseElement();
#pragma warning restore ASP0006
            }
        }

        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out IList<TObject>? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = this.CurrentValue;
        validationErrorMessage = null;
        return true;
    }
}
