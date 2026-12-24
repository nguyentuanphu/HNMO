// <copyright file="LicenseValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// Result of verifying and parsing an HNMO license payload without reflection.
/// </summary>
/// <param name="Status">Detailed validation outcome.</param>
/// <param name="IsValid"><c>true</c> when the license is valid and active.</param>
/// <param name="MaximumPlayers">Maximum allowed concurrent players.</param>
/// <param name="Licensee">Licensee display name if parsed.</param>
/// <param name="Expires">Optional expiration date.</param>
/// <param name="Message">Human-readable validation message.</param>
/// <param name="Seasons">Optional list of allowed canonical season keys.</param>
/// <param name="Folders">Allowed concurrent folders clamped to 1..50.</param>
/// <param name="Features">Optional normalized list of licensed feature ids, or <c>null</c> for legacy licenses.</param>
/// <param name="FeatureAddonOnly"><c>true</c> when the license is explicitly marked as a commercial feature add-on at the base player tier.</param>
/// <param name="LicenceId">Optional signed licence identifier.</param>
/// <param name="Revision">Optional monotonic signed licence revision.</param>
/// <param name="LegacyAllowed">Optional signed flag governing legacy computer-name machine-ID compatibility (<c>false</c> forbids legacy IDs).</param>
/// <param name="OtherMachine">The computer id a genuine licence is bound to when it is not this computer's.</param>
public sealed record LicenseValidationResult(
    LicenseValidationStatus Status,
    bool IsValid,
    int MaximumPlayers,
    string? Licensee,
    DateOnly? Expires,
    string Message,
    IReadOnlyList<string>? Seasons = null,
    int Folders = 1,
    IReadOnlyList<string>? Features = null,
    bool FeatureAddonOnly = false,
    string? LicenceId = null,
    long? Revision = null,
    bool? LegacyAllowed = null,
    string? OtherMachine = null);
