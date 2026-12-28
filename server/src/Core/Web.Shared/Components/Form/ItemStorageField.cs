// <copyright file="ItemStorageField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using HNMO.DataModel.Entities;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Visual item storage editor field (§2.1.3).</summary>
public class ItemStorageField : NotifyableInputBase<ItemStorage?>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "hnmo-storage-grid");
        builder.AddContent(2, $"{this.CurrentValue?.Items?.Count ?? 0} items");
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out ItemStorage? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = this.CurrentValue;
        validationErrorMessage = null;
        return true;
    }
}
