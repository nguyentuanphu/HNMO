// <copyright file="Pentagram.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Globalization;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;

/// <summary>
/// The Season 9 pentagram and errtel rules: which items they are, how the errtels sit in the pentagram's five slots
/// (<see cref="Item.PentagramErrtels"/>), and the elemental damage a hit adds.
/// </summary>
/// <remarks>
/// The option values are HNMO's own errtel data (<see cref="SeasonNineSystemsCatalog.ErrtelOptions"/>: the value at
/// levels 0, 5 and 10, linear in between). A hit's elemental damage is the attacker's elemental attack less the
/// defender's elemental defense, scaled by the element advantage
/// (<see cref="SeasonNineSystemsEngine.CalculateElementalMultiplier"/>) and the errtels' "against an element" and PvP
/// bonuses, and the set options of both pentagrams (<see cref="PentagramSetOptions"/>). Only a character wearing a pentagram of an element deals it. A monster's element is an admin setting
/// (<see cref="SeasonNineSystemsConfiguration.MonsterElements"/>, none by default).
/// </remarks>
public static class Pentagram
{
    /// <summary>The number of errtel slots of a pentagram.</summary>
    public const int SlotCount = 5;

    private const byte ItemGroup = 12;

    /// <summary>Gets a value indicating whether the item is a pentagram.</summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c> for a pentagram.</returns>
    public static bool IsPentagram(ItemDefinition? definition)
        => definition is { Group: ItemGroup, Number: >= 200 and <= 214 };

    /// <summary>Gets a value indicating whether the item is an errtel.</summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c> for an errtel.</returns>
    public static bool IsErrtel(ItemDefinition? definition)
        => definition is { Group: ItemGroup, Number: 221 or 231 or 241 or 251 or 261 };

    /// <summary>Gets the number of usable errtel slots of a pentagram: its grade (1..3) plus two, at most five.</summary>
    /// <param name="configuration">The configuration (the grades in use).</param>
    /// <param name="definition">The pentagram's definition.</param>
    /// <returns>The usable slots.</returns>
    public static int UsableSlots(SeasonNineSystemsConfiguration? configuration, ItemDefinition definition)
        => Math.Clamp(PentagramData.Grade(configuration, definition.Number) + 2, 1, SlotCount);

    /// <summary>Reads the element and options of an errtel item.</summary>
    /// <param name="errtel">The errtel.</param>
    /// <returns>Its description.</returns>
    public static ErrtelInfo ReadErrtel(Item errtel)
        => new(errtel.Definition?.Number ?? 0, (PentagramElement)errtel.PentagramElement, ParseOptions(errtel.PentagramErrtels));

    /// <summary>Writes the element and options of an errtel item.</summary>
    /// <param name="errtel">The errtel.</param>
    /// <param name="info">Its element and options.</param>
    public static void WriteErrtel(Item errtel, ErrtelInfo info)
    {
        errtel.PentagramElement = (byte)info.Element;
        errtel.PentagramErrtels = WriteOptions(info.Options);
    }

    /// <summary>Reads the five slots of a pentagram.</summary>
    /// <param name="pentagram">The pentagram.</param>
    /// <returns>The errtel of each slot, or <c>null</c> for an empty one.</returns>
    public static ErrtelInfo?[] ReadSlots(Item pentagram)
    {
        var slots = new ErrtelInfo?[SlotCount];
        var parts = (pentagram.PentagramErrtels ?? string.Empty).Split('|');
        for (var i = 0; i < SlotCount && i < parts.Length; i++)
        {
            var fields = parts[i].Split('=');
            if (fields.Length == 3
                && short.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                && byte.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var element))
            {
                slots[i] = new ErrtelInfo(number, (PentagramElement)element, ParseOptions(fields[2]));
            }
        }

