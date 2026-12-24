// <copyright file="WanderingMerchantsState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WanderingMerchants;

using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>The merchants who move from place to place in one running game.</summary>
/// <param name="context">The running game.</param>
/// <param name="merchants">The merchants.</param>
public class WanderingMerchantsState(IGameContext context, IReadOnlyList<MerchantSpawnState> merchants) : PeriodicTaskGameServerState(context)
{
    /// <summary>Gets the merchants.</summary>
    public IReadOnlyList<MerchantSpawnState> Merchants { get; } = merchants;
}
