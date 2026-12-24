// <copyright file="GamePictureKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.GamePictures;

/// <summary>The things of the game which have a picture and a name instead of a bare number.</summary>
public enum GamePictureKind
{
    /// <summary>An item (group and number).</summary>
    Item,

    /// <summary>A person or object of the game which players can talk to.</summary>
    Npc,

    /// <summary>A monster.</summary>
    Monster,

    /// <summary>A map.</summary>
    Map,

    /// <summary>A skill.</summary>
    Skill,
}
