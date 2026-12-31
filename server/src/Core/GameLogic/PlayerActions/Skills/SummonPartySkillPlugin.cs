// <copyright file="SummonPartySkillPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;

/// <summary>Brings the party members of this server to the player, after some seconds in which nothing may disturb it.</summary>
/// <remarks>Unconfirmed: a member who is dead, trades, duels or may not enter the map stays where it is, without a message; the costs aren't given back.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.SummonPartySkillPlugin_Name), Description = nameof(PlugInResources.SummonPartySkillPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("44e34497-c9e1-4c15-9388-589dfa3fa820")]
public class SummonPartySkillPlugin : TargetedSkillPluginBase
{
    private const int CastSeconds = 5;

    /// <inheritdoc />
    public override short Key => 63;

    /// <inheritdoc />
    public override async ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (player.Party is null || player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } entry || player.CurrentMap is not { } map || !SkillUse.TryBegin(player, entry))
        {
            return;
        }

        var token = player.BeginChannel();
        await SkillUse.ShowAsync(player, player, skill, true).ConfigureAwait(false);
        player.RunInBackground(async () =>
        {
            try
            {
                for (var left = CastSeconds; left > 0; left--)
                {
                    var seconds = left;
                    player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.SummonPartyCountdownFormat, seconds));
                    await player.GameContext.Clock.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                player.ShowMessage(() => PlayerMessage.SummonPartyCanceled);
                return;
            }

            // The time can be over at the same moment in which the player is disturbed.
            if (token.IsCancellationRequested || player.CurrentMap != map || !SkillUse.CanAct(player))
            {
                player.ShowMessage(() => PlayerMessage.SummonPartyCanceled);
                return;
            }

            var area = TileArea.Around(player.Position, 2);
            var gate = new ExitGate { Map = map.Definition, X1 = area.X1, Y1 = area.Y1, X2 = area.X2, Y2 = area.Y2 };
            foreach (var member in player.Party?.PartyList.OfType<Player>().Where(x => x != player && CanCome(x, map)).ToList() ?? [])
            {
                await member.WarpToAsync(gate).ConfigureAwait(false);
            }
        });
    }

    private static bool CanCome(Player member, GameMap map)
    {
        if (member is not
            {
                IsAlive: true,
                TradeSession: null,
                IsInDuel: false,
                OpenedNpc: null,
                Vault: null,
                BackupInventory: null,
                ShopStorage: not { StoreOpen: true },
            })
        {
            return false;
        }

        return member.GameContext.WarpRules.GetRefusal(member, map.Definition) is null;
    }
}
