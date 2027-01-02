// <copyright file="OtherSeasonsReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Threading;
using HNMO.Persistence;

/// <summary>Asks the databases of all other seasons before a shared account is called empty or deleted.</summary>
internal static class OtherSeasonsReader
{
    /// <summary>
    /// Reads what the accounts own in the seasons with a database of their own. Without that answer nobody can tell
    /// which accounts are empty, so a season which can't be read is an error.
    /// </summary>
    public static async ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadAsync(IPersistenceContextProvider persistence, CancellationToken cancellationToken)
    {
        if (SeasonAccountContents.Current is not { } contents)
        {
            return persistence.IsInMemory
                ? new Dictionary<string, SeasonAccountContent>()
                : throw UnreadableSeason(null);
        }

        try
        {
            return await contents.ReadOtherSeasonsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw UnreadableSeason(ex);
        }

        static AdminOperationException UnreadableSeason(Exception? reason)
        {
            var isVietnamese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
            var text = SeasonSixDataHint.For(SeasonSixDataHint.IsAccessRefused(reason)) is { } hint
                ? $"{(isVietnamese ? "Chưa thay đổi gì." : "Nothing was changed.")} {hint}"
                : isVietnamese
                    ? "Không đọc được dữ liệu của tất cả các season nên không biết tài khoản nào trống. Chưa thay đổi gì; hãy thử lại sau."
                    : "The data of all seasons could not be read, so nobody can tell which accounts are empty. Nothing was changed; try again later.";
            return new(text, AdminOperationErrorKind.Conflict, reason);
        }
    }
}
