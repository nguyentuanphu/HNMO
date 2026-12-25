// <copyright file="EffectNamesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Brings the corrected names of the magic effects (see <see cref="MagicEffectNames"/>) to existing databases.
/// </summary>
/// <remarks>
/// A name is only replaced when all of its texts are still the ones which HNMO created (see
/// <see cref="LocalizedString.IsUnchangedSinceSourceStamp"/>), so a name the host changed is kept.
/// </remarks>
public abstract class EffectNamesUpdatePlugInBase : UpdatePlugInBase
{
    private const string SourceKeyPrefix = nameof(MagicEffectNames) + "/";

    /// <inheritdoc />
    public override string Name => PlugInResources.EffectNamesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.EffectNamesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => false;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 1, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var effect in gameConfiguration.MagicEffects)
        {
            var name = effect.Name;
            if (name.SourceKey?.StartsWith(SourceKeyPrefix, StringComparison.Ordinal) is true
                && name.IsUnchangedSinceSourceStamp
                && name.GetFromSource() is { } corrected
                && corrected.SourceStamp != name.SourceStamp)
            {
                effect.Name = corrected;
            }
        }

        return ValueTask.CompletedTask;
    }
}
