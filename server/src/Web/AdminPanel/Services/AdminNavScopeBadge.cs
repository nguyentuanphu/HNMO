// <copyright file="AdminNavScopeBadge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.Interfaces;

/// <summary>
/// The scope badge of a menu page: its kind (a CSS modifier) and its EN/VI text, for the season of this panel.
/// </summary>
/// <param name="Kind">One of <c>shared</c>, <c>season</c>, <c>s6</c>, <c>s9</c> or <c>arena</c>.</param>
/// <param name="TextEn">The English text.</param>
/// <param name="TextVi">The Vietnamese text.</param>
public sealed record AdminNavScopeBadge(string Kind, string TextEn, string TextVi)
{
    /// <summary>Gets the text for the active UI culture.</summary>
    public string LocalizedText =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? this.TextVi : this.TextEn;

    /// <summary>Gets the badge of shared settings.</summary>
    public static AdminNavScopeBadge Shared { get; } = new("shared", "Shared · all seasons", "Dùng chung · mọi season");

    /// <summary>Gets the badge of settings of the season of this panel.</summary>
    public static AdminNavScopeBadge ThisSeason { get; } = new("season", "This season only", "Chỉ season đang chọn");

    /// <summary>Gets the badge of <paramref name="entry"/>.</summary>
    /// <param name="entry">The menu page.</param>
    /// <returns>The badge.</returns>
    public static AdminNavScopeBadge For(AdminNavEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Scope == AdminNavScope.Shared)
        {
            return Shared;
        }

        return entry.OnlySeasons is [var only] ? ForSeason(only) : ThisSeason;
    }

    /// <summary>Gets the badge of a page which works in one season only.</summary>
    /// <param name="season">The season key (<see cref="HnmoSeasonInstance.SeasonSix"/>, ...).</param>
    /// <returns>The badge.</returns>
    public static AdminNavScopeBadge ForSeason(string season) => season switch
    {
        HnmoSeasonInstance.SeasonNine => new("s9", "Season 9 only", "Chỉ Season 9"),
        HnmoSeasonInstance.Arena => new("arena", "Arena only", "Chỉ Đấu trường"),
        HnmoSeasonInstance.Classic => new("classic", "Classic 0.97d only", "Chỉ Classic 0.97d"),
        _ => new("s6", "Season 6.3 only", "Chỉ Season 6.3"),
    };
}
