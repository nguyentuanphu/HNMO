// <copyright file="MarkedText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

/// <summary>Highlights a search substring inside <see cref="Text"/> (§2.1.3).</summary>
public sealed class MarkedText : ComponentBase
{
    /// <summary>Gets or sets the full text.</summary>
    [Parameter]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the highlighted substring.</summary>
    [Parameter]
    public string? Marked { get; set; }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (string.IsNullOrEmpty(this.Marked))
        {
            builder.AddContent(0, this.Text);
            return;
        }

        var idx = this.Text.IndexOf(this.Marked, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            builder.AddContent(1, this.Text);
            return;
        }

        builder.AddContent(2, this.Text[..idx]);
        builder.OpenElement(3, "mark");
        builder.AddContent(4, this.Text.Substring(idx, this.Marked.Length));
        builder.CloseElement();
        builder.AddContent(5, this.Text[(idx + this.Marked.Length)..]);
    }
}
