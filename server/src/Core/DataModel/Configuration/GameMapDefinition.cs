// <copyright file="GameMapDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The definition of a map.
/// </summary>
[Cloneable]
public partial class GameMapDefinition
{
    /// <summary>Gets or sets the number.</summary>
    [Display(AutoGenerateField = true)]
    public short Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the map is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the version which introduced the map.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets the terrain data.</summary>
    public byte[]? TerrainData { get; set; }

    /// <summary>Gets the variants of the terrain.</summary>
    [MemberOfAggregate]
    public virtual ICollection<GameMapTerrainVariant> TerrainVariants { get; protected set; } = null!;

    /// <summary>Gets the areas in which monsters appear.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MonsterSpawnArea> MonsterSpawns { get; protected set; } = null!;

    /// <summary>Gets the gates which lead to other gates.</summary>
    [MemberOfAggregate]
    public virtual ICollection<EnterGate> EnterGates { get; protected set; } = null!;

    /// <summary>Gets or sets the multiplier of the experience.</summary>
    public double ExpMultiplier { get; set; }

    /// <summary>Gets or sets the discriminator.</summary>
    public int Discriminator { get; set; }

    /// <summary>Gets or sets the map of the safezone.</summary>
    [Required]
    public virtual GameMapDefinition? SafezoneMap { get; set; }

    /// <summary>Gets or sets the battle zone.</summary>
    [MemberOfAggregate]
    public virtual BattleZoneDefinition? BattleZone { get; set; }

    /// <summary>Gets the gates which are targets of others.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ExitGate> ExitGates { get; protected set; } = null!;

    /// <summary>Gets the drop groups.</summary>
    public virtual ICollection<DropItemGroup> DropItemGroups { get; protected set; } = null!;

    /// <summary>Gets the requirements of the map.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRequirement> MapRequirements { get; protected set; } = null!;

    /// <summary>Gets the power-ups of the characters.</summary>
    [MemberOfAggregate]
    public virtual ICollection<PowerUpDefinition> CharacterPowerUpDefinitions { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => $"{this.Number} - {this.Name}";
}
