// <copyright file="KillDrops.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;

/// <summary>Lets a killed monster drop items and money.</summary>
public sealed class KillDrops
{
    private readonly IGameContext _gameContext;
    private readonly DropGeneratorSource _generators;

    /// <summary>Initializes a new instance of the <see cref="KillDrops"/> class.</summary>
    /// <param name="gameContext">The game.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public KillDrops(IGameContext gameContext, IRandomizer? random = null)
    {
        this._gameContext = gameContext;
        this._generators = new(random);
    }

    /// <summary>Drops what a kill brings.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="death">What is known about its death.</param>
    /// <param name="gainedExperience">The experience of all who gained some for the kill. The money is split by it.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// The player who made the most damage may take the drops, and everybody in its party. Unconfirmed: the latter; the one who hit first, if two made the same; without
    /// any player, and for a summoned monster, there are no drops; the groups are those of this player; the money comes first, and
    /// everything lies where the monster died. Missing: a setting lets the money go to the players at once instead of the ground.
    /// </remarks>
    public async ValueTask DropAsync(AttackableNpcBase monster, DeathInformation death, IReadOnlyList<GainedExperience> gainedExperience)
    {
        var dropToTop = MonsterAiRulesPlugIn.GetSettings(this._gameContext)?.DropToTopDamageDealer ?? true;
        Player? winner = null;
        if (dropToTop)
        {
            long bestDamage = 0;
            var hasWinner = false;
            for (var i = 0; i < death.Damages.Count; i++)
            {
                var entry = death.Damages[i];
                if (entry.Attacker is Player candidate && (!hasWinner || entry.Damage > bestDamage))
                {
                    winner = candidate;
                    bestDamage = entry.Damage;
                    hasWinner = true;
                }
            }
        }
        else
        {
            winner = death.Killer as Player ?? (death.Killer as ICombatant)?.Owner as Player;
        }

        if (monster.Kind == CombatantKind.SummonedMonster || winner is not Player player)
        {
            return;
        }

        var catalog = this._gameContext.DropCatalog;
        if (monster.Event is IEventDropSource source)
        {
            foreach (var item in source.TakeDrops(monster))
            {
                await this.DropItemAsync(monster, death, player, item).ConfigureAwait(false);
            }

            return;
        }

        var character = player.SelectedCharacter;
        var map = monster.CurrentMap;
        var totalExperience = 0L;
        for (var i = 0; i < gainedExperience.Count; i++)
        {
            totalExperience += gainedExperience[i].Experience;
        }

        var result = this._generators.Get(catalog).GenerateItemDrops(new()
        {
            Monster = catalog.GetMonster(monster.Definition),
            GainedExperience = this._gameContext.KillMoney.GetExperienceForMoney(totalExperience, this._gameContext.ExperienceRates.Normal),
            CharacterGroups = [.. (character?.DropItemGroups ?? []).Select(catalog.GetGroup)],
            MapGroups = [.. map.Definition.DropItemGroups.Select(catalog.GetGroup)],
            QuestGroups = [.. GetQuestGroups(character).Select(catalog.GetGroup)],
            Rates = this._gameContext.DropRates.GetRates(map),
            ZenTable = this._gameContext.DropRates.GetZenTable(map),
        });

        if (result.Money > 0)
        {
            await this.DropMoneyAsync(monster, death, player, result.Money, gainedExperience).ConfigureAwait(false);
        }

        InvasionWaveDefinition? invasionWave = null;
        var customModules = this._gameContext.CustomModules;
        var isInvasionWave = customModules is { Current.EffectiveSwitches.CustomInvasions: true }
            && customModules.IsActiveInvasionMonster(monster.Definition.Number, map.Definition.Number, out invasionWave);
        var invasionDroppedCount = 0;

        foreach (var item in result.Items)
        {
            var created = catalog.CreateItem(item);
            if (isInvasionWave && invasionWave is not null && customModules is not null)
            {
                if (invasionDroppedCount >= invasionWave.MaxDropsPerKill)
                {
                    break;
                }

                if (created.Definition is not { } def)
                {
                    continue;
                }

                var rule = new InvasionDropRule
                {
                    ItemGroup = def.Group,
                    ItemNumber = def.Number,
                    ItemLevel = created.Level,
                    DropChance = 1.0,
                    IsSocketItem = created.SocketCount > 0,
                    IsPostClassicWing = def.Group == 12 && def.Number is >= 36 and <= 43,
                };
                if (!customModules.IsInvasionDropAllowed(rule))
                {
                    continue;
                }

                invasionDroppedCount++;
            }

            await this.DropItemAsync(monster, death, player, created).ConfigureAwait(false);
        }

        if (Pentagram.PentagramService.TryRollMaterialDrop(this._gameContext, (int)monster.Attributes[Attributes.Stats.Level], map.Definition.Number, Rand.GetRandomizer()) is { } materialDef)
        {
            var dropped = new TemporaryItem { Definition = materialDef, Durability = Math.Max((byte)1, materialDef.Durability) };
            await this.DropItemAsync(monster, death, player, dropped).ConfigureAwait(false);
        }
    }

