// <copyright file="GiftCodeOwedReward.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GiftCodes;

using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>
/// Zen and items of a redemption which wait for the character to be in the game with room in the bag.
/// </summary>
public sealed class GiftCodeOwedReward
{
    /// <summary>Gets or sets the reference; it makes the reward count once.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>Gets or sets the code's id.</summary>
    public string CodeId { get; set; } = string.Empty;

    /// <summary>Gets or sets the code which was entered.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets or sets the zen.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the items.</summary>
    public List<GiftCodeItem> Items { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether this is a gift code redemption (K3). Only then are the items tagged as
    /// gifts. Other features that deliver through <see cref="GiftCodeRewards.GiveGoodsAsync"/> (Jewel Bank withdrawals,
    /// market purchases, escrow deliveries, ...) hand over the player's own goods, which must stay plain items.
    /// </summary>
    public bool IsGiftCode { get; set; }

    /// <summary>
    /// Gets or sets whether the items are bound, as saved with the code (K3). <see langword="null"/> (a code saved
    /// before K3) uses the host's default.
    /// </summary>
    public bool? Bound { get; set; }

    /// <summary>
    /// Gets or sets the serial of a bound item that went into this reward (K3), e.g. a bound leftover in a combine.
    /// When that item is still bound at delivery, every item of the reward is bound with its tag. Kept in the saved
    /// waiting reward, so a reward delivered later is bound too.
    /// </summary>
    public Guid? BoundSourceSerial { get; set; }

    /// <summary>Gets or sets the admin who saved the code (K3 gift trace).</summary>
    public string? GrantedBy { get; set; }

    /// <summary>Gets or sets the reason saved with the code (K3 gift trace).</summary>
    public string? Reason { get; set; }
}
