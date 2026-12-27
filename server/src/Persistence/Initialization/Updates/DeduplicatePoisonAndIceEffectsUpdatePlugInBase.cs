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
            .GroupBy(e => (
                e.Number,
                e.SubType,
                Duration: e.Duration?.ConstantValue.Value ?? 0f,
                Chance: e.Chance?.ConstantValue.Value ?? 0f,
                TargetAttributeId: e.PowerUpDefinitions.FirstOrDefault()?.TargetAttribute?.Id))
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

                gameConfiguration.MagicEffects.Remove(duplicate);
                await context.DeleteAsync(duplicate).ConfigureAwait(false);
            }
        }
    }
}
