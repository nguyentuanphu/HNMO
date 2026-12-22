// <copyright file="Character.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;

/// <summary>
/// A character of a player.
/// </summary>
public class Character
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the class.</summary>
    [Required]
    public virtual CharacterClass? CharacterClass { get; set; }

    /// <summary>Gets or sets the slot of the character.</summary>
    public byte CharacterSlot { get; set; }

    /// <summary>Gets or sets the time of the creation.</summary>
    public DateTime CreateDate { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets the experience.</summary>
    public long Experience { get; set; }

    /// <summary>Gets or sets the master experience.</summary>
    public long MasterExperience { get; set; }

    /// <summary>Gets or sets the level-up points.</summary>
    public int LevelUpPoints { get; set; }

    /// <summary>Gets or sets the master level-up points.</summary>
    public int MasterLevelUpPoints { get; set; }

    /// <summary>Gets or sets the current map.</summary>
    [Required]
    public virtual GameMapDefinition? CurrentMap { get; set; }

    /// <summary>Gets or sets the x-coordinate on the map.</summary>
    public byte PositionX { get; set; }

    /// <summary>Gets or sets the y-coordinate on the map.</summary>
    public byte PositionY { get; set; }

    /// <summary>Gets or sets the number of player kills.</summary>
    public int PlayerKillCount { get; set; }

    /// <summary>Gets or sets the remaining seconds of the <see cref="State"/>.</summary>
    public int StateRemainingSeconds { get; set; }

    /// <summary>Gets or sets the hero state.</summary>
    public HeroState State { get; set; }

    /// <summary>Gets or sets the status.</summary>
    public CharacterStatus CharacterStatus { get; set; }

    /// <summary>Gets or sets the pose.</summary>
    public CharacterPose Pose { get; set; }

    /// <summary>Gets or sets the used fruit points.</summary>
    public int UsedFruitPoints { get; set; }

    /// <summary>Gets or sets the used negative fruit points.</summary>
    public int UsedNegFruitPoints { get; set; }

    /// <summary>Gets or sets the number of inventory extensions.</summary>
    public int InventoryExtensions { get; set; }

    /// <summary>Gets or sets the key configuration.</summary>
    public byte[]? KeyConfiguration { get; set; }

    /// <summary>Gets or sets the configuration of the helper.</summary>
    public byte[]? MuHelperConfiguration { get; set; }

    /// <summary>Gets or sets the name of the store.</summary>
    public string? StoreName { get; set; }

    /// <summary>Gets or sets a value indicating whether the store is open.</summary>
    public bool IsStoreOpened { get; set; }

    /// <summary>Gets the attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<StatAttribute> Attributes { get; protected set; } = null!;

    /// <summary>Gets the learned skills.</summary>
    [MemberOfAggregate]
    public virtual ICollection<SkillEntry> LearnedSkills { get; protected set; } = null!;

    /// <summary>Gets or sets the inventory with the worn items.</summary>
    [MemberOfAggregate]
    public virtual ItemStorage? Inventory { get; set; }

    /// <summary>Gets the drop groups.</summary>
    public virtual ICollection<DropItemGroup> DropItemGroups { get; protected set; } = null!;

    /// <summary>Gets the states of the quests.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CharacterQuestState> QuestStates { get; protected set; } = null!;

    /// <summary>Gets the letters.</summary>
    [MemberOfAggregate]
    public virtual IList<LetterHeader> Letters { get; protected set; } = null!;

    /// <summary>Gets the effects which end at a certain time.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CharacterTimedEffect> TimedEffects { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Name;
}
