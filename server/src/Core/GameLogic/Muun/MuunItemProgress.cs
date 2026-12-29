// <copyright file="MuunItemProgress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Stores persistent level and evolution progress for an individual Muun item serial.</summary>
public sealed class MuunItemProgress
{
    /// <summary>Gets or sets the Muun item level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the Muun evolution stage.</summary>
    public int EvolutionStage { get; set; }

    /// <summary>Gets or sets the evolution points accumulated toward the next evolution stage.</summary>
    public int EvoPoints { get; set; }
}
