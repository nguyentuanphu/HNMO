// <copyright file="IPlayerInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

/// <summary>Player summary exposed by <see cref="IGameMapInfo"/>.</summary>
public interface IPlayerInfo
{
    /// <summary>Gets the character name.</summary>
    string CharacterName { get; }

    /// <summary>Gets the account login name.</summary>
    string AccountName { get; }

    /// <summary>Gets the X coordinate.</summary>
    byte LocationX { get; }

    /// <summary>Gets the Y coordinate.</summary>
    byte LocationY { get; }
}