    /// <summary>Gets who may take what a player gets.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The player and its party.</returns>
    internal static IReadOnlyCollection<Player> GetOwners(Player player)
    {
        if (player.Party is not { } party)
        {
            return [player];
        }

        var owners = new List<Player>(party.PartyList.Count);
        for (var i = 0; i < party.PartyList.Count; i++)
        {
            if (party.PartyList[i] is Player member)
            {
                owners.Add(member);
            }
        }

        return owners;
    }

    /// <summary>Gets the groups of the items which the active quests need.</summary>
    /// <remarks>Unconfirmed: also if the player already has enough of them.</remarks>
    private static IEnumerable<HNMO.DataModel.Configuration.DropItemGroup> GetQuestGroups(Character? character)
        => (character?.QuestStates ?? [])
            .SelectMany(x => x.ActiveQuest?.RequiredItems ?? [])
            .Select(x => x.DropItemGroup)
            .OfType<HNMO.DataModel.Configuration.DropItemGroup>();

    private async ValueTask DropMoneyAsync(AttackableNpcBase monster, DeathInformation death, Player player, uint amount, IReadOnlyList<GainedExperience> shares)
    {
        var drop = new DroppedMoney(amount, death.Position, monster.CurrentMap, this._gameContext.Configuration.MoneyDropDuration, GetOwners(player), this._gameContext.Clock) { Shares = shares };
        await monster.CurrentMap.AddAsync(drop).ConfigureAwait(false);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IMonsterMoneyDroppedPlugIn>() is { } plugIn)
        {
            await plugIn.MonsterMoneyDroppedAsync(monster, player, drop).ConfigureAwait(false);
        }
    }

    private async ValueTask DropItemAsync(AttackableNpcBase monster, DeathInformation death, Player player, Item item)
    {
        FixedItemOptionsPlugIn.ApplyIfEnabled(this._gameContext, monster.CurrentMap, monster.Event is not null, item);
        var args = new MonsterItemDropArgs(monster, player, item);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IMonsterItemDropPlugIn>() is { } before)
        {
            await before.MonsterItemDropAsync(args).ConfigureAwait(false);
        }

        if (args.Cancel)
        {
            return;
        }

        var drop = new DroppedItem(item, death.Position, monster.CurrentMap, this._gameContext.Configuration.ItemDropDuration, GetOwners(player), this._gameContext.Clock);
        await monster.CurrentMap.AddAsync(drop).ConfigureAwait(false);
        ActivityLogEmitter.EmitLoot(player, item, monster.Definition.Number, monster.Event is IEventDropSource);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IMonsterItemDroppedPlugIn>() is { } after)
        {
            await after.MonsterItemDroppedAsync(monster, player, drop).ConfigureAwait(false);
        }
    }
}
