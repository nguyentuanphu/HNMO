// <copyright file="ICastleSiegeNpcOperationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>
/// Shows results at gates and statues of the castle.
/// </summary>
public interface ICastleSiegeNpcOperationResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result of buying a structure.</summary>
    /// <param name="result">The result.</param>
    /// <param name="npcNumber">The number of the kind of structure.</param>
    /// <param name="npcIndex">The number of the single structure.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBuyResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex);

    /// <summary>Shows the result of a repair.</summary>
    /// <param name="result">The result.</param>
    /// <param name="npcNumber">The number of the kind of structure.</param>
    /// <param name="npcIndex">The number of the single structure.</param>
    /// <param name="currentHealth">The current health.</param>
    /// <param name="maximumHealth">The highest health.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRepairResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, int currentHealth, int maximumHealth);

    /// <summary>Shows the result of an upgrade.</summary>
    /// <param name="result">The result.</param>
    /// <param name="npcNumber">The number of the kind of structure.</param>
    /// <param name="npcIndex">The number of the single structure.</param>
    /// <param name="upgradeType">The kind of upgrade.</param>
    /// <param name="upgradeLevel">The level of the upgrade.</param>
    /// <returns>The task.</returns>
    ValueTask ShowUpgradeResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, CastleSiegeUpgradeType upgradeType, byte upgradeLevel);

    /// <summary>Opens the dialog of a gate lever.</summary>
    /// <param name="result">The result.</param>
    /// <param name="gateIndex">The number of the gate on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGateInterfaceAsync(CastleSiegeNpcOperationResult result, ushort gateIndex);

    /// <summary>Shows the result of opening or closing a gate.</summary>
    /// <param name="result">The result.</param>
    /// <param name="isOpen">If set to <c>true</c>, the gate is open.</param>
    /// <param name="gateIndex">The number of the gate on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGateOperationResultAsync(CastleSiegeNpcOperationResult result, bool isOpen, ushort gateIndex);

    /// <summary>Shows whether a gate is open.</summary>
    /// <param name="isOpen">If set to <c>true</c>, the gate is open.</param>
    /// <param name="gateIndex">The number of the gate on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGateStateAsync(bool isOpen, ushort gateIndex);
}
