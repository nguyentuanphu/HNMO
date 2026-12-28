// <copyright file="ByteArrayField.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Edits <see cref="byte"/> arrays: inline hex up to 32 bytes, binary summary beyond 32 bytes (§2.1.3).</summary>
public class ByteArrayField : NotifyableInputBase<byte[]?>
{
    /// <summary>Maximum byte count edited inline as hex (32 bytes).</summary>
    public const int InlineHexThreshold = 32;

    /// <summary>Formats <paramref name="bytes"/> as lowercase hex.</summary>
    /// <param name="bytes">The byte array.</param>
    /// <returns>The hex string.</returns>
    public static string FormatHex(byte[]? bytes)
        => bytes is null || bytes.Length == 0 ? string.Empty : Convert.ToHexStringLower(bytes);

    /// <summary>Parses a hex string (ignoring spaces/hyphens) into bytes.</summary>
    /// <param name="hex">The hex string.</param>
    /// <param name="bytes">The parsed bytes.</param>
    /// <returns><c>true</c> if valid.</returns>
    public static bool TryParseHex(string? hex, out byte[]? bytes)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            bytes = [];
            return true;
        }

        var cleaned = hex.Replace(" ", string.Empty, StringComparison.Ordinal)
                         .Replace("-", string.Empty, StringComparison.Ordinal);
        try
        {
            bytes = Convert.FromHexString(cleaned);
            return true;
        }
        catch (FormatException)
        {
            bytes = null;
            return false;
        }
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (this.CurrentValue is { Length: > InlineHexThreshold })
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "class", "text-muted");
            builder.AddContent(2, $"{this.CurrentValue.Length} bytes");
            builder.CloseElement();
            return;
        }

        builder.OpenElement(3, "input");
        builder.AddAttribute(4, "type", "text");
        builder.AddAttribute(5, "class", $"form-control {this.CssClass}");
        builder.AddAttribute(6, "value", this.FormatValueAsString(this.CurrentValue));
        builder.AddAttribute(7, "onchange", EventCallback.Factory.CreateBinder<string?>(this, v => this.CurrentValueAsString = v, this.CurrentValueAsString));
        builder.CloseElement();
    }

    /// <inheritdoc />
    protected override string FormatValueAsString(byte[]? value)
        => FormatHex(value);

    /// <inheritdoc />
    protected override bool TryParseValueFromString(string? value, out byte[]? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (TryParseHex(value, out result))
        {
            validationErrorMessage = null;
            return true;
        }

        validationErrorMessage = "Invalid hex byte sequence.";
        return false;
    }
}
