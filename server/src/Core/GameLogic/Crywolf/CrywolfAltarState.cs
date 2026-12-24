// <copyright file="CrywolfAltarState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>The state of an altar.</summary>
public enum CrywolfAltarState
{
    /// <summary>Nobody protects it.</summary>
    None,

    /// <summary>It has a valid contract.</summary>
    Contracted,

    /// <summary>Somebody begins a contract.</summary>
    ContractAttempt,

    /// <summary>It has no contracts left.</summary>
    Disabled,
}
