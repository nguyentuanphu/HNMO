// <copyright file="TemporaryItemStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// A list of items which is never saved, for example for a trade.
/// </summary>
public sealed class TemporaryItemStorage : ItemStorage
{
    /// <summary>Initializes a new instance of the <see cref="TemporaryItemStorage"/> class.</summary>
    public TemporaryItemStorage()
    {
        this.Items = new List<Item>();
    }
}
