// <copyright file="BotIncludeBotsInLoadUpdatePlugInBase.cs" company="HNMO">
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
/// Sets <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/> to <c>false</c> once in saved bot settings
/// when updating to 1.0.9, leaving all other bot settings untouched. Hosts who turn it back on afterwards keep it on.
/// </summary>
public abstract class BotIncludeBotsInLoadUpdatePlugInBase : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.BotIncludeBotsInLoadUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 8, 6, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration, int? installedVersion)
    {
        if (installedVersion is >= 1)
        {
            return ValueTask.CompletedTask;
        }

        return this.ApplyAsync(context, gameConfiguration);
    }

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

        if (settings?[nameof(BotConfiguration.IncludeBotsInLoadIndicators)] is JsonValue value
            && value.TryGetValue(out bool includeBots)
            && includeBots)
        {
            settings[nameof(BotConfiguration.IncludeBotsInLoadIndicators)] = false;
            plugIn.CustomConfiguration = settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        return ValueTask.CompletedTask;
    }
}
