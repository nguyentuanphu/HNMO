// <copyright file="NpcWindows.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;

/// <summary>What the windows of the NPCs are for.</summary>
public static class NpcWindows
{
    /// <summary>Checks whether an NPC sells something.</summary>
    /// <param name="window">The window.</param>
    /// <returns><c>true</c> for a store.</returns>
    public static bool IsStore(NpcWindow window) => window is NpcWindow.Merchant or NpcWindow.Merchant1;

    /// <summary>Checks whether items are put into the window of an NPC, who works on them.</summary>
    /// <param name="window">The window.</param>
    /// <returns><c>true</c> for such a window.</returns>
    /// <remarks>Unconfirmed: which ones, besides the first five.</remarks>
    public static bool IsCrafting(NpcWindow window)
        => window is NpcWindow.ChaosMachine
            or NpcWindow.PetTrainer
            or NpcWindow.ElphisRefinery
            or NpcWindow.RefineStoneMaking
            or NpcWindow.RemoveJohOption
            or NpcWindow.ChaosCardCombination
            or NpcWindow.CherryBlossomBranchesAssembly
            or NpcWindow.SeedMaster
            or NpcWindow.SeedResearcher
            or NpcWindow.CombineLuckyItem
            or NpcWindow.CastleSeniorNPC;
}
