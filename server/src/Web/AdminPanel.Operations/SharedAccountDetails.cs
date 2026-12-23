// <copyright file="SharedAccountDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Values of an account which belong to all seasons, besides its password, state and coins.</summary>
/// <param name="EMail">The e-mail address; empty for none.</param>
/// <param name="LanguageIsoCode">The language code of the game messages.</param>
/// <param name="ChatBanUntil">The end of a chat ban (UTC); <see langword="null"/> for none.</param>
/// <param name="SecurityCode">A new security code; empty to keep the current one.</param>
public sealed record SharedAccountDetails(string? EMail, string? LanguageIsoCode, DateTime? ChatBanUntil, string? SecurityCode);
