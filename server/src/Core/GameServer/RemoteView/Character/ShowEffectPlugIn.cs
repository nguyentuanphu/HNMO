// <copyright file="ShowEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows an effect at a player or monster.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowEffectPlugIn_Name), Description = nameof(PlugInResources.ShowEffectPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EC433D54-F9CE-40FD-8848-F3515DDD43CF")]
public class ShowEffectPlugIn(RemotePlayer player) : IShowEffectPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowEffectAsync(IIdentifiable target, EffectType effectType) => effectType switch
    {
        EffectType.ShieldPotion => this.SendAsync(target, ShowEffect.EffectType.ShieldPotion),
        EffectType.LevelUp => this.SendAsync(target, ShowEffect.EffectType.LevelUp),
        EffectType.ShieldBurst => this.SendAsync(target, ShowEffect.EffectType.ShieldBurst),
        EffectType.Swirl => player.Connection.SendShowSwirlAsync(target.GetId(player)),
        _ => default,
    };

    private ValueTask SendAsync(IIdentifiable target, ShowEffect.EffectType effect) => player.Connection.SendShowEffectAsync(target.GetId(player), effect);
}
