// <copyright file="PlayerViews.Crywolf.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>What the client is told about the fight for Crywolf.</summary>
internal sealed partial class PlayerViews : ICrywolfEventViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowStateAsync(CrywolfOccupationState occupation, CrywolfState state) => this.Write($"crywolf {occupation} {state}");

    /// <inheritdoc />
    public ValueTask ShowStatueAndAltarsAsync(int statueShieldPercentage, IReadOnlyList<byte> altarStates) => this.Write($"altars {statueShieldPercentage} {Convert.ToHexString([.. altarStates])}");

    /// <inheritdoc />
    public ValueTask ShowContractResultAsync(bool success, int altarIndex, byte altarState) => this.Write($"contract {success} {altarIndex} {altarState:X2}");

    /// <inheritdoc />
    public ValueTask ShowRemainingTimeAsync(TimeSpan remainingTime) => this.Write($"crywolf time {remainingTime.TotalSeconds}");

    /// <inheritdoc />
    public ValueTask ShowBossMonsterInfoAsync(int balgassHealthPercentage, int darkElfCount) => this.Write($"leaders {balgassHealthPercentage} {darkElfCount}");

    /// <inheritdoc />
    public ValueTask ShowPersonalRankAsync(int rank, int experience) => this.Write($"crywolf rank {rank} {experience}");

    /// <inheritdoc />
    public ValueTask ShowHeroListAsync(IReadOnlyList<CrywolfHero> heroes) => this.Write($"heroes {string.Join(", ", heroes.Select(x => $"{x.Name} {x.Score} {x.CharacterClass}"))}");

    /// <inheritdoc />
    public ValueTask ShowChaosRateBenefitAsync(byte rate) => this.Write($"chaos benefit {rate}");

    /// <inheritdoc />
    public ValueTask ShowBallistaAttackAsync(NonPlayerCharacter ballista, Point target) => this.Write("ballista");

    /// <inheritdoc />
    public ValueTask ShowMonsterSkillAsync(IAttacker monster, IIdentifiable target, short skillNumber) => this.Write($"crywolf skill {skillNumber}");

    /// <inheritdoc />
    public ValueTask ShowEffectAsync(NonPlayerCharacter npc, CrywolfEffect effect, bool isActive) => this.Write($"crywolf effect {npc.Definition.Number} {effect} {isActive}");
}
