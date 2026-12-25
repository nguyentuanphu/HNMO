// <copyright file="CharacterName.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>The part of a character which the servers for guilds and friends may read.</summary>
public class CharacterName
{
    /// <summary>Gets or sets the identifier of the character.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;
}
