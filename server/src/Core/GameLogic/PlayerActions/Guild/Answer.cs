// <copyright file="Answer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

/// <summary>What a player wants to do at the NPC for guilds.</summary>
public enum Answer
{
    /// <summary>To close the dialog.</summary>
    Cancel,

    /// <summary>To found a guild.</summary>
    ShowDialog,
}
