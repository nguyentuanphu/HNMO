// <copyright file="BotGearLevelUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets the bots of existing databases wear items up to +15. The former default of +9 kept them from the combinations
/// for +10 to +15. Every other level was set by the host and stays.
/// </summary>
public abstract class BotGearLevelUpdatePlugInBase : UpdatePlugInBase
{
    private const int FormerDefault = 9;

    /// <inheritdoc />
    public override string Name => PlugInResources.BotGearLevelUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.BotGearLevelUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 4, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(BotFeaturePlugIn).GUID) is not { CustomConfiguration.Length: > 0 } plugIn)
        {
            // Without saved settings, the new default applies already.
            return ValueTask.CompletedTask;
        }

        // Only this one value is touched, so all other settings of the host stay as they were saved.
        JsonObject? settings;
        try
        {
            settings = JsonNode.Parse(plugIn.CustomConfiguration) as JsonObject;
        }
        catch (JsonException)
        {
            return ValueTask.CompletedTask;
        }

        if (settings?[nameof(BotConfiguration.MaxWearItemLevel)] is JsonValue value && value.TryGetValue(out int level) && level == FormerDefault)
        {
            settings[nameof(BotConfiguration.MaxWearItemLevel)] = new BotConfiguration().MaxWearItemLevel;
            plugIn.CustomConfiguration = settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        return ValueTask.CompletedTask;
    }
}
