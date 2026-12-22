// <copyright file="ThirdWingNormalOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The normal option of new third wings.</summary>
/// <param name="Level">Its level from 1 to 3.</param>
/// <param name="IsFirstType">If set to <c>true</c>, the draw for the type chose the first one.</param>
/// <param name="IsAdditional">If set to <c>true</c>, the option adds damage or defense, otherwise it recovers health.</param>
public readonly record struct ThirdWingNormalOption(int Level, bool IsFirstType, bool IsAdditional);
