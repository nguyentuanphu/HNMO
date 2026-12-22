// <copyright file="FriendViewItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A friend of a character with the names of both.</summary>
public class FriendViewItem : Friend
{
    /// <summary>Gets or sets the name of the character.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the friend.</summary>
    public string FriendName { get; set; } = string.Empty;
}
