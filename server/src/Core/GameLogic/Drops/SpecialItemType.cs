// <copyright file="SpecialItemType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What a drop group gives.
/// </summary>
public enum SpecialItemType
{
    /// <summary>No special type. Without an own list, the group gives nothing.</summary>
    None,

    /// <summary>An item of an ancient set.</summary>
    Ancient,

    /// <summary>An item with excellent options.</summary>
    Excellent,

    /// <summary>A normal item which fits the level of the monster.</summary>
    RandomItem,

    /// <summary>An item with sockets which fits the level of the monster.</summary>
    SocketItem,

    /// <summary>Money.</summary>
    Money,

    /// <summary>A jewel. Without an own list, the group gives nothing.</summary>
    Jewel,
}
