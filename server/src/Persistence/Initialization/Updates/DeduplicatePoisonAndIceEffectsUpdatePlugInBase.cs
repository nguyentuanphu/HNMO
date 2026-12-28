// <copyright file="DeduplicatePoisonAndIceEffectsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// Deduplicates duplicate Poisoned (55) and Iced (56) <see cref="MagicEffectDefinition"/> entries
/// in older databases while preserving distinct duration/chance variants and updating references.
/// </summary>
public abstract class DeduplicatePoisonAndIceEffectsUpdatePlugInBase : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Deduplicate Poisoned and Iced magic effects";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Removes duplicate Poisoned (55) and Iced (56) magic effect definitions in older databases and re-points skill and item references to the canonical definition.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 27, 20, 20, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var groups = gameConfiguration.MagicEffects
            .Where(e => e.Number is (short)MagicEffectNumber.Poisoned or (short)MagicEffectNumber.Iced)
            .GroupBy(BuildEffectSignature)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in groups)
        {
            var canonical = group.First();
            foreach (var duplicate in group.Skip(1).ToList())
            {
                foreach (var skill in gameConfiguration.Skills.Where(s => ReferenceEquals(s.MagicEffectDef, duplicate)))
                {
                    skill.MagicEffectDef = canonical;
                }

                foreach (var item in gameConfiguration.Items.Where(i => ReferenceEquals(i.ConsumeEffect, duplicate)))
                {
                    item.ConsumeEffect = canonical;
                }

                foreach (var buff in gameConfiguration.Monsters.SelectMany(m => m.Buffs).Where(b => ReferenceEquals(b.MagicEffectDefinition, duplicate)))
                {
                    buff.MagicEffectDefinition = canonical;
                }

                gameConfiguration.MagicEffects.Remove(duplicate);
                await context.DeleteAsync(duplicate).ConfigureAwait(false);
            }
        }
    }

    private static string BuildEffectSignature(MagicEffectDefinition effect)
    {
        return string.Join(
            '|',
            effect.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            effect.Name.Value ?? string.Empty,
            effect.SubType.ToString(System.Globalization.CultureInfo.InvariantCulture),
            effect.InformObservers ? "1" : "0",
            effect.StopByDeath ? "1" : "0",
            effect.SendDuration ? "1" : "0",
            effect.DurationDependsOnTargetLevel ? "1" : "0",
            effect.MonsterTargetLevelDivisor.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            effect.PlayerTargetLevelDivisor.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            SerializeValue(effect.Chance),
            SerializeValue(effect.ChancePvp),
            SerializeValue(effect.Duration),
            SerializeValue(effect.DurationPvp),
            SerializePowerUps(effect.PowerUpDefinitions),
            SerializePowerUps(effect.PowerUpDefinitionsPvp));
    }

    private static string SerializePowerUps(IEnumerable<HNMO.DataModel.Attributes.PowerUpDefinition>? powerUps)
    {
        if (powerUps is null)
        {
            return string.Empty;
        }

        var entries = powerUps
            .Select(p => $"{p.TargetAttribute?.Id.ToString() ?? string.Empty}={SerializeValue(p.Boost)}")
            .OrderBy(s => s, StringComparer.Ordinal);
        return string.Join(';', entries);
    }

    private static string SerializeValue(HNMO.DataModel.Attributes.PowerUpDefinitionValue? value)
    {
        if (value is null)
        {
            return "null";
        }

        var constant = value.ConstantValue is { } c
            ? $"{c.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}:{(int)c.AggregateType}"
            : "none";
        var max = value.MaximumValue?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "none";
        var related = value.RelatedValues is { Count: > 0 }
            ? string.Join(
                ',',
                value.RelatedValues
                    .Select(r => $"{r.InputAttribute?.Id.ToString() ?? string.Empty}:{(int)r.InputOperator}:{r.InputOperand.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}:{(int)r.AggregateType}")
                    .OrderBy(s => s, StringComparer.Ordinal))
            : string.Empty;
        return $"{constant}/{max}/[{related}]";
    }
}
