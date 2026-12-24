// <copyright file="SharedAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Entities;

/// <summary>What the realms share of an account.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
/// <param name="LoginName">The login name.</param>
/// <param name="PasswordHash">The hash of the password.</param>
/// <param name="SecurityCode">The security code.</param>
/// <param name="EMail">The mail address.</param>
/// <param name="State">The state.</param>
/// <param name="LanguageIsoCode">The language, if one was chosen.</param>
/// <param name="ChatBanUntil">When the player can chat again, if that's forbidden.</param>
/// <param name="Coins">The coins.</param>
public sealed record SharedAccount(string LoginName, string PasswordHash, string SecurityCode, string EMail, AccountState State, string? LanguageIsoCode, DateTime? ChatBanUntil, CoinBalances Coins);
