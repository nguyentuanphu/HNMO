// <copyright file="SpecialItemType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The types of items which a drop group can have.
/// </summary>
public enum SpecialItemType
{
    /// <summary>No special type.</summary>
    None = 0,

    /// <summary>An ancient item.</summary>
    Ancient = 1,

    /// <summary>An excellent item.</summary>
    Excellent = 2,

    /// <summary>A random item.</summary>
    RandomItem = 3,

    /// <summary>An item with sockets.</summary>
    SocketItem = 4,

    /// <summary>Money.</summary>
    Money = 5,

    /// <summary>A jewel.</summary>
    Jewel = 6,
}
