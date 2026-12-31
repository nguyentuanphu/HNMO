// <copyright file="MarketReceiptStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Result of checking durable proof for an in-flight market operation.</summary>
public enum MarketReceiptStatus : byte
{
    /// <summary>Durable proof confirms the operation committed.</summary>
    Confirmed = 0,

    /// <summary>Durable proof confirms the operation did not commit.</summary>
    Absent = 1,

    /// <summary>Lookup is unavailable or outcome remains indeterminate.</summary>
    Unknown = 2,
}
