// <copyright file="DeActivateMagicEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows which effects begin and end.
/// </summary>
/// <remarks>Unconfirmed: if an effect raises several of the values which the client shows, they come in the order of the effect.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DeActivateMagicEffectPlugIn_Name), Description = nameof(PlugInResources.DeActivateMagicEffectPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("67642604-8ABB-44B9-A668-989CB3B28E89")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class DeActivateMagicEffectPlugIn(RemotePlayer player) : IActivateMagicEffectPlugIn, IDeactivateMagicEffectPlugIn
{
    /// <inheritdoc />
    public async ValueTask ActivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject)
    {
        List<EffectItemConsumption.EffectType> types = ReferenceEquals(affectedObject, player) && effect.Id > 0
            ? [.. effect.PowerUps.Select(x => GetShownValue(x.Target)).OfType<EffectItemConsumption.EffectType>().Distinct()]
            : [];
        if (types.Count == 0)
        {
            await this.SendAsync(effect, affectedObject, true).ConfigureAwait(false);
            return;
        }

        var seconds = effect.Definition.SendDuration ? (uint)effect.Duration.TotalSeconds : 0;
        foreach (var type in types)
        {
            await player.Connection.SendEffectItemConsumptionAsync(
                EffectItemConsumption.EffectOrigin.HalloweenAndCherryBlossomEvent,
                type,
                EffectItemConsumption.EffectAction.Add,
                seconds,
                (byte)effect.Id).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject) => this.SendAsync(effect, affectedObject, false);

    private static EffectItemConsumption.EffectType? GetShownValue(AttributeDefinition attribute)
        => attribute == Stats.AttackSpeedAny ? EffectItemConsumption.EffectType.AttackSpeed
            : attribute == Stats.BaseDamageBonus ? EffectItemConsumption.EffectType.Damage
            : attribute == Stats.DefenseBase ? EffectItemConsumption.EffectType.Defense
            : attribute == Stats.MaximumHealth ? EffectItemConsumption.EffectType.MaximumHealth
            : attribute == Stats.MaximumMana ? EffectItemConsumption.EffectType.MaximumMana
            : null;

    private ValueTask SendAsync(MagicEffect effect, IAttackable affectedObject, bool isActive)
        => effect.Id > 0 ? player.Connection.SendMagicEffectStatusAsync(isActive, affectedObject.GetId(player), (byte)effect.Id) : default;
}
