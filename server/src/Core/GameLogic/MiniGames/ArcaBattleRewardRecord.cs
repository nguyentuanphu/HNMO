// <copyright file="ArcaBattleRewardRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Delivery status for one Arca Battle winner reward entry.</summary>
public enum ArcaBattleRewardStatus
{
    /// <summary>Reward is owed and waiting for delivery or retry.</summary>
    Pending = 0,

    /// <summary>Delivery is currently in flight.</summary>
    InProgress = 1,

    /// <summary>Reward has been delivered and must never be granted again.</summary>
    Granted = 2,

    /// <summary>Delivery outcome is unknown (e.g. error after save or crash mid-flight); held for reconciliation and never retried blindly.</summary>
    Unknown = 3,
}

/// <summary>Durable per-player, per-battle Arca Battle winner reward record.</summary>
public sealed class ArcaBattleRewardRecord
{
    /// <summary>Gets or sets the unique battle identifier.</summary>
    public string BattleId { get; set; } = string.Empty;

    /// <summary>Gets or sets the winning character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the winning guild name.</summary>
    public string GuildName { get; set; } = string.Empty;

    /// <summary>Gets or sets the fixed idempotent delivery key (<c>arca-reward:{battleId}:{characterName}</c>) saved alongside the reward.</summary>
    public string DeliveryKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the winning guild's final score.</summary>
    public int WinnerScore { get; set; }

    /// <summary>Gets or sets the delivery status.</summary>
    public ArcaBattleRewardStatus Status { get; set; }

    /// <summary>Gets or sets when the reward was recorded in UTC.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>Gets or sets when the reward was granted in UTC, if granted.</summary>
    public DateTime? GrantedAtUtc { get; set; }
}
