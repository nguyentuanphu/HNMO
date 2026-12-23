// <copyright file="CastleSiegeTaxType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>What the owner of the castle takes money for.</summary>
/// <remarks>Unconfirmed: the numbers are those of the client.</remarks>
public enum CastleSiegeTaxType : byte
{
    /// <summary>It's not known.</summary>
    Undefined = 0,

    /// <summary>Combining items.</summary>
    ChaosMachine = 1,

    /// <summary>Buying in shops.</summary>
    Store = 2,

    /// <summary>Entering the hunting zone.</summary>
    HuntingZoneEntranceFee = 3,
}
