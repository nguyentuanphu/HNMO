// <copyright file="MountPendingOperation.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MountChain;

using HNMO.GameLogic.PlugIns.GiftCodes;

/// <summary>
/// A craft or salvage whose bag and Zen are written to the database under <see cref="OperationId"/>, noted here before
/// that write. The shards are changed only when the database has the receipt of the operation, so that after a stop in
/// between the bag and the shards still agree: with the receipt the change is made, without it the note is dropped.
/// </summary>
public sealed class MountPendingOperation
{
    /// <summary>Gets or sets the identifier of the receipt in the database.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the tier ID.</summary>
    public string TierId { get; set; } = string.Empty;

    /// <summary>Gets or sets the shards which the salvage gives; 0 for a craft.</summary>
    public int ShardsGiven { get; set; }

    /// <summary>Gets or sets a value indicating whether the given shards come from a bound mount.</summary>
    public bool BoundShards { get; set; }

    /// <summary>Gets or sets the shards which the craft takes; 0 for a salvage.</summary>
    public int ShardsTaken { get; set; }

    /// <summary>Gets or sets the character which gets <see cref="Reward"/>.</summary>
    public string CharacterId { get; set; } = string.Empty;

    /// <summary>Gets or sets the crafted mount, or <c>null</c> for a salvage.</summary>
    public GiftCodeOwedReward? Reward { get; set; }

    /// <summary>Gets or sets when the operation started.</summary>
    public DateTime StartedAtUtc { get; set; }
}
