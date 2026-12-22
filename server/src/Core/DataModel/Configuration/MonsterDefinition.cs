// <copyright file="MonsterDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>
/// The definition of a monster or an NPC.
/// </summary>
[Cloneable]
public partial class MonsterDefinition
{
    /// <summary>Gets or sets the number.</summary>
    [Display(AutoGenerateField = true)]
    public short Number { get; set; }

    /// <summary>Gets or sets the designation.</summary>
    public LocalizedString Designation { get; set; }

    /// <summary>Gets or sets a value indicating whether the monster is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the version which introduced the monster.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets the range of moves.</summary>
    public byte MoveRange { get; set; }

    /// <summary>Gets or sets the range of attacks.</summary>
    public byte AttackRange { get; set; }

    /// <summary>Gets or sets the range of the view.</summary>
    public short ViewRange { get; set; }

    /// <summary>Gets or sets the delay of moves.</summary>
    public TimeSpan MoveDelay { get; set; }

    /// <summary>Gets or sets the delay of attacks.</summary>
    public TimeSpan AttackDelay { get; set; }

    /// <summary>Gets or sets the delay of the respawn.</summary>
    public TimeSpan RespawnDelay { get; set; }

    /// <summary>Gets or sets the attribute.</summary>
    public byte Attribute { get; set; }

    /// <summary>Gets or sets the maximum number of dropped items.</summary>
    public int NumberOfMaximumItemDrops { get; set; }

    /// <summary>Gets or sets the window of the NPC.</summary>
    public NpcWindow NpcWindow { get; set; }

    /// <summary>Gets or sets the kind of the object.</summary>
    public NpcObjectKind ObjectKind { get; set; }

    /// <summary>Gets or sets the name of the type of the intelligence, if there is one.</summary>
    public string? IntelligenceTypeName { get; set; }

    /// <summary>Gets or sets the skill of attacks.</summary>
    public virtual Skill? AttackSkill { get; set; }

    /// <summary>Gets or sets the store of the merchant.</summary>
    [MemberOfAggregate]
    public virtual ItemStorage? MerchantStore { get; set; }

    /// <summary>Gets the craftings.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemCrafting.ItemCrafting> ItemCraftings { get; protected set; } = null!;

    /// <summary>Gets the drop groups.</summary>
    public virtual ICollection<DropItemGroup> DropItemGroups { get; protected set; } = null!;

    /// <summary>Gets the attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MonsterAttribute> Attributes { get; protected set; } = null!;

    /// <summary>Gets the quests.</summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestDefinition> Quests { get; protected set; } = null!;

    /// <summary>Gets the buffs.</summary>
    [MemberOfAggregate]
    public virtual ICollection<Buff> Buffs { get; protected set; } = null!;

    /// <summary>Gets the value of an attribute.</summary>
    /// <param name="key">The attribute.</param>
    /// <returns>The value of the first attribute with this definition.</returns>
    /// <exception cref="InvalidOperationException">The monster does not have the attribute.</exception>
    public float this[AttributeDefinition key] => this.Attributes.First(x => x.AttributeDefinition == key).Value;

    /// <inheritdoc />
    public override string ToString() => $"{this.Designation} ({this.Number})";
}
