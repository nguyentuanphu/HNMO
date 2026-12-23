// <copyright file="ITrader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.PlayerActions.Trade;

/// <summary>Somebody who can trade with another one.</summary>
public interface ITrader
{
    /// <summary>Gets the number on the map.</summary>
    ushort Id { get; }

    /// <summary>Gets the name of the character.</summary>
    string Name { get; }

    /// <summary>Gets the state.</summary>
    StateMachine PlayerState { get; }

    /// <summary>Gets the trade, also while it's only a question.</summary>
    TradeSession? TradeSession { get; }

    /// <summary>Gets the other one of the trade.</summary>
    ITrader? TradingPartner { get; }

    /// <summary>Gets the money without the offered one.</summary>
    int Money { get; }

    /// <summary>Gets the offered money.</summary>
    int TradingMoney { get; }

    /// <summary>Gets the offered items.</summary>
    IStorage? TemporaryStorage { get; }
}
