// <copyright file="GremoryCaseSessionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Clears cached Gremory Case view state when a Season 9 player leaves world.</summary>
[Guid("C41D7E2A-6B3F-4A95-8E10-2F7D5B9C3A64")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GremoryCaseSessionPlugIn_Name), Description = nameof(PlugInResources.GremoryCaseSessionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GremoryCaseSessionPlugIn : IPlayerStateChangedPlugIn
{
    private static readonly ConditionalWeakTable<Player, StrongBox<bool>> LoadedFlags = [];

    /// <summary>Marks the Gremory Case list as loaded for <paramref name="player"/>.</summary>
    public static void MarkLoaded(Player player) => LoadedFlags.GetOrCreateValue(player).Value = true;

    /// <summary>Returns whether the Gremory Case list has been loaded in the current world session.</summary>
    public static bool IsLoaded(Player player) => LoadedFlags.TryGetValue(player, out var box) && box.Value;

    /// <summary>Forgets the loaded state so a claim cannot proceed until reloaded.</summary>
    public static void Forget(Player player)
    {
        if (LoadedFlags.TryGetValue(player, out var box))
        {
            box.Value = false;
        }
    }

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection
            || currentState == PlayerState.Disconnected
            || currentState == PlayerState.Finished)
        {
            Forget(player);
        }

        return default;
    }
}
