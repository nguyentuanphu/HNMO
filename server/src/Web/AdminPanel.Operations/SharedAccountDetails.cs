// <copyright file="SharedAccountDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.ComponentModel.DataAnnotations;

/// <summary>Values of an account which belong to all seasons, besides its password, state and coins.</summary>
/// <param name="EMail">The e-mail address; empty for none.</param>
/// <param name="LanguageIsoCode">The language code of the game messages.</param>
/// <param name="ChatBanUntil">The end of a chat ban (UTC); <see langword="null"/> for none.</param>
/// <param name="SecurityCode">A new security code; empty to keep the current one.</param>
public sealed record SharedAccountDetails(string? EMail, string? LanguageIsoCode, DateTime? ChatBanUntil, string? SecurityCode)
{
    /// <summary>Finds the first value which can't be saved among those which differ from the shown ones.</summary>
    /// <param name="shown">The values which the user saw before the change.</param>
    /// <returns>The problem.</returns>
    public SharedAccountDetailsProblem Check(SharedAccountDetails shown)
    {
        var email = this.EMail?.Trim() ?? string.Empty;
        if (this.EMail != shown.EMail && email.Length > 0 && !new EmailAddressAttribute().IsValid(email))
        {
            return SharedAccountDetailsProblem.EMail;
        }

        var language = this.LanguageIsoCode?.Trim() ?? string.Empty;
        if (this.LanguageIsoCode != shown.LanguageIsoCode && (language.Length is < 2 or > 3 || !language.All(char.IsAsciiLetter)))
        {
            return SharedAccountDetailsProblem.Language;
        }

        return this.SecurityCode is { Length: > 0 and (< 3 or > 10) }
            ? SharedAccountDetailsProblem.SecurityCode
            : SharedAccountDetailsProblem.None;
    }
}
