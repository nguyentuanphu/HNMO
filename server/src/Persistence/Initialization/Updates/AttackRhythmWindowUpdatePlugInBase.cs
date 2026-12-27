// <copyright file="AttackRhythmWindowUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>
/// The first version of the attack rhythm check looked at 12 attacks, which ordinary players reach on one target. A save
/// which still holds exactly that earlier default gets today's default once. Another number stays, and so does a 12 which
/// the host chooses after this update.
/// </summary>
public abstract class AttackRhythmWindowUpdatePlugInBase : UpdatePlugInBase
{
    private const int EarlierDefault = 12;

    /// <inheritdoc />
    public override string Name => HNMO.Persistence.Initialization.Properties.PlugInResources.AttackRhythmWindowUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => HNMO.Persistence.Initialization.Properties.PlugInResources.AttackRhythmWindowUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeof(AntiCheatPlugIn).GUID) is not { } plugInConfiguration
            || string.IsNullOrWhiteSpace(plugInConfiguration.CustomConfiguration))
        {
            // No saved settings: the plug-in's defaults apply.
            return ValueTask.CompletedTask;
        }

        try
        {
            // Only this number is changed, so everything else stays as it was saved, by the server or by the admin panel.
            if (JsonNode.Parse(plugInConfiguration.CustomConfiguration) is JsonObject settings
                && settings[nameof(AntiCheatConfiguration.BotLikeSampleWindow)] is JsonValue value
                && value.TryGetValue<int>(out var window)
                && window == EarlierDefault)
            {
                settings[nameof(AntiCheatConfiguration.BotLikeSampleWindow)] = new AntiCheatConfiguration().BotLikeSampleWindow;
                plugInConfiguration.CustomConfiguration = settings.ToJsonString();
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Settings this update can't read stay as they are; the number can be changed on the admin panel.
        }

        return ValueTask.CompletedTask;
    }
}
