// <copyright file="PlayerRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;
using HNMO.StateMachine;

/// <summary>
/// Holds the host's rules for players: skills and quests which are switched off, the wait after a death,
/// and whether Castle Siege skills (44, 45, 46, 57, 73, 74, 269) are allowed on ordinary maps (N84).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerRulesPlugIn_Name), Description = nameof(PlugInResources.PlayerRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C1D7F0B4-2E58-4B0F-9A36-5D7E1F8A6C20")]
public sealed class PlayerRulesPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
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

    /// <summary>Sends <c>F5 87</c> to one player (always <c>0</c> on Classic).</summary>
    public static ValueTask SendCastleSiegeSkillRuleAsync(Player player, bool? allowedOverride = null)
    {
        var allowed = !ClassicRules.Active && (allowedOverride ?? For(player.GameContext).AllowCastleSiegeSkillsOnOrdinaryMaps);
        return player.InvokeViewPlugInAsync<IHnmoCastleSiegeSkillRuleViewPlugIn>(p => p.ShowCastleSiegeSkillRuleAsync(allowed));
    }

    /// <summary>Broadcasts <c>F5 87</c> to all online players in <paramref name="gameContext"/>.</summary>
    public static async ValueTask BroadcastCastleSiegeSkillRuleAsync(IGameContext gameContext, bool allowed)
    {
        var effective = !ClassicRules.Active && allowed;
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.PlayerState.CurrentState == PlayerState.EnteredWorld && player.Account?.IsBot != true)
            {
                await player.InvokeViewPlugInAsync<IHnmoCastleSiegeSkillRuleViewPlugIn>(p => p.ShowCastleSiegeSkillRuleAsync(effective)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Broadcasts <c>F5 87</c> across every running game server context in one save.</summary>
    public static async ValueTask BroadcastCastleSiegeSkillRuleAsync(IEnumerable<IGameContext> gameContexts, bool allowed)
    {
        ArgumentNullException.ThrowIfNull(gameContexts);
        foreach (var context in gameContexts)
        {
            await BroadcastCastleSiegeSkillRuleAsync(context, allowed).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.Account?.IsBot != true)
        {
            await SendCastleSiegeSkillRuleAsync(player).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PlayerRulesConfiguration();
}
