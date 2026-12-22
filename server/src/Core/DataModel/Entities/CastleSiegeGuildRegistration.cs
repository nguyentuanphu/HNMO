// <copyright file="CastleSiegeGuildRegistration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The registration of a guild for the castle siege.
/// </summary>
[AggregateRoot]
public class CastleSiegeGuildRegistration
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the guild.</summary>
    public Guid GuildId { get; set; }

    /// <summary>Gets or sets the name of the guild.</summary>
    public string GuildName { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of marks.</summary>
    public int Marks { get; set; }

    /// <summary>Gets or sets the order of the registration.</summary>
    public int RegistrationOrder { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.GuildName} (Marks={this.Marks}, Order={this.RegistrationOrder})";
}
