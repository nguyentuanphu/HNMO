// <copyright file="AppleHealingUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>
/// Lets apples heal 10 % of the maximum health, as the original ones do: with the former settings they healed nothing from
/// level 50 on. Settings which the host changed are kept.
/// </summary>
public abstract class AppleHealingUpdatePlugInBase : UpdatePlugInBase
{
    private const int OldAdditionalRecover = 50;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.AppleHealingUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.AppleHealingUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 4, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var plugInConfiguration = gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(AppleConsumeHandlerPlugIn).GUID);
        if (string.IsNullOrWhiteSpace(plugInConfiguration?.CustomConfiguration))
        {
            // No saved settings: the plug-in's defaults apply.
            return ValueTask.CompletedTask;
        }

        try
        {
            // Only this value is replaced in the saved text, so the reference ids of the other settings stay as they are.
            if (JsonNode.Parse(plugInConfiguration.CustomConfiguration) is JsonObject settings
                && settings[nameof(RecoverConsumeHandlerConfiguration.TotalRecoverPercentage)]?.GetValue<double>() == 0
                && settings[nameof(RecoverConsumeHandlerConfiguration.AdditionalRecoverMinusCharacterLevel)]?.GetValue<double>() == OldAdditionalRecover)
            {
                settings[nameof(RecoverConsumeHandlerConfiguration.TotalRecoverPercentage)] = 10;
                plugInConfiguration.CustomConfiguration = settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            // Not the settings which this update knows.
        }

        return ValueTask.CompletedTask;
    }
}
