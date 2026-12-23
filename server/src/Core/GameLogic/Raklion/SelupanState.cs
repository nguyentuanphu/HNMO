// <copyright file="SelupanState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>How far the fight against Selupan is. Unconfirmed: all names and numbers.</summary>
public enum SelupanState
{
    /// <summary>Selupan is not there.</summary>
    None,

    /// <summary>Selupan is about to come.</summary>
    Standby,

    /// <summary>Selupan fights with its pattern 1.</summary>
    Pattern1,

    /// <summary>Selupan fights with its pattern 2.</summary>
    Pattern2,

    /// <summary>Selupan fights with its pattern 3.</summary>
    Pattern3,

    /// <summary>Selupan fights with its pattern 4.</summary>
    Pattern4,

    /// <summary>Selupan fights with its pattern 5.</summary>
    Pattern5,

    /// <summary>Selupan fights with its pattern 6.</summary>
    Pattern6,

    /// <summary>Selupan fights with its pattern 7.</summary>
    Pattern7,

    /// <summary>Selupan is dead.</summary>
    Dead,
}
