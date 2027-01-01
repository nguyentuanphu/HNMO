// <copyright file="EventBagSaveOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>Outcome of persisting a deposit or withdraw mutation with its operation receipt.</summary>
public enum EventBagSaveOutcome
{
    /// <summary>Confirmed committed to the database.</summary>
    Committed = 0,

    /// <summary>Confirmed failed/absent in the database.</summary>
    Failed = 1,

    /// <summary>Answer lost or timed out; caller must re-check receipt from a fresh DB read.</summary>
    Unknown = 2,
}
