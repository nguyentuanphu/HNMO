// <copyright file="CrywolfEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>The effects on the altars and the characters of Crywolf. The numbers are those of the client.</summary>
/// <remarks>The statue has none. Its shield is only a number in the message about the altars.</remarks>
public enum CrywolfEffect : byte
{
    /// <summary>No effect.</summary>
    None = 0,

    /// <summary>The altar is free.</summary>
    AltarEnabled = 21,

    /// <summary>The altar has no contract left.</summary>
    AltarDisabled = 22,

    /// <summary>The contract is valid.</summary>
    AltarContracted = 23,

    /// <summary>An elf tries to get the contract.</summary>
    AltarAttempt = 24,

    /// <summary>The character is hidden.</summary>
    NpcHidden = 27,
}
