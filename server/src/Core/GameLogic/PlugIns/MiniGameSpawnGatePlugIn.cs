// <copyright file="MiniGameSpawnGatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Lets the dead come back into their mini game, if it has a place for them.</summary>
[Guid("A3F5C7D9-1B4E-4A28-9C6D-0E8B2F5A7C41")]
[PlugIn]
public class MiniGameSpawnGatePlugIn : IPlayerSpawnGateSelectionPlugIn
{
    /// <inheritdoc />
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        args.Gate ??= player.CurrentMiniGame?.GetReturnGate(player);
        return default;
    }
}
