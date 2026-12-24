// <copyright file="TargetedSkillHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Implements the targeted skill packet handler.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TargetedSkillHandlerPlugIn_Name), Description = nameof(PlugInResources.TargetedSkillHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5b07d03c-509c-4aec-972c-a99db77561f2")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
internal class TargetedSkillHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly ITargetedSkillPlugin _defaultStrategy = new TargetedSkillDefaultPlugin();

    /// <inheritdoc/>
    public virtual bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => TargetedSkill.Code;

    /// <inheritdoc/>
    public virtual async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < TargetedSkill.Length)
        {
            return;
        }

        TargetedSkill message = packet;

        await this.HandleAsync(player, message.SkillId, message.TargetId).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles the skill request of the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="skillId">The skill identifier.</param>
    /// <param name="targetId">The target identifier.</param>
    protected async ValueTask HandleAsync(Player player, ushort skillId, ushort targetId)
    {
        var strategy = player.GameContext.
            PlugInManager.GetStrategy<short, ITargetedSkillPlugin>((short)skillId) ??
            GetStrategyOfReplacedSkill(player, skillId) ??
            this._defaultStrategy;

        // Note: The target can be the own player too, for example when using buff skills.
        if (player.GetObject(targetId) is IAttackable target)
        {
            await strategy.PerformSkillAsync(player, target, skillId).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the strategy of a skill which the master skill replaced (e.g. Soul Barrier Mastery uses the one of Soul Barrier
    /// Proficiency), when the master skill has none of its own.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="skillId">The skill identifier.</param>
    /// <returns>The strategy, if any.</returns>
    private static ITargetedSkillPlugin? GetStrategyOfReplacedSkill(Player player, ushort skillId)
    {
        var replaced = player.SkillList?.GetSkill(skillId)?.Skill?.MasterDefinition?.ReplacedSkill;
        for (var i = 0; replaced is not null && i < 10; i++)
        {
            if (player.GameContext.PlugInManager.GetStrategy<short, ITargetedSkillPlugin>(replaced.Number) is { } strategy)
            {
                return strategy;
            }

            replaced = replaced.MasterDefinition?.ReplacedSkill;
        }

        return null;
    }
}