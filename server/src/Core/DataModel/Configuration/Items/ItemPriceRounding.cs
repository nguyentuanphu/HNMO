// <copyright file="ItemPriceRounding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The ways to round a price.
/// </summary>
public enum ItemPriceRounding
{
    /// <summary>The default way.</summary>
    Default = 0,

    /// <summary>To tens.</summary>
    Tens = 1,
}
