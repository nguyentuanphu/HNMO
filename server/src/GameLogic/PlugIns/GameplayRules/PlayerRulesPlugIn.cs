// <copyright file="PlayerRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Holds the host's rules for players: skills and quests which are switched off, and the wait after a death.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerRulesPlugIn_Name), Description = nameof(PlugInResources.PlayerRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C1D7F0B4-2E58-4B0F-9A36-5D7E1F8A6C20")]
public sealed class PlayerRulesPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<PlayerRulesConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private static readonly PlayerRulesConfiguration Default = new();

    /// <inheritdoc />
    public PlayerRulesConfiguration? Configuration { get; set; }

    /// <summary>Gets the rules of a game; the ones without any change when the plug-in is switched off.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The rules.</returns>
    public static PlayerRulesConfiguration For(IGameContext? gameContext)
        => gameContext?.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>()?.Configuration ?? Default;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PlayerRulesConfiguration();
}
