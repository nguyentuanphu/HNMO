// <copyright file="IntCollectionField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Semicolon-separated <see cref="int"/> collection input field (§2.1.3).</summary>
public class IntCollectionField : NotifyableInputBase<IList<int>>
{
    /// <summary>Formats an integer list as semicolon-separated values.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The formatted string.</returns>
    public static string FormatList(IList<int>? values)
        => values is null ? string.Empty : string.Join(';', values.Select(v => v.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Parses semicolon-separated integers.</summary>
    /// <param name="input">The raw string.</param>
    /// <param name="parsed">The parsed integer list.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool TryParseList(string? input, out List<int> parsed)
    {
        parsed = [];
        if (string.IsNullOrWhiteSpace(input))
        {
            return true;
        }

        foreach (var part in input.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
            {
                return false;
            }

            parsed.Add(val);
        }

        return true;
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "text");
        builder.AddAttribute(2, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(3, "value", this.FormatValueAsString(this.CurrentValue));
        builder.AddAttribute(4, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override string FormatValueAsString(IList<int>? value)
        => FormatList(value);

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out IList<int> result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (TryParseList(value, out var parsed))
        {
            result = parsed;
            validationErrorMessage = null;
            return true;
        }

        result = [];
        validationErrorMessage = "Expected semicolon-separated integers.";
        return false;
    }
}
