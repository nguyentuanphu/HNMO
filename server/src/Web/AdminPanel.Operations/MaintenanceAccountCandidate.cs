// <copyright file="MaintenanceAccountCandidate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Dry-run preview entry for an inactive/empty account eligible for maintenance cleanup.
/// It has no characters and no coins, or it would not be one.
/// </summary>
/// <param name="AccountId">Account identifier.</param>
/// <param name="LoginName">Account login name.</param>
/// <param name="RegistrationDateUtc">UTC registration timestamp.</param>
/// <param name="VaultItemCount">Number of items currently stored in the account vault.</param>
public sealed record MaintenanceAccountCandidate(
    Guid AccountId,
    string LoginName,
    DateTime RegistrationDateUtc,
    int VaultItemCount)
{
    /// <summary>Gets the last sign-in, if one is known. Without one the registration counts.</summary>
    public DateTime? LastSignInUtc { get; init; }

    /// <summary>Gets the whole days since the last sign-in, or since the registration.</summary>
    public int InactiveDays { get; init; }

    /// <summary>Gets a value indicating whether the player is online right now. Then the account isn't touched.</summary>
    public bool IsOnline { get; init; }

    /// <summary>Gets the names of the items in the vault which would go with the account.</summary>
    public IReadOnlyList<string> VaultItems { get; init; } = [];
}
