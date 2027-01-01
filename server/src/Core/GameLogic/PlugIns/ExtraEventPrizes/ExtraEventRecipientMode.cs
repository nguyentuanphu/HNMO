// <copyright file="ExtraEventRecipientMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

/// <summary>Selects who receives optional extra event prizes when an event ends.</summary>
public enum ExtraEventRecipientMode
{
    /// <summary>All eligible finishers receive the extra prize.</summary>
    AllFinishers = 0,

    /// <summary>Only the winner receives the extra prize (falls back to all finishers when an event has no separate winner).</summary>
    WinnersOnly = 1,
}
