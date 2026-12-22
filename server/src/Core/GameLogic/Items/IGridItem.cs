// <copyright file="IGridItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An item which covers cells of a storage grid.
/// </summary>
public interface IGridItem
{
    /// <summary>Gets the number of covered columns.</summary>
    int Width { get; }

    /// <summary>Gets the number of covered rows.</summary>
    int Height { get; }
}
