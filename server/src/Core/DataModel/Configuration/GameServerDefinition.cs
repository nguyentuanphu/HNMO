// <copyright file="GameServerDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using System.Globalization;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The definition of a game server.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class GameServerDefinition
{
    /// <summary>Gets or sets the id of the server.</summary>
    public byte ServerID { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the experience rate.</summary>
    public float ExperienceRate { get; set; }

    /// <summary>Gets or sets a value indicating whether fights between players are enabled.</summary>
    public bool PvpEnabled { get; set; } = true;

    /// <summary>Gets or sets the configuration of the server.</summary>
    [Required]
    public virtual GameServerConfiguration? ServerConfiguration { get; set; }

    /// <summary>Gets or sets the configuration of the game.</summary>
    [Required]
    public virtual GameConfiguration? GameConfiguration { get; set; }

    /// <summary>Gets the endpoints.</summary>
    [MemberOfAggregate]
    public virtual ICollection<GameServerEndpoint> Endpoints { get; protected set; } = null!;

    /// <summary>Gets the requirements for joining.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRequirement> JoinRequirements { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"#{this.ServerID} - {this.Description}");
}
