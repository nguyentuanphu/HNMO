// <copyright file="ClassicMissionsDailyEventUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.PlugIns;

/// <summary>
/// Updates the default daily-event mission title on existing Classic 0.97d databases so it no longer
/// names Chaos Castle, which Classic 0.97d does not have.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("D4B6A90E-7F12-4A31-9C28-51E2E3A097D1")]
public class ClassicMissionsDailyEventUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Classic 0.97d: remove Chaos Castle from daily event mission";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Updates the default daily-event mission title on existing Classic 0.97d databases to name Blood Castle and Devil Square only.";

    private const string OldTitleEn = "Take part in an event to the end (Blood Castle, Devil Square or Chaos Castle)";
    private const string OldTitleVi = "Tham gia một sự kiện đến cuối (Huyết Lâu, Quảng Trường Quỷ hoặc Hỗn Nguyên Lâu)";
    private const string ClassicTitleEn = "Take part in an event to the end (Blood Castle or Devil Square)";
    private const string ClassicTitleVi = "Tham gia một sự kiện đến cuối (Huyết Lâu hoặc Quảng Trường Quỷ)";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var plugInConfiguration = gameConfiguration.PlugInConfigurations
            .FirstOrDefault(p => p.TypeId == typeof(MissionsPlugIn).GUID);
        if (plugInConfiguration is null)
        {
            return ValueTask.CompletedTask;
        }

        MissionsConfiguration? missionsConfig;
        try
        {
            // The settings of a new database and of the admin panel's editor carry reference markers ("$id", lists as "$values").
            var saved = WithoutReferences(JsonNode.Parse(plugInConfiguration.CustomConfiguration ?? "null"))?.ToJsonString();
            missionsConfig = new PlugInConfiguration { CustomConfiguration = saved }.GetConfiguration<MissionsConfiguration>(null);
        }
        catch (JsonException)
        {
            // Settings this update can't read stay as they are; the title can be changed on the admin panel.
            return ValueTask.CompletedTask;
        }

        if (missionsConfig is null)
        {
            return ValueTask.CompletedTask;
        }

        var changed = false;
        foreach (var mission in missionsConfig.Missions.Where(m => m.Id == "daily-event"))
        {
            if (mission.TitleEn == OldTitleEn)
            {
                mission.TitleEn = ClassicTitleEn;
                changed = true;
            }

            if (mission.TitleVi == OldTitleVi)
            {
                mission.TitleVi = ClassicTitleVi;
                changed = true;
            }
        }

        if (changed)
        {
            plugInConfiguration.SetConfiguration(missionsConfig, null);
        }

        return ValueTask.CompletedTask;
    }

    private static JsonNode? WithoutReferences(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj["$values"] is JsonArray values:
                return WithoutReferences(values);
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    if (key is not ("$id" or "$ref"))
                    {
                        result[key] = WithoutReferences(value);
                    }
                }

                return result;
            case JsonArray array:
                var list = new JsonArray();
                foreach (var item in array)
                {
                    list.Add(WithoutReferences(item));
                }

                return list;
            default:
                return node?.DeepClone();
        }
    }
}
