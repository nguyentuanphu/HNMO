// <copyright file="PlayerViews.Invasions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.PlugIns;

/// <content>What the client is told about invasions.</content>
internal sealed partial class PlayerViews : IMapEventStateUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync(bool enabled, MapEventType mapEventType) => this.Write($"{mapEventType} {(enabled ? "on" : "off")}");
}
