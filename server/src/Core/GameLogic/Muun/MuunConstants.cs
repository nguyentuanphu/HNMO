// <copyright file="MuunConstants.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Defines conservative constants and defaults for Season 9 Muun companions.</summary>
public static class MuunConstants
{
    /// <summary>The state-store section key used for persisted Muun character state.</summary>
    public const string SectionKey = "s9.muun";

    /// <summary>First inventory bag slot allowed to hold Muun items.</summary>
    public const byte BagFirstSlot = 12;

    /// <summary>Last inventory bag slot allowed to hold Muun items.</summary>
    public const byte BagLastSlot = 203;

    /// <summary>Maximum number of simultaneously equipped Muun companions (primary + secondary).</summary>
    public const int MaxEquippedCount = 2;

    /// <summary>Default item group identifying Muun companion items.</summary>
    public const byte DefaultMuunItemGroup = 16;

    /// <summary>Item group for Evolution Stone items.</summary>
    public const byte EvolutionStoneGroup = 13;

    /// <summary>Item number for Evolution Stone items.</summary>
    public const short EvolutionStoneNumber = 211;

    /// <summary>Maximum stored Muun energy per character.</summary>
    public const int MaxEnergy = 1000;

    /// <summary>Maximum level attainable by a Muun companion.</summary>
    public const int MaxLevel = 5;

    /// <summary>Maximum evolution stage attainable by a Muun companion.</summary>
    public const int MaxEvolutionStage = 3;

    /// <summary>Evolution points required to evolve a Muun without spending an evolution stone.</summary>
    public const int EvolutionRequiredPoints = 100;

    /// <summary>Base energy granted when converting a Muun.</summary>
    public const int BaseConvertEnergy = 25;

    /// <summary>Base evolution points granted when converting a Muun (scaled by multiplier).</summary>
    public const int BaseConvertEvoPoints = 20;

    /// <summary>Base energy granted when feeding a duplicate Muun.</summary>
    public const int BaseFeedEnergy = 35;

    /// <summary>Base evolution points granted when feeding a duplicate Muun (scaled by multiplier).</summary>
    public const int BaseFeedEvoPoints = 40;

    /// <summary>Maximum number of processed exchange intent identifiers retained per character.</summary>
    public const int MaxProcessedIntents = 64;
}
