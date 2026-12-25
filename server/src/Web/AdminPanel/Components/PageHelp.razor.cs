// <copyright file="PageHelp.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The single help section of a page (#506 Phase 2, i051): a collapsible card, closed by default, which shows a one-line
/// summary and opens to the full explanation and the intro of the page's menu group.
/// </summary>
public partial class PageHelp
{
    private string _route = string.Empty;
    private string? _intro;

    /// <summary>Gets or sets the localized plain-language purpose, changes and cautions of the page.</summary>
    [Parameter]
    public string? Text { get; set; }

    /// <summary>Gets or sets the one-line summary; by default the first sentence of <see cref="Text"/>.</summary>
    [Parameter]
    public string? Summary { get; set; }

    /// <summary>Gets or sets further help (lists, notes) shown below <see cref="Text"/>.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <summary>Gets the line shown next to the label while the section is closed.</summary>
    public string? SummaryLine => this.Summary is { Length: > 0 } summary ? summary : FirstSentence(this.Text);

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    /// <summary>The first sentence of a text, or the whole text when it has only one.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The first sentence.</returns>
    public static string? FirstSentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        var end = trimmed.IndexOf(". ", StringComparison.Ordinal);
        return end > 0 ? trimmed[..(end + 1)] : trimmed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        this._route = this.Navigation.ToBaseRelativePath(this.Navigation.Uri).Split('?', '#')[0];
        this._intro = AdminNavAccess.IsTestToolRouteAvailable(this._route)
            ? AdminNavGroupIntros.For(AdminNavCatalog.FindGroupOf(this._route)?.Id)
            : null;
    }
}
