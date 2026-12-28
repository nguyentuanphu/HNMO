// <copyright file="LookupField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using HNMO.Persistence;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Lookup typeahead field for <typeparamref name="TObject"/> references (§2.1.3).</summary>
/// <typeparam name="TObject">The target object type.</typeparam>
public class LookupField<TObject> : NotifyableInputBase<TObject?>
    where TObject : class
{
    /// <summary>Maximum number of suggestions requested.</summary>
    public const int MaximumSuggestions = 20;

    /// <summary>Gets or sets the optional field label.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Gets or sets the cascading persistence context.</summary>
    [CascadingParameter]
    public IContext? PersistenceContext { get; set; }

    /// <summary>Gets or sets an explicit lookup controller override.</summary>
    [Parameter]
    public ILookupController? ExplicitLookupController { get; set; }

    /// <summary>Gets or sets the caption formatter.</summary>
    [Parameter]
    public Func<TObject, string> CaptionFactory { get; set; } = o => o.GetName();

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", "form-control-plaintext");
        builder.AddContent(2, this.CurrentValue is { } val ? this.CaptionFactory(val) : string.Empty);
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out TObject? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = this.CurrentValue;
        validationErrorMessage = null;
        return true;
    }
}
