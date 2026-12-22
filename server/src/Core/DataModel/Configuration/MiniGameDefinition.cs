// <copyright file="MiniGameDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The definition of a mini game.
/// </summary>
[Cloneable]
public partial class MiniGameDefinition
{
    /// <summary>Gets or sets the type of the mini game.</summary>
    public MiniGameType Type { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the mini game is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the version which introduced the mini game.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the level of the game.</summary>
    public byte GameLevel { get; set; }

    /// <summary>Gets or sets the policy for the creation of maps.</summary>
    public MiniGameMapCreationPolicy MapCreationPolicy { get; set; }

    /// <summary>Gets or sets the duration of entering.</summary>
    public TimeSpan EnterDuration { get; set; }

    /// <summary>Gets or sets the duration of the game.</summary>
    public TimeSpan GameDuration { get; set; }

    /// <summary>Gets or sets the duration of the exit.</summary>
    public TimeSpan ExitDuration { get; set; }

    /// <summary>Gets or sets the maximum number of players.</summary>
    public int MaximumPlayerCount { get; set; }

    /// <summary>Gets or sets the minimum number of players.</summary>
    public int MinimumPlayerCount { get; set; }

    /// <summary>Gets or sets a value indicating whether statistics of the ranking are saved.</summary>
    public bool SaveRankingStatistics { get; set; }

    /// <summary>Gets or sets a value indicating whether a master class is required.</summary>
    public bool RequiresMasterClass { get; set; }

    /// <summary>Gets or sets the minimum level of characters.</summary>
    public int MinimumCharacterLevel { get; set; }

    /// <summary>Gets or sets the maximum level of characters.</summary>
    public int MaximumCharacterLevel { get; set; }

    /// <summary>Gets or sets the minimum level of special characters.</summary>
    public int MinimumSpecialCharacterLevel { get; set; }

    /// <summary>Gets or sets the maximum level of special characters.</summary>
    public int MaximumSpecialCharacterLevel { get; set; }

    /// <summary>Gets or sets the level of the ticket.</summary>
    public int TicketItemLevel { get; set; }

    /// <summary>Gets or sets the fee for the entrance.</summary>
    public int EntranceFee { get; set; }

    /// <summary>Gets or sets a value indicating whether player killers are allowed to enter.</summary>
    public bool ArePlayerKillersAllowedToEnter { get; set; }

    /// <summary>Gets or sets a value indicating whether parties are allowed.</summary>
    public bool AllowParty { get; set; }

    /// <summary>Gets or sets the entrance.</summary>
    [Required]
    public virtual ExitGate? Entrance { get; set; }

    /// <summary>Gets or sets the ticket.</summary>
    public virtual ItemDefinition? TicketItem { get; set; }

    /// <summary>Gets or sets the free ticket.</summary>
    public virtual ItemDefinition? FreeTicketItem { get; set; }

    /// <summary>Gets the rewards.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameReward> Rewards { get; protected set; } = null!;

    /// <summary>Gets the waves of monsters.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameSpawnWave> SpawnWaves { get; protected set; } = null!;

    /// <summary>Gets the changes during the game.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameChangeEvent> ChangeEvents { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Name.ToString() ?? string.Empty;
}
