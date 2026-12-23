// <copyright file="TradeSaveResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What became of the save of a trade.</summary>
public enum TradeSaveResult
{
    /// <summary>Nothing was saved.</summary>
    NotSaved,

    /// <summary>All of it was saved.</summary>
    Saved,

    /// <summary>Nobody knows how much was saved.</summary>
    Unknown,
}
