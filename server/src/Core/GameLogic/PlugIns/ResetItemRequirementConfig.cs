// <copyright file="ResetItemRequirementConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>An item requirement for <see cref="ResetOptionsPlugIn"/>.</summary>
public class ResetItemRequirementConfig
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number within the group.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the required item level (-1 for any level).</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the required item count.</summary>
    public int Count { get; set; } = 1;
}
