// <copyright file="SkillRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Skills;

/// <summary>Stands in for the rules of HNMO for attacks and skills.</summary>
/// <remarks>
/// Missing: fights of families, and which weapon a skill needs. Unconfirmed: if players aren't hostile
/// only opponents of a duel or of a war between guilds and members of hostile guilds can hurt each other, members of a party can't
/// attack each other otherwise, and which item each mounted skill needs is taken from its description.
/// </remarks>
/// <param name="arePlayersHostile">Whether players can hurt each other outside of duels and wars. The switch of the server is another thing: it holds for all fights.</param>
public sealed class SkillRules(bool arePlayersHostile = true) : ISkillRules
{
    private const byte MountGroup = 13;
    private const short Fenrir = 37;

    // The skills which need a mount, and the numbers of these.
    private static readonly Dictionary<short, short[]> Mounts = new()
    {
        [47] = [2, 3, Fenrir],
        [62] = [4],
        [512] = [4],
        [516] = [4],
        [76] = [Fenrir],
    };

    private readonly ConcurrentDictionary<(Guid Character, short Group), DateTime> _lastUses = new();

    /// <summary>Gets the rules which every server uses.</summary>
    public static SkillRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsHostile(Player player, IAttackable target)
    {
        if (PlugIns.CastleSiegePlugIn.GetContext(player.GameContext)?.Battle.IsEnemy(player, target) is { } isEnemy)
        {
            return isEnemy;
        }

        var opponent = target.Owner ?? target;
        return opponent != player
            && (opponent is not Player other
                || (other.CurrentMiniGame is { } game && game == player.CurrentMiniGame && game.AreOpponents(player, other))
                || (other.CurrentMiniGame?.AllowPlayerKilling is not false && this.AreHostile(player, other)));
    }

    /// <inheritdoc />
    public bool HasEquipment(Player player, Skill skill)
    {
        if (Mounts.TryGetValue(skill.Number, out var mounts)
            && player.Inventory?.EquippedItems.Any(x => x is { Durability: > 0, Definition: { Group: MountGroup } kind } && mounts.Contains(kind.Number)) is not true)
        {
            return false;
        }

        // Infinity Arrow lowers the consumption to zero.
        return player.Attributes is not { } attributes || attributes[Stats.AmmunitionConsumptionRate] <= 0 || attributes[Stats.AmmunitionAmount] >= 1;
    }

    /// <inheritdoc />
    public bool TryStartDelay(Player player, short skillNumber)
    {
        if (SkillDelayTable.Get(skillNumber) is not { } known || player.SelectedCharacter is not { } character)
        {
            return true;
        }

        var now = player.GameContext.Clock.UtcNow;
        var key = (character.Id, known.Group);
        while (true)
        {
            if (!this._lastUses.TryGetValue(key, out var last))
            {
                if (this._lastUses.TryAdd(key, now))
                {
                    return true;
                }
            }
            else if (!SkillDelayTable.IsOver(now - last, known.Delay))
            {
                return false;
            }
            else if (this._lastUses.TryUpdate(key, now, last))
            {
                return true;
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Missing: the maps of Chaos Castle and the Illusion Temple; they come with the mini games.</remarks>
    public bool IsTeleportLocked(GameMapDefinition map) => false;

    private bool AreHostile(Player player, Player other)
        => player.GetDuelOpponent() == other
            || player.IsGuildWarOpponent(other)
            || player.IsGuildRival(other)
            || (other.CurrentMiniGame is null && arePlayersHostile && (player.Party is not { } party || party != other.Party));
}
