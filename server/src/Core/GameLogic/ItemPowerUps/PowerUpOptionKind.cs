// <copyright file="PowerUpOptionKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The kinds of item options which have rules of their own.
/// </summary>
public enum PowerUpOptionKind
{
    /// <summary>Any other kind.</summary>
    Other,

    /// <summary>The normal option.</summary>
    Normal,

    /// <summary>An excellent option.</summary>
    Excellent,

    /// <summary>The bonus option of an ancient item.</summary>
    AncientBonus,
}
