// <copyright file="SeasonSixDataHint.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Data.Common;
using System.Globalization;
using HNMO.Interfaces;

/// <summary>
/// Tells the host what to do when a tool can't open the databases of the other seasons, because the data of Season 6.3
/// is still in the shared database (the old mode). There, the panel runs with the login of Season 6.3 only.
/// </summary>
internal static class SeasonSixDataHint
{
    private const string AccessRefusedSqlState = "42501";

    private static bool IsOldMode
        => HnmoHostModeParser.Resolve(null) != HnmoHostMode.Shared && !HnmoSeasonInstance.UsesSeparateSharedDatabase();

    /// <summary>Gets the hint for an obstacle.</summary>
    /// <param name="isAccessRefused">Whether a database refused the access.</param>
    /// <returns>The hint in the language of the host; <c>null</c>, if this isn't the reason.</returns>
    internal static string? For(bool isAccessRefused)
        => !isAccessRefused || !IsOldMode
            ? null
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                ? "Dữ liệu Season 6.3 còn nằm trong cơ sở dữ liệu dùng chung, nên công cụ này không mở được dữ liệu của các season khác. Hãy mở trang \"Các Season & Thế giới\", chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng, rồi thử lại."
                : "The data of Season 6.3 is still in the shared database, so this tool can't open the data of the other seasons. Open the page \"Seasons & Worlds\", move the data of Season 6.3 into its own database, then try again.";

    /// <summary>Determines whether a database refused the access.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns><c>true</c>, if it did.</returns>
    internal static bool IsAccessRefused(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: AccessRefusedSqlState })
            {
                return true;
            }
        }

        return false;
    }
}
