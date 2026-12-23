// <copyright file="SpawnGateSelectionArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Where a dead player comes back.</summary>
public class SpawnGateSelectionArgs
{
    /// <summary>Gets or sets the gate; <c>null</c> for the usual place.</summary>
    public ExitGate? Gate { get; set; }
}
