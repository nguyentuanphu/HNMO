// <copyright file="GremoryCaseReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

/// <summary>Where a Gremory Case reward is kept (the reference suite's storage type).</summary>
public enum GremoryCaseStorage
{
    /// <summary>Account-wide: every character of the account sees it (reference type 1, "server").</summary>
    Account = 1,

    /// <summary>One character's own storage (reference type 2).</summary>
    Character = 2,
}

/// <summary>Where a Gremory Case reward came from (the reference suite keeps a "reward source" number).</summary>
public enum GremoryCaseSource
{
    /// <summary>Anything else.</summary>
    Other = 0,

    /// <summary>A gift of the host or a host-delegated admin (K3 rules).</summary>
    Gift = 1,

    /// <summary>A Blood Castle reward that didn't fit in the bag.</summary>
    BloodCastle = 2,

    /// <summary>A Devil Square reward that didn't fit in the bag.</summary>
    DevilSquare = 3,

    /// <summary>A Chaos Castle reward that didn't fit in the bag.</summary>
    ChaosCastle = 4,

    /// <summary>An Illusion Temple reward that didn't fit in the bag.</summary>
    IllusionTemple = 5,

    /// <summary>Another mini game's reward that didn't fit in the bag.</summary>
    MiniGame = 6,
}

/// <summary>
/// One Gremory Case reward as it is stored (the JSON detail of its waiting row in the Realm's own database).
/// </summary>
public sealed class GremoryCaseReward
{
    /// <summary>Gets or sets the format version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the Realm (season) whose database keeps the reward: <c>s6</c> or <c>s9</c>.</summary>
    public string Realm { get; set; } = string.Empty;

    /// <summary>Gets or sets the storage.</summary>
    public GremoryCaseStorage Storage { get; set; }

    /// <summary>Gets or sets the character of a character reward.</summary>
    public Guid? CharacterId { get; set; }

    /// <summary>Gets or sets the character's name when the reward was added (for the admin panel).</summary>
    public string? CharacterName { get; set; }

    /// <summary>Gets or sets the reward source.</summary>
    public GremoryCaseSource Source { get; set; }

    /// <summary>Gets or sets the random auth code (1 to 2,147,483,647) which a claim must name.</summary>
    public int AuthCode { get; set; }

    /// <summary>Gets or sets the item.</summary>
    public GremoryCaseItem Item { get; set; } = new();

    /// <summary>Gets or sets when the reward was received (Unix milliseconds, UTC).</summary>
    public long ReceivedAtUnixMs { get; set; }

    /// <summary>Gets or sets when the reward expires (Unix milliseconds, UTC); <c>null</c> = never.</summary>
    public long? ExpiresAtUnixMs { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is a gift (K3: gets a gift tag when claimed).</summary>
    public bool IsGift { get; set; }

    /// <summary>Gets or sets a value indicating whether the gift item is bound when claimed.</summary>
    public bool Bound { get; set; }

    /// <summary>Gets or sets who gave it (the admin's login, or the event).</summary>
    public string GrantedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the reason (gifts: the admin's reason).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether the reward is expired at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns><c>true</c> when expired.</returns>
    public bool IsExpired(DateTime nowUtc)
        => this.ExpiresAtUnixMs is { } expires && new DateTimeOffset(nowUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() >= expires;

    /// <summary>Gets the English and Vietnamese names of a source.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The names.</returns>
    public static (string En, string Vi) SourceName(GremoryCaseSource source) => source switch
    {
        GremoryCaseSource.Gift => ("Gift", "Quà tặng"),
        GremoryCaseSource.BloodCastle => ("Blood Castle", "Huyết Lâu"),
        GremoryCaseSource.DevilSquare => ("Devil Square", "Quảng Trường Quỷ"),
        GremoryCaseSource.ChaosCastle => ("Chaos Castle", "Hỗn Nguyên Lâu"),
        GremoryCaseSource.IllusionTemple => ("Illusion Temple", "Đền Ảo Ảnh"),
        GremoryCaseSource.MiniGame => ("Event", "Sự kiện"),
        _ => ("Reward", "Phần thưởng"),
    };
}

/// <summary>A reward with its id, as listed.</summary>
/// <param name="Id">The reward's id (its waiting row).</param>
/// <param name="Reward">The reward.</param>
/// <param name="CreatedAtUtc">When its row was written.</param>
public sealed record GremoryCaseEntry(Guid Id, GremoryCaseReward Reward, DateTime CreatedAtUtc);
