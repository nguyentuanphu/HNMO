// <copyright file="SpecialServerId.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Values which are used in place of the number of a game server.</summary>
public enum SpecialServerId : byte
{
    /// <summary>The player is online, but doesn't want to be seen.</summary>
    Invisible = 0xFE,

    /// <summary>The player is offline.</summary>
    Offline = 0xFF,
}
