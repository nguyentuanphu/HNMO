// <copyright file="AreaSkillAttackHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Handler for area skill attack packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn_Name), Description = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9681bed4-70e8-4017-b27c-5eee164dd7b0")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
internal class AreaSkillAttackHandlerPlugIn : IPacketHandlerPlugIn
{
    private const int PollutionSkillId = 225;

    private readonly AreaSkillAttackAction _attackAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => AreaSkill.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < AreaSkill.Length)
        {
            return;
        }

        AreaSkill message = packet;
        if (player.SkillList is null || !player.SkillList.ContainsSkill(message.SkillId))
        {
            return;
        }

        if (player.SkillList.GetSkill(message.SkillId) is { Skill.SkillType: SkillType.AreaSkillExplicitHits })
        {
            // we don't need to return if it fails - it doesn't cause any damage, and the player
            // still "pays" the mana and ag.
            player.SkillHitValidator.TryRegisterAnimation(message.SkillId, message.AnimationCounter);
        }

        await this._attackAction.AttackAsync(player, message.ExtraTargetId, message.SkillId, new Point(message.TargetX, message.TargetY), message.Rotation).ConfigureAwait(false);

        if (message.SkillId == PollutionSkillId)
        {
            var point = new Point(message.TargetX, message.TargetY);
            var extraTargetId = message.ExtraTargetId;
            var rotation = message.Rotation;

            using (System.Threading.ExecutionContext.SuppressFlow())
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        for (int i = 1; i <= 5; i++)
                        {
                            await Task.Delay(1000).ConfigureAwait(false);
                            await this._attackAction.AttackFollowUpTickAsync(player, extraTargetId, PollutionSkillId, point, rotation).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        player.Logger.LogError(ex, "Error during pollution skill execution.");
                    }
                });
            }
        }
    }
}