// <copyright file="CrywolfEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>Shows the event in Crywolf.</summary>
/// <remarks>Unconfirmed: 1 stands for a contract which was possible, and the class of a hero is sent as its plain number.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfEventViewPlugIn_Name), Description = nameof(PlugInResources.CrywolfEventViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7B2E9D41-5C63-4F8A-A1D7-2E9F4B6C8A15")]
public class CrywolfEventViewPlugIn(RemotePlayer player) : ICrywolfEventViewPlugIn
{
    /// <summary>The client takes this from the number to get the altar.</summary>
    private const int FirstAltar = 317;

    /// <summary>More don't fit into the length of the packet, which has only one byte.</summary>
    private const int MaximumHeroes = 12;

    /// <inheritdoc />
    public ValueTask ShowStateAsync(CrywolfOccupationState occupation, CrywolfState state)
        => player.Connection.SendCrywolfInfoAsync(occupation.ToPacketValue<CrywolfInfo.OccupationState>(), state.ToPacketValue<CrywolfInfo.CrywolfState>());

    /// <inheritdoc />
    public ValueTask ShowStatueAndAltarsAsync(int statueShieldPercentage, IReadOnlyList<byte> altarStates)
        => player.Connection.SendCrywolfStatueAndAltarInfoAsync(
            statueShieldPercentage.ToInteger(),
            altarStates.ElementAtOrDefault(0),
            altarStates.ElementAtOrDefault(1),
            altarStates.ElementAtOrDefault(2),
            altarStates.ElementAtOrDefault(3),
            altarStates.ElementAtOrDefault(4));

    /// <inheritdoc />
    public ValueTask ShowContractResultAsync(bool success, int altarIndex, byte altarState)
        => player.Connection.SendCrywolfContractResultAsync(success ? (byte)1 : (byte)0, altarState, (ushort)(FirstAltar + altarIndex));

    /// <inheritdoc />
    public ValueTask ShowRemainingTimeAsync(TimeSpan remainingTime)
        => player.Connection.SendCrywolfLeftTimeAsync(((int)remainingTime.TotalHours).ToByte(), remainingTime.Minutes.ToByte());

    /// <inheritdoc />
    public ValueTask ShowBossMonsterInfoAsync(int balgassHealthPercentage, int darkElfCount)
        => player.Connection.SendCrywolfBossMonsterInfoAsync(balgassHealthPercentage.ToInteger(), darkElfCount.ToByte());

    /// <inheritdoc />
    public ValueTask ShowPersonalRankAsync(int rank, int experience)
        => player.Connection.SendCrywolfPersonalRankAsync((CrywolfPersonalRank.CrywolfRank)rank, experience.ToInteger());

    /// <inheritdoc />
    public ValueTask ShowHeroListAsync(IReadOnlyList<CrywolfHero> heroes)
    {
        var count = Math.Min(heroes.Count, MaximumHeroes);
        return player.Connection.SendPacketAsync(CrywolfHeroListRef.GetRequiredSize(count), data =>
        {
            var packet = new CrywolfHeroListRef(data) { HeroCount = (byte)count };
            for (var i = 0; i < count; i++)
            {
                var entry = packet[i];
                entry.Rank = (byte)i;
                entry.Name = heroes[i].Name;
                entry.Score = heroes[i].Score.ToInteger();
                entry.CharacterClass = heroes[i].CharacterClass;
            }
        });
    }

    /// <inheritdoc />
    public ValueTask ShowChaosRateBenefitAsync(byte rate) => player.Connection.SendCrywolfBenefitPlusChaosRateAsync(rate);

    /// <inheritdoc />
    public ValueTask ShowBallistaAttackAsync(NonPlayerCharacter ballista, Point target)
        => player.Connection.SendCrywolfRegionMonsterAttackAsync((ushort)ballista.Definition.Number, ballista.Position.X, ballista.Position.Y, target.X, target.Y);

    /// <inheritdoc />
    public ValueTask ShowMonsterSkillAsync(IAttacker monster, IIdentifiable target, short skillNumber)
        => player.Connection.SendMonsterSkillAnimationAsync((ushort)skillNumber, monster.GetId(player), target.GetId(player));

    /// <inheritdoc />
    public ValueTask ShowEffectAsync(NonPlayerCharacter npc, CrywolfEffect effect, bool isActive)
        => player.Connection.SendMagicEffectStatusAsync(isActive, npc.GetId(player), (byte)effect);
}
