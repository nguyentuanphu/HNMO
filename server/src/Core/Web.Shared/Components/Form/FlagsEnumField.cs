// <copyright file="FlagsEnumField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Checkbox list for <c>[Flags]</c> <typeparamref name="TEnum"/> properties (§2.1.3).</summary>
/// <typeparam name="TEnum">The flags enum type.</typeparam>
public class FlagsEnumField<TEnum> : NotifyableInputBase<TEnum>
    where TEnum : struct, Enum
{
    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "hnmo-flags-enum");

        var current = Convert.ToInt64(this.CurrentValue);
        foreach (var flag in Enum.GetValues<TEnum>())
        {
            var flagVal = Convert.ToInt64(flag);
            if (flagVal == 0)
            {
                continue;
            }

            var isChecked = (current & flagVal) == flagVal;
            builder.OpenElement(2, "label");
            builder.AddAttribute(3, "class", "form-check-label me-3");

            builder.OpenElement(4, "input");
            builder.AddAttribute(5, "type", "checkbox");
            builder.AddAttribute(6, "class", "form-check-input me-1");
            builder.AddAttribute(7, "checked", isChecked);
            builder.AddAttribute(8, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, e =>
            {
                var enabled = e.Value is bool b && b;
                var next = enabled ? (current | flagVal) : (current & ~flagVal);
                this.CurrentValue = (TEnum)Enum.ToObject(typeof(TEnum), next);
            }));
            builder.CloseElement();

            builder.AddContent(9, flag.ToString());
            builder.CloseElement();
        }

        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out TEnum result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (Enum.TryParse(value, ignoreCase: true, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = $"Invalid {typeof(TEnum).Name} flags.";
        return false;
    }
}