        return slots;
    }

    /// <summary>Writes the five slots of a pentagram.</summary>
    /// <param name="pentagram">The pentagram.</param>
    /// <param name="slots">The slots.</param>
    public static void WriteSlots(Item pentagram, IReadOnlyList<ErrtelInfo?> slots)
        => WriteSlotsCore(pentagram, slots, ReadTradeCount(pentagram));

    /// <summary>Reads the number of completed player trades recorded on <paramref name="pentagram"/>.</summary>
    /// <param name="pentagram">The pentagram item.</param>
    /// <returns>The non-negative trade count.</returns>
    public static int ReadTradeCount(Item pentagram)
    {
        ArgumentNullException.ThrowIfNull(pentagram);
        if (string.IsNullOrEmpty(pentagram.PentagramErrtels))
        {
            return 0;
        }

        var parts = pentagram.PentagramErrtels.Split('|');
        for (var i = SlotCount; i < parts.Length; i++)
        {
            if (parts[i].StartsWith("T=", StringComparison.Ordinal)
                && int.TryParse(parts[i].AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                && count > 0)
            {
                return count;
            }
        }

        return 0;
    }

    /// <summary>Writes the completed player trade count on <paramref name="pentagram"/> while preserving errtel slots.</summary>
    /// <param name="pentagram">The pentagram item.</param>
    /// <param name="tradeCount">The non-negative trade count.</param>
    public static void WriteTradeCount(Item pentagram, int tradeCount)
    {
        ArgumentNullException.ThrowIfNull(pentagram);
        WriteSlotsCore(pentagram, ReadSlots(pentagram), Math.Max(0, tradeCount));
    }

    /// <summary>Increments the completed player trade count on <paramref name="pentagram"/> by 1.</summary>
    /// <param name="pentagram">The pentagram item.</param>
    /// <returns>The updated trade count.</returns>
    /// <summary>Upper cap for stored Pentagram trade counts so repeated trades never overflow.</summary>
    public const int MaxStoredTradeCount = 999_999;

    public static int IncrementTradeCount(Item pentagram)
    {
        var current = ReadTradeCount(pentagram);
        if (current >= MaxStoredTradeCount)
        {
            return current;
        }

        var next = current + 1;
        WriteTradeCount(pentagram, next);
        return next;
    }

    private static void WriteSlotsCore(Item pentagram, IReadOnlyList<ErrtelInfo?> slots, int tradeCount)
    {
        var parts = new string[SlotCount];
        for (var i = 0; i < SlotCount; i++)
        {
            parts[i] = i < slots.Count && slots[i] is { } errtel
                ? string.Create(CultureInfo.InvariantCulture, $"{errtel.Number}={(byte)errtel.Element}={WriteOptions(errtel.Options)}")
                : string.Empty;
        }

        if (tradeCount <= 0 && parts.All(string.IsNullOrEmpty))
        {
            pentagram.PentagramErrtels = null;
            return;
        }

        pentagram.PentagramErrtels = tradeCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{string.Join('|', parts)}|T={tradeCount}")
            : string.Join('|', parts);
    }

    /// <summary>The value of an errtel option at a level, from the built-in table.</summary>
    /// <param name="optionIndex">The option index.</param>
    /// <param name="level">The level (0..10).</param>
    /// <returns>The value, or 0 for an unknown option.</returns>
    public static int OptionValue(int optionIndex, byte level) => OptionValue(null, optionIndex, level);

    /// <summary>The value of an errtel option at a level: uses the exact 11-level curve when present (or the built-in one for an older setting with the built-in 0/5/10 values), else interpolates 0/5/10.</summary>
    /// <param name="configuration">The configuration (the table in use).</param>
    /// <param name="optionIndex">The option index.</param>
    /// <param name="level">The level (0..10).</param>
    /// <returns>The value, or 0 for an unknown option.</returns>
    public static int OptionValue(SeasonNineSystemsConfiguration? configuration, int optionIndex, byte level)
    {
        if (PentagramData.Option(configuration, optionIndex) is not { } option)
        {
            return 0;
        }

        var l = Math.Clamp((int)level, 0, 10);
        if (option.Values is { Length: > 0 } values)
        {
            return values[Math.Min(l, values.Length - 1)];
        }

        // An older saved setting has only levels 0, 5 and 10. When they are still the built-in ones, use the client's 11 levels.
        if (SeasonNineSystemsCatalog.ErrtelOptions.FirstOrDefault(o => o.Index == optionIndex) is { Values.Length: > 0 } builtIn
            && builtIn.ValueLv0 == option.ValueLv0 && builtIn.ValueLv5 == option.ValueLv5 && builtIn.ValueLv10 == option.ValueLv10)
        {
            return builtIn.Values[Math.Min(l, builtIn.Values.Length - 1)];
        }

        return l <= 5
            ? option.ValueLv0 + ((option.ValueLv5 - option.ValueLv0) * l / 5)
            : option.ValueLv5 + ((option.ValueLv10 - option.ValueLv5) * (l - 5) / 5);
    }

    /// <summary>Gets the pentagram a player wears, if any.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The pentagram, or <c>null</c>.</returns>
    public static Item? Worn(Player player)
        => player.SelectedCharacter?.Inventory?.Items.FirstOrDefault(i => i.ItemSlot == InventoryConstants.PentagramSlot && IsPentagram(i.Definition));

    /// <summary>
    /// Rolls a monster's active element on spawn when Season 9 pentagrams are active; returns
    /// <see cref="PentagramElement.Undefined"/> outside Season 9 or when the monster has no element.
    /// </summary>
    /// <param name="plugInManager">The plug-in manager.</param>
    /// <param name="monsterNumber">The monster definition number.</param>
    /// <returns>The active element for this spawn.</returns>
    public static PentagramElement RollMonsterElement(HNMO.PlugIns.PlugInManager? plugInManager, int monsterNumber)
    {
        var plugIn = plugInManager?.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SeasonNineSystemsPlugIn>().FirstOrDefault();
        if (plugIn is null || !plugIn.IsActive() || plugIn.Configuration is not { PentagramEnabled: true, PentagramMonstersHaveElements: true } configuration)
        {
            return PentagramElement.Undefined;
        }

        var element = PentagramData.MonsterElement(configuration, monsterNumber);
        return element == PentagramElement.Random
            ? (PentagramElement)Rand.NextInt(1, 6)
            : element;
    }

    /// <summary>
    /// Resolves the concrete elemental affinity (<see cref="PentagramElement.Fire"/>–<see cref="PentagramElement.Darkness"/>)
    /// of a monster instance, rolling and caching <see cref="PentagramElement.Random"/> if not yet rolled on spawn.
    /// </summary>
    /// <param name="configuration">The Season 9 systems configuration.</param>
    /// <param name="monster">The monster instance.</param>
    /// <returns>The resolved element.</returns>
    public static PentagramElement ResolveMonsterElement(SeasonNineSystemsConfiguration? configuration, NPC.Monster monster)
    {
        if (configuration is { PentagramMonstersHaveElements: false })
        {
            return PentagramElement.Undefined;
        }

        if (monster.ActiveElement is >= PentagramElement.Fire and <= PentagramElement.Darkness)
        {
            return monster.ActiveElement;
        }

        var configured = PentagramData.MonsterElement(configuration, monster.Definition.Number);
        if (configured == PentagramElement.Random)
        {
            var rolled = (PentagramElement)Rand.NextInt(1, 6);
            monster.ActiveElement = rolled;
            return rolled;
        }

        return configured;
    }

    /// <summary>
    /// The elemental damage one hit adds: applies when Season 9 pentagrams are active in this realm, for both
    /// pentagram-wearing players and elemental Season 9 monsters attacking players.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="defender">The defender.</param>
    /// <param name="isPvp">Whether a player hits a player.</param>
    /// <param name="hitDamage">The damage of the hit without it, of which a set option turns a part into elemental attack.</param>
    /// <returns>The elemental damage.</returns>
    public static int ElementalDamage(IAttacker attacker, IAttackable defender, bool isPvp, int hitDamage = 0)
    {
        var gameContext = attacker switch
        {
            Player ap => ap.GameContext,
            NPC.Monster when defender is Player dp => dp.GameContext,
            _ => null,
        };
        if (gameContext is null
            || SeasonNineSystemsPlugIn.Get(gameContext) is not { } plugIn
            || !plugIn.IsActive()
            || plugIn.Configuration is not { PentagramEnabled: true } configuration)
        {
            return 0;
        }

        if (attacker is NPC.Monster attackingMonster && defender is Player defendingPlayer)
        {
            return MonsterElementalDamage(configuration, attackingMonster, defendingPlayer);
        }

        if (attacker is not Player attackerPlayer || Worn(attackerPlayer) is not { PentagramElement: > 0 } pentagram)
        {
            return 0;
        }

        var attackerElement = (PentagramElement)pentagram.PentagramElement;
        var defenderPentagram = defender is Player defenderPlayer ? Worn(defenderPlayer) : null;
        var defenderMonsterEntry = defender is NPC.Monster dm && configuration.PentagramMonstersHaveElements
            ? PentagramData.MonsterElementEntry(configuration, dm.Definition.Number)
            : null;
        if (defenderMonsterEntry is { DefenseRate: > 0 })
        {
            var attackRateBonusPct = SumPercent(configuration, pentagram, 100);
            var baseAttackRate = Math.Max(0, (int)(attackerPlayer.Attributes?[Attributes.Stats.AttackRatePvm] ?? 0));
            var playerAttackRate = baseAttackRate > 0
                ? (int)Math.Round(baseAttackRate * (1 + (attackRateBonusPct / 100.0)))
                : 0;
            if (playerAttackRate > 0
                && Rand.NextInt(0, playerAttackRate) < defenderMonsterEntry.DefenseRate
                && Rand.NextInt(0, 100) >= 5)
            {
                return 0;
            }
        }

        var defenderElement = defender switch
        {
            Player => (PentagramElement)(defenderPentagram?.PentagramElement ?? 0),
            NPC.Monster monster => ResolveMonsterElement(configuration, monster),
            _ => PentagramElement.Undefined,
        };
        var attack = Sum(configuration, pentagram, isPvp, 0, 20, 120);
        var defense = defender switch
        {
            Player => defenderPentagram is null ? 0 : Sum(configuration, defenderPentagram, isPvp, 50, 70, 170),
            NPC.Monster => Math.Max(0, defenderMonsterEntry?.Defense ?? 0),
            _ => 0,
        };
        var attackSet = PentagramSetOptions.Active(configuration, pentagram);
        var defenseSet = PentagramSetOptions.Active(configuration, defenderPentagram);
        attack = WithSetOptions(attack, attackSet, PentagramSetOptions.Attack, PentagramSetOptions.DamageToElemental, 1, hitDamage);
        defense = WithSetOptions(defense, defenseSet, PentagramSetOptions.Defense, PentagramSetOptions.DefenseToElemental, 5, defender.Attributes?[Stats.DefensePvp] ?? 0);
        var damage = Math.Max(0, attack - defense);
        if (damage == 0)
        {
            return 0;
        }

        var multiplier = SeasonNineSystemsEngine.CalculateElementalMultiplier(
            attackerElement,
            defenderElement,
            configuration.PentagramElementalAdvantageBonusPct,
            configuration.PentagramElementalDamageMultiplier);
        if (defenderElement != PentagramElement.Undefined)
        {
            // "+x% attack against <element>" of the attacker, "+x% defense against <element>" of the defender.
            var against = (int)defenderElement - 1;
            multiplier *= 1 + ((SumPercent(configuration, pentagram, 10 + against) + SumPercent(configuration, pentagram, 110 + against)) / 100.0);
            if (defenderPentagram is not null)
            {
                var from = (int)attackerElement - 1;
                multiplier *= Math.Max(0, 1 - ((SumPercent(configuration, defenderPentagram, 60 + from) + SumPercent(configuration, defenderPentagram, 160 + from)) / 100.0));
            }
        }

        if (isPvp)
        {
            multiplier *= 1 + (SumPercent(configuration, pentagram, 140) / 100.0);
            if (defenderPentagram is not null)
            {
                multiplier *= Math.Max(0, 1 - ((SumPercent(configuration, defenderPentagram, 90) + SumPercent(configuration, defenderPentagram, 190)) / 100.0));
            }
        }

        multiplier *= ResistanceOf(defenseSet, attackerElement, defenderElement);
        if (attackSet.Contains(PentagramSetOptions.Critical) && Rand.NextRandomBool(10))
        {
            multiplier *= 1 + (Math.Max(0, configuration.PentagramCriticalBonusPct) / 100.0);
        }

        return Math.Max(0, (int)Math.Round(damage * multiplier));
    }

    private static int MonsterElementalDamage(SeasonNineSystemsConfiguration configuration, NPC.Monster monster, Player defender)
    {
        if (!configuration.PentagramMonstersHaveElements)
        {
            return 0;
        }

        var entry = PentagramData.MonsterElementEntry(configuration, monster.Definition.Number);
        if (entry is null || entry.Element == PentagramElement.Undefined || entry.DamageMax <= 0 || entry.AttackRate <= 0)
        {
            return 0;
        }

        var defenderPentagram = Worn(defender);
        var defenseRate = 0;
        if (defenderPentagram is not null)
        {
            var bonusPct = SumPercent(configuration, defenderPentagram, 150);
            var baseRate = Math.Max(0, (int)(defender.Attributes?[Attributes.Stats.DefenseRatePvm] ?? 0));
            defenseRate = baseRate > 0 ? (int)Math.Round(baseRate * (1 + (bonusPct / 100.0))) : bonusPct;
        }

        // Elemental hit/miss: 5% minimum hit floor when attackRate > 0.
        if (defenseRate > 0 && Rand.NextInt(0, entry.AttackRate) < defenseRate && Rand.NextInt(0, 100) >= 5)
        {
            return 0;
        }

        var attackerElement = ResolveMonsterElement(configuration, monster);
        if (attackerElement == PentagramElement.Undefined)
        {
            return 0;
        }

        var defenderElement = (PentagramElement)(defenderPentagram?.PentagramElement ?? 0);
        var attack = entry.DamageMax <= entry.DamageMin
            ? entry.DamageMin
            : Rand.NextInt(entry.DamageMin, entry.DamageMax + 1);
        var defense = defenderPentagram is null ? 0 : Sum(configuration, defenderPentagram, false, 50, 70, 170);
        var defenseSet = PentagramSetOptions.Active(configuration, defenderPentagram);
        defense = WithSetOptions(defense, defenseSet, PentagramSetOptions.Defense, PentagramSetOptions.DefenseToElemental, 5, defender.Attributes?[Stats.DefensePvm] ?? 0);
        var damage = Math.Max(0, attack - defense);
        if (damage == 0)
        {
            return 0;
        }

        var multiplier = SeasonNineSystemsEngine.CalculateElementalMultiplier(
            attackerElement,
            defenderElement,
            configuration.PentagramElementalAdvantageBonusPct,
            configuration.PentagramElementalDamageMultiplier);
        if (defenderPentagram is not null)
        {
            var from = (int)attackerElement - 1;
            multiplier *= Math.Max(0, 1 - ((SumPercent(configuration, defenderPentagram, 60 + from) + SumPercent(configuration, defenderPentagram, 160 + from)) / 100.0));
        }

        multiplier *= ResistanceOf(defenseSet, attackerElement, defenderElement);
        return Math.Max(0, (int)Math.Round(damage * multiplier));
    }

    // The set options which let less elemental damage through.
    private static double ResistanceOf(HashSet<int> active, PentagramElement attackerElement, PentagramElement defenderElement)
    {
        var multiplier = active.Contains(PentagramSetOptions.ResistAll) ? 0.95 : 1;
        return active.Contains(PentagramSetOptions.ResistStronger) && SeasonNineSystemsEngine.IsStrongAgainst(attackerElement, defenderElement)
            ? multiplier * 0.95
            : multiplier;
    }

    // One set option adds 10 % to the value, another one adds a part (percent) of a value of the character.
    private static int WithSetOptions(int value, HashSet<int> active, int more, int converted, int percent, float source)
    {
        var result = active.Contains(more) ? value * 1.1 : value;
        if (active.Contains(converted))
        {
            result += Math.Max(0, source) * percent / 100.0;
        }

        return (int)Math.Round(result);
    }

    private static int Sum(SeasonNineSystemsConfiguration configuration, Item pentagram, bool isPvp, int always, int pvp1, int pvp2)
    {
        var total = 0;
        foreach (var errtel in ReadSlots(pentagram))
        {
            if (errtel is null)
            {
                continue;
            }

            foreach (var (index, level) in errtel.Options)
            {
                if (index == always || (isPvp && (index == pvp1 || index == pvp2)))
                {
                    total += OptionValue(configuration, index, level);
                }
            }
        }

        return total;
    }

    private static int SumPercent(SeasonNineSystemsConfiguration configuration, Item pentagram, int optionIndex)
    {
        var total = 0;
        foreach (var errtel in ReadSlots(pentagram))
        {
            if (errtel is null)
            {
                continue;
            }

            foreach (var (index, level) in errtel.Options)
            {
                if (index == optionIndex)
                {
                    total += OptionValue(configuration, index, level);
                }
            }
        }

        return total;
    }

    private static List<(int Index, byte Level)> ParseOptions(string? text)
    {
        var options = new List<(int Index, byte Level)>();
        foreach (var part in (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = part.Split(':');
            if (fields.Length == 2
                && int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && byte.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
            {
                options.Add((index, Math.Min(level, (byte)10)));
            }
        }

        return options;
    }

    private static string WriteOptions(IReadOnlyList<(int Index, byte Level)> options)
        => string.Join(',', options.Select(o => string.Create(CultureInfo.InvariantCulture, $"{o.Index}:{o.Level}")));
}
