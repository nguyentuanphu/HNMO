// <copyright file="TradeButtonState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// The states of the trade button.
/// </summary>
public enum TradeButtonState : byte
{
    /// <summary>The player hasn't agreed.</summary>
    Unchecked,

    /// <summary>The player has agreed.</summary>
    Checked,

    /// <summary>The offer has changed, and the button can't be used for a moment.</summary>
    Red,
}
