// <copyright file="DisabledQuest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

/// <summary>A quest which can't be started. The variants of a quest for each class share group and number.</summary>
/// <param name="Group">The group of the quest.</param>
/// <param name="Number">The number of the quest.</param>
public sealed record DisabledQuest(short Group, short Number);
