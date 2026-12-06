// <copyright file="AdminNavEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>
/// Describes a single navigable AdminPanel page in the grouped menu, header search,
/// favourites, and related-pages strip.
/// </summary>
public sealed record AdminNavEntry(
    string Route,
    string GroupId,
    string Icon,
    string TitleEn,
    string TitleVi,
    string DescriptionEn,
    string DescriptionVi,
    params string[] RelatedRoutes)
{
    /// <summary>Gets the optional English sub-heading shown above this page inside its menu group.</summary>
    public string? SectionEn { get; init; }

    /// <summary>Gets the optional Vietnamese sub-heading shown above this page inside its menu group.</summary>
    public string? SectionVi { get; init; }

    /// <summary>Gets the localized sub-heading, or <c>null</c> when the page starts no sub-section.</summary>
    public string? LocalizedSection => this.SectionEn is null ? null : Translate(this.SectionEn, this.SectionVi ?? this.SectionEn, null, null);

    /// <summary>
    /// Gets extra words the header search also finds this page by, never shown (for example the old name "licence"
    /// of the Server plan page, so people who search for it still find the page).
    /// </summary>
    public string? SearchKeywords { get; init; }

    /// <summary>Gets what the page's settings apply to: every season (shared) or the season of this panel.</summary>
    public AdminNavScope Scope { get; init; } = AdminNavScope.ThisSeason;

    /// <summary>
    /// Gets the seasons the page works in (season keys of <see cref="HNMO.Interfaces.HnmoSeasonInstance"/>),
    /// or <c>null</c> when it works in every season.
    /// </summary>
    public IReadOnlyList<string>? OnlySeasons { get; init; }

    /// <summary>
    /// Gets a value indicating whether the menu leaves the page out on the panel of a season not in
    /// <see cref="OnlySeasons"/> (the game program of that season never uses it). When <c>false</c>, the page stays in
    /// the menu there with its season badge (a switch on the page can still let it run elsewhere).
    /// </summary>
    public bool HiddenOnOtherSeasons { get; init; }

    /// <summary>Gets the optional German title.</summary>
    public string? TitleDe { get; init; }

    /// <summary>Gets the optional Simplified Chinese title.</summary>
    public string? TitleZh { get; init; }

    /// <summary>Gets the optional German description.</summary>
    public string? DescriptionDe { get; init; }

    /// <summary>Gets the optional Simplified Chinese description.</summary>
    public string? DescriptionZh { get; init; }

    /// <summary>Gets the localized title for the active UI culture.</summary>
    public string LocalizedTitle => Translate(this.TitleEn, this.TitleVi, this.TitleDe, this.TitleZh);

    /// <summary>Gets the localized one-line description for the active UI culture.</summary>
    public string LocalizedDescription =>
        Translate(this.DescriptionEn, this.DescriptionVi, this.DescriptionDe, this.DescriptionZh);

    /// <summary>Whether the page is for <paramref name="season"/>: shown in that season's menu.</summary>
    /// <param name="season">The season key of the panel.</param>
    /// <returns><c>true</c> unless the page is only for other seasons and is hidden there.</returns>
    public bool IsShownIn(string season) =>
        this.OnlySeasons is not { } seasons || !this.HiddenOnOtherSeasons || seasons.Contains(season, StringComparer.Ordinal);

    private static string Translate(string en, string vi, string? de, string? zh) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "vi" => vi,
            "de" => de ?? en,
            "zh" => zh ?? en,
            _ => en,
        };
}
