// <copyright file="DismantleJewelReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

/// <summary>A single jewel reward entry yielded by dismantling.</summary>
/// <param name="Group">Item group number.</param>
/// <param name="Number">Item number within the group.</param>
/// <param name="Name">Jewel name from the catalog.</param>
public sealed record DismantleJewelReward(short Group, short Number, string Name);
