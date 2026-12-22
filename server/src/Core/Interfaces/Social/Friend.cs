// <copyright file="Friend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A friend of a character.</summary>
public class Friend
{
    /// <summary>Gets or sets the identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the identifier of the character.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the identifier of the friend.</summary>
    public Guid FriendId { get; set; }

    /// <summary>Gets or sets a value indicating whether the request was accepted.</summary>
    public bool Accepted { get; set; }

    /// <summary>Gets or sets a value indicating whether the request waits for an answer.</summary>
    public bool RequestOpen { get; set; }
}
