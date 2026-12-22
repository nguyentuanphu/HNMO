// <copyright file="Guild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A guild. Its base class with the name is still missing.
/// </summary>
[AggregateRoot]
public class Guild
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets the members.</summary>
    public virtual ICollection<GuildMember> Members { get; protected set; } = null!;
}
