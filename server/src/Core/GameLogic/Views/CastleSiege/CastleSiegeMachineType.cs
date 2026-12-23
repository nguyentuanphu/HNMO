// <copyright file="CastleSiegeMachineType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>The siege machines.</summary>
/// <remarks>Unconfirmed: the numbers are those of the client.</remarks>
public enum CastleSiegeMachineType : byte
{
    /// <summary>The one of the attackers.</summary>
    Attack = 1,

    /// <summary>The one of the defenders.</summary>
    Defense = 2,
}
