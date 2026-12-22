// <copyright file="GuildMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A member of a guild. It has the same id as its character.
/// </summary>
public class GuildMember
{
    /// <summary>Initializes a new instance of the <see cref="GuildMember"/> class.</summary>
    public GuildMember()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GuildMember"/> class.</summary>
    /// <param name="id">The id.</param>
    public GuildMember(Guid id)
    {
        this.Id = id;
    }

    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the guild.</summary>
    public Guid GuildId { get; set; }

    /// <summary>Gets or sets the position in the guild.</summary>
    public GuildPosition Status { get; set; }
}
