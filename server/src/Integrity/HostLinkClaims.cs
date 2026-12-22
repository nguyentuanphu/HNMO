// <copyright file="HostLinkClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>
/// Parsed and cryptographically verified claims decoded from an HNMO Hub host-link receipt payload.
/// </summary>
/// <param name="Version">Schema version (<c>1</c>).</param>
/// <param name="Issuer">Expected issuer (<c>hnmo-hub</c>).</param>
/// <param name="AccountId">Hub account identifier.</param>
/// <param name="MaskedEmail">Masked email string for display, if present.</param>
/// <param name="AuthMethods">Authenticated sign-in methods for the account.</param>
/// <param name="Machine">Primary bound machine ID.</param>
/// <param name="LegacyMachine">Legacy bound machine ID, if any.</param>
/// <param name="Folder">Bound save-folder identity code, if any.</param>
/// <param name="Revision">Monotonic Hub link revision.</param>
/// <param name="IssuedAtUtc">Required issuance UTC timestamp.</param>
/// <param name="ExpiresAtUtc">Required expiration UTC timestamp.</param>
/// <param name="UnlimitedSeasons">Whether the linked account unlocks unlimited seasons.</param>
/// <param name="Nonce">Optional PKCE nonce bound during <c>/api/auth/client/exchange</c>.</param>
/// <param name="AuthMethod">Receipt issuing authentication method (<c>google-relay</c> or <c>account</c>), if present.</param>
/// <param name="Purpose">Receipt purpose claim (<c>admin</c> or <c>account</c>), if present.</param>
/// <param name="SignedInAtUtc">When the host last signed in to the account (a background refresh is not a sign-in), if the Hub says so.</param>
public sealed record HostLinkClaims(
    int Version,
    string Issuer,
    string AccountId,
    string? MaskedEmail,
    IReadOnlyList<string> AuthMethods,
    string? Machine,
    string? LegacyMachine,
    string? Folder,
    long Revision,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    bool UnlimitedSeasons,
    string? Nonce = null,
    string? AuthMethod = null,
    string? Purpose = null,
    DateTimeOffset? SignedInAtUtc = null);
