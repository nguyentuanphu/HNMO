// <copyright file="ErrtelOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An option of an Errtel.
/// </summary>
/// <param name="Index">The index of the option.</param>
/// <param name="Level">The level, from 0 to 10.</param>
public readonly record struct ErrtelOption(int Index, int Level);
