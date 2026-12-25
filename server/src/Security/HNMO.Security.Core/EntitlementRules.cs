// <copyright file="EntitlementRules.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// The rules for the limits of a server. The native library and the programs are built from this one source, so both always give
/// the same answer. A server always runs: the worst answer is the free server with ten players.
/// </summary>
public static class EntitlementRules
{
    /// <summary>Works out the limits with the keys built into this library.</summary>
    /// <param name="query">What is known.</param>
    /// <returns>The limits and the reason.</returns>
    public static EntitlementAnswer Evaluate(EntitlementQuery query) => Evaluate(query, SecurityKeys.Licences, SecurityKeys.Documents);

    /// <summary>Whether one more player may enter.</summary>
    /// <param name="query">What is known.</param>
    /// <param name="othersInGame">The players who are in the game already.</param>
    /// <returns>Whether there is a place, and the limits it was decided with.</returns>
    public static (bool IsAdmitted, EntitlementAnswer Limits) Admit(EntitlementQuery query, int othersInGame)
    {
        var limits = Evaluate(query);
        return (othersInGame >= 0 && othersInGame < limits.MaximumPlayers, limits);
    }

    /// <summary>Works out the limits.</summary>
    /// <param name="query">What is known.</param>
    /// <param name="licenceKeys">The keys a licence may be signed with.</param>
    /// <param name="documentKeys">The keys of the hub's other documents.</param>
    /// <returns>The limits and the reason.</returns>
    internal static EntitlementAnswer Evaluate(EntitlementQuery query, IReadOnlyList<byte[]> licenceKeys, IReadOnlyList<byte[]> documentKeys)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Licence is not { Length: > 0 })
        {
            // Changed files change nothing for a free server's limits, but the host has to know.
            return EntitlementAnswer.Free(IsChanged(query.Package) ? EntitlementReason.PackageChanged : EntitlementReason.NoLicence);
        }

        var licence = SecurityLicenseParser.VerifyWithKeys(
            query.Licence, licenceKeys, query.MachineId, query.Today, query.LegacyMachineId, query.Season, query.IsLegacyRetired);
        if (query.KeepsPlanOnNewComputer && licence is { IsValid: false, OtherMachine: { Length: > 0 } boundTo })
        {
            licence = SecurityLicenseParser.VerifyWithKeys(query.Licence, licenceKeys, boundTo, query.Today, null, query.Season, legacyRetired: false);
        }

        if (!licence.IsValid)
        {
            return EntitlementAnswer.Free(IsChanged(query.Package) ? EntitlementReason.PackageChanged : ReasonOf(licence.Status));
        }

        var isPaid = licence.MaximumPlayers > SecurityLicenseParser.DefaultMaximumPlayers
            || licence.Folders > SecurityLicenseParser.DefaultFolders
            || licence.FeatureAddonOnly
            || licence.Features is { Count: > 0 };
        if (IsChanged(query.Package))
        {
            return EntitlementAnswer.Free(EntitlementReason.PackageChanged, isPaid);
        }

        if (query.IsWithdrawn || IsListedAsWithdrawn(query.WithdrawalList, licence.LicenceId, documentKeys))
        {
            return EntitlementAnswer.Free(EntitlementReason.Withdrawn);
        }

        if (query.IsConfirmationOverdue)
        {
            return EntitlementAnswer.Free(EntitlementReason.NotConfirmed, isPaid);
        }

        return new EntitlementAnswer(
            EntitlementReason.Licensed,
            Math.Max(1, licence.MaximumPlayers),
            Math.Clamp(licence.Folders, SecurityLicenseParser.DefaultFolders, SecurityLicenseParser.MaximumFolders),
            isPaid);
    }

    // A list that can't be read, or isn't genuine, changes nothing.
    private static bool IsListedAsWithdrawn(byte[]? list, string? licenceId, IReadOnlyList<byte[]> keys)
        => list is { Length: > 0 }
            && !string.IsNullOrEmpty(licenceId)
            && SignedHubDocument.TryReadWithdrawals(list, keys, out _, out var ids)
            && ids.Contains(licenceId);

    // Only a developer's build may come without a signed list of files.
    private static bool IsChanged(SecurityIntegrityStatus package)
#if HNMO_OFFICIAL_RELEASE
        => package is not SecurityIntegrityStatus.Ok;
#else
        => package is not (SecurityIntegrityStatus.Ok or SecurityIntegrityStatus.Unsigned);
#endif

    private static EntitlementReason ReasonOf(LicenseValidationStatus status) => status switch
    {
        LicenseValidationStatus.Missing => EntitlementReason.NoLicence,
        LicenseValidationStatus.InvalidSignature => EntitlementReason.LicenceNotGenuine,
        LicenseValidationStatus.Expired => EntitlementReason.LicenceExpired,
        LicenseValidationStatus.MachineMismatch => EntitlementReason.OtherComputer,
        LicenseValidationStatus.SeasonMismatch => EntitlementReason.OtherSeason,
        _ => EntitlementReason.LicenceUnreadable,
    };
}
