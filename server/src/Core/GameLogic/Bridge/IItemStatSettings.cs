// <copyright file="IItemStatSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Knows the settings for the bonuses and requirements of items.
/// </summary>
public interface IItemStatSettings
{
    /// <summary>Gets the settings of a kind of item.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns>The settings.</returns>
    ItemStatSettings Get(ItemDefinition definition);
}
