// <copyright file="PandoraPickRepairMaxDurabilityUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.S6Events;

/// <summary>
/// Raises the Pandora Pick repair durability cap from the former default of 120 to 255 in saved
/// <see cref="S6EventsConfiguration"/> settings, matching a new pick's durability while leaving any
/// host-customized value untouched.
/// </summary>
public abstract class PandoraPickRepairMaxDurabilityUpdatePlugInBase : UpdatePlugInBase
{
    private const int OldDefaultMaxDurability = 120;
    private const int NewDefaultMaxDurability = 255;

    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.PandoraPickRepairMaxDurabilityUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 13, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var plugInConfiguration in gameConfiguration.PlugInConfigurations.Where(c => c.TypeId == typeof(S6EventsPlugIn).GUID))
        {
            if (string.IsNullOrWhiteSpace(plugInConfiguration.CustomConfiguration))
            {
                // No saved settings: the plug-in's defaults (255) apply.
                continue;
            }

            try
            {
                // Mutate only MiningRepairMaxDurability in place so reference markers and every other setting stay intact.
                if (JsonNode.Parse(plugInConfiguration.CustomConfiguration) is JsonObject settings
                    && settings[nameof(S6EventsConfiguration.MiningRepairMaxDurability)] is JsonValue maxDurNode
                    && maxDurNode.TryGetValue<int>(out var currentMaxDurability)
                    && currentMaxDurability == OldDefaultMaxDurability)
                {
                    settings[nameof(S6EventsConfiguration.MiningRepairMaxDurability)] = NewDefaultMaxDurability;
                    plugInConfiguration.CustomConfiguration = settings.ToJsonString(IndentedJsonOptions);
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                // Not the settings which this update knows.
            }
        }

        return ValueTask.CompletedTask;
    }
}
