// <copyright file="RefineStoneUpgradeConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Configuration.Items;

/// <summary>Uses a refine stone. It raises the harmony option of an item. After a failure the option falls to its lowest level.</summary>
/// <remarks>
/// The old server has a rule for the minimum and the maximum damage of a weapon which never works (BUG-ACTIONS-02). So there is none here.
/// </remarks>
/// <param name="successChance">The chance, from 0 to 1.</param>
public abstract class RefineStoneUpgradeConsumeHandlerPlugIn(double successChance)
    : ItemUpgradeConsumeHandlerPlugIn(new(ItemOptionTypes.HarmonyOption, false, true, successChance, ItemFailResult.SetOptionToBaseLevel));
