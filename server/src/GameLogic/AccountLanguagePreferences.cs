// <copyright file="AccountLanguagePreferences.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resolves, normalizes, and persists the account's preferred message language across the current
/// session, the season database, and the shared account database.
/// </summary>
public static class AccountLanguagePreferences
{
    /// <summary>
    /// Resolves a culture supported by <see cref="PlayerMessage"/> from an explicit ISO code or browser locale
    /// (such as <c>vi</c>, <c>vi-VN</c>, <c>en-US</c>, or <c>zh-CN</c>).
    /// </summary>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <returns>The matching <see cref="CultureInfo"/>, or <c>null</c> when unsupported.</returns>
    public static CultureInfo? ResolveCulture(string? languageIsoCode)
    {
        if (string.IsNullOrWhiteSpace(languageIsoCode))
        {
            return null;
        }

        var trimmed = languageIsoCode.Trim();
        var languages = CultureHelper.GetAvailableCultures<PlayerMessage>();
        var exact = languages.FirstOrDefault(cu => string.Equals(cu.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(cu =>
                string.Equals(cu.TwoLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(cu.ThreeLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var separator = trimmed.IndexOfAny(['-', '_']);
        if (separator <= 0)
        {
            return null;
        }

        var primary = trimmed[..separator];
        return languages.FirstOrDefault(cu =>
            string.Equals(cu.TwoLetterISOLanguageName, primary, StringComparison.OrdinalIgnoreCase)
            || string.Equals(cu.ThreeLetterISOLanguageName, primary, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns the persisted two-letter ISO language code for a supported locale, or <c>null</c>
    /// when none was supplied or recognized.
    /// </summary>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <returns>The two-letter ISO language code (max 3 chars), or <c>null</c>.</returns>
    public static string? NormalizeIsoCode(string? languageIsoCode)
        => ResolveCulture(languageIsoCode)?.TwoLetterISOLanguageName;

    /// <summary>
    /// Applies <paramref name="languageIsoCode"/> to <paramref name="player"/> and persists any change
    /// to both the local <see cref="Account"/> and the canonical shared account store.
    /// </summary>
    /// <param name="player">The target player.</param>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resolved <see cref="CultureInfo"/>, or <c>null</c> when unsupported.</returns>
    public static async ValueTask<CultureInfo?> ApplyAsync(
        Player player,
        string? languageIsoCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (ResolveCulture(languageIsoCode) is not { } requestedCulture)
        {
            return null;
        }

        player.Culture = requestedCulture;
        var iso = requestedCulture.TwoLetterISOLanguageName;
        if (player.Account is not { } account
            || string.Equals(account.LanguageIsoCode, iso, StringComparison.OrdinalIgnoreCase))
        {
            return requestedCulture;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.Account is not { } lockedAccount
                || string.Equals(lockedAccount.LanguageIsoCode, iso, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lockedAccount.LanguageIsoCode = iso;
            try
            {
                if (player.PersistenceContext is not null)
                {
                    await player.SaveOwnContextAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger?.LogWarning(ex, "Could not save local LanguageIsoCode {Iso} for account {Account}.", iso, lockedAccount.LoginName);
            }

            if (SharedAccountStore.Current is { } sharedStore)
            {
                try
                {
                    var updated = await sharedStore.SetAccountLanguageAsync(lockedAccount.LoginName, iso, cancellationToken).ConfigureAwait(false);
                    if (!updated && sharedStore is IPersistenceContextProvider sharedProvider)
                    {
                        using var sharedContext = sharedProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                        if (await sharedContext.GetAccountByLoginNameAsync(lockedAccount.LoginName, cancellationToken).ConfigureAwait(false) is { } sharedAccount)
                        {
                            sharedAccount.LanguageIsoCode = iso;
                            await sharedContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    player.Logger?.LogWarning(ex, "Could not sync shared LanguageIsoCode {Iso} for account {Account}.", iso, lockedAccount.LoginName);
                }
            }
        }, cancellationToken).ConfigureAwait(false);

        return requestedCulture;
    }
}
