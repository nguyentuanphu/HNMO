// <copyright file="ItemPictureCut.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.GamePictures;

/// <summary>The size of an item's picture, and where the drawing stands inside it.</summary>
/// <param name="Width">The width of the picture.</param>
/// <param name="Height">The height of the picture.</param>
/// <param name="Left">The left edge of the drawing.</param>
/// <param name="Top">The top edge of the drawing.</param>
/// <param name="Right">The right edge of the drawing.</param>
/// <param name="Bottom">The bottom edge of the drawing.</param>
public readonly record struct ItemPictureCut(int Width, int Height, int Left, int Top, int Right, int Bottom);
