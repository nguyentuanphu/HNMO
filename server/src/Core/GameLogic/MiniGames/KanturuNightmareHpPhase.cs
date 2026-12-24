// <copyright file="KanturuNightmareHpPhase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>What the Nightmare does when it has lost a part of its health.</summary>
public class KanturuNightmareHpPhase
{
    /// <summary>Gets or sets the percentage of the health. The Nightmare must have less.</summary>
    public float HealthPercentage { get; set; }

    /// <summary>Gets or sets the X of the place to which it flees.</summary>
    public byte TeleportTargetX { get; set; }

    /// <summary>Gets or sets the Y of the place to which it flees.</summary>
    public byte TeleportTargetY { get; set; }

    /// <summary>Gets or sets the wave of its helpers, if some come.</summary>
    public byte? SummonWaveNumber { get; set; }

    /// <summary>Gets or sets the name of the message, if there is one.</summary>
    public string? MessageKey { get; set; }
}
