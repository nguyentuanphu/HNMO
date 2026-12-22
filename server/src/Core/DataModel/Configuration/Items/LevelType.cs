// <copyright file="LevelType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// Tells which level selects the strength of an option.
/// </summary>
public enum LevelType
{
    /// <summary>The level of the option itself.</summary>
    OptionLevel = 0,

    /// <summary>The level of the item which has the option.</summary>
    ItemLevel = 1,
}
