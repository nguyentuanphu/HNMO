// <copyright file="MapFieldState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.EasyForm;

/// <summary>What the game's terrain says about one field of a map.</summary>
public enum MapFieldState
{
    /// <summary>Everybody can stand here.</summary>
    Free,

    /// <summary>Players can stand here, but nobody can fight.</summary>
    SafeZone,

    /// <summary>A wall or another obstacle.</summary>
    Wall,

    /// <summary>Water.</summary>
    Water,

    /// <summary>There is no ground.</summary>
    NoGround,
}
