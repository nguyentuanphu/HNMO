// <copyright file="GeneratedOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An option of a generated item.
/// </summary>
/// <param name="Option">The option.</param>
/// <param name="Level">Its level; 0 if it has no levels.</param>
public sealed record GeneratedOption(DropOption Option, int Level);
