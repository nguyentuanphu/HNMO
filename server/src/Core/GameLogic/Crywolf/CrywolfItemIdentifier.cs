// <copyright file="CrywolfItemIdentifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>A kind of items.</summary>
public class CrywolfItemIdentifier
{
    /// <summary>Gets or sets the group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the number in the group.</summary>
    public short Number { get; set; }
}
