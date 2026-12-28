// <copyright file="ExitGateField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using HNMO.DataModel.Configuration;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Selection field for <see cref="ExitGate"/> references (§2.1.3).</summary>
public class ExitGateField : NotifyableInputBase<ExitGate?>
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", "form-control-plaintext");
        builder.AddContent(2, this.CurrentValue?.ToString() ?? string.Empty);
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out ExitGate? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = this.CurrentValue;
        validationErrorMessage = null;
        return true;
    }
}
