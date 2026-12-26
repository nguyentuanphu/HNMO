// <copyright file="EscrowLapsedReservation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>
/// A reservation of a contract paid from player to player whose time ran out. The buyer can still open a dispute for
/// <see cref="DisputeTime"/>; the entry goes when the dispute runs, when an admin settled it, or unused after that time.
/// </summary>
public sealed class EscrowLapsedReservation
{
    /// <summary>
    /// The time in which the buyer can open a dispute after the reservation ended.
    /// </summary>
    public static readonly TimeSpan DisputeTime = TimeSpan.FromHours(24);

    /// <summary>Gets or sets the identifier.</summary>
    public string Id { get; set; } = "LR-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>Gets or sets the account of the buyer.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the character of the buyer.</summary>
    public string BuyerCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets the transfer text which this buyer got.</summary>
    public string PaymentReference { get; set; } = string.Empty;

    /// <summary>Gets or sets when the contract was reserved.</summary>
    public DateTime? ReservedAtUtc { get; set; }

    /// <summary>Gets or sets when the reservation ended.</summary>
    public DateTime LapsedAtUtc { get; set; }

    /// <summary>Gets or sets when the buyer opened a dispute which couldn't start yet; <c>null</c> if there is none.</summary>
    public DateTime? ClaimedAtUtc { get; set; }

    /// <summary>Gets or sets the reason of the buyer.</summary>
    public string ClaimReason { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the buyer can still open a dispute.</summary>
    /// <param name="utcNow">The current time.</param>
    /// <returns><see langword="true"/> within the time.</returns>
    public bool CanDispute(DateTime utcNow) => utcNow < this.LapsedAtUtc + DisputeTime;
}
