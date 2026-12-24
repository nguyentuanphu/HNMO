// <copyright file="BlockKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What is blocked.</summary>
public enum BlockKind
{
    /// <summary>The login of an account.</summary>
    Account,

    /// <summary>The choice of a character.</summary>
    Character,

    /// <summary>The chat of an account.</summary>
    AccountMute,

    /// <summary>The chat of a character.</summary>
    CharacterMute,

    /// <summary>The login from an address.</summary>
    Address,

    /// <summary>The login from a device.</summary>
    Device,
}
