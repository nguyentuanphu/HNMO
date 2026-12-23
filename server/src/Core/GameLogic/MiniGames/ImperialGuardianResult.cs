// <copyright file="ImperialGuardianResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How a zone of the fortress of the Imperial Guardian has ended. Unconfirmed: the names, which are those of the packet.</summary>
public enum ImperialGuardianResult
{
    /// <summary>The players have lost.</summary>
    Failed,

    /// <summary>The zone is won, and another one follows.</summary>
    ZoneCleared,

    /// <summary>The last zone is won.</summary>
    Success,
}
