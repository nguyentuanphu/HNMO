// <copyright file="NewerSkillsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.Initialization.PlugIns.CharacterCreated;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Stops characters of Classic 0.97d from getting skills which are newer than this version: Mana Rays of new Magic Gladiators
/// (<see cref="AddManaRaysForMagicGladiator"/>) and HNMO's own skills, which are learned by level (<see cref="LearnSkillsByLevelPlugIn"/>).
/// </summary>
/// <remarks>
/// It switches the plug-ins off; the host can switch them on again. A list of skills by level which the host changed is left alone.
/// Characters which know a skill already keep it.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.NewerSkillsUpdatePlugIn097d_Name), Description = nameof(PlugInResources.NewerSkillsUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("A1F63C58-72DE-4B09-8C47-3E95D20B6F1A")]
public class NewerSkillsUpdatePlugIn097d : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.NewerSkillsUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.NewerSkillsUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 23, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        SwitchOff(context, gameConfiguration, typeof(AddManaRaysForMagicGladiator).GUID);
        var learnByLevel = typeof(LearnSkillsByLevelPlugIn).GUID;
        if (HasDefaultSkills(gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == learnByLevel)))
        {
            SwitchOff(context, gameConfiguration, learnByLevel);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Switches a plug-in off.</summary>
    /// <param name="context">The persistence context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="typeId">The id of the plug-in.</param>
    internal static void SwitchOff(IContext context, GameConfiguration gameConfiguration, Guid typeId)
    {
        if (gameConfiguration.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeId) is not { } plugInConfiguration)
        {
            // Without a saved configuration, a plug-in is active.
            plugInConfiguration = context.CreateNew<PlugInConfiguration>();
            plugInConfiguration.SetGuid(typeId);
            plugInConfiguration.TypeId = typeId;
            gameConfiguration.PlugInConfigurations.Add(plugInConfiguration);
        }

        plugInConfiguration.IsActive = false;
    }

    private static bool HasDefaultSkills(PlugInConfiguration? plugInConfiguration)
    {
        if (string.IsNullOrWhiteSpace(plugInConfiguration?.CustomConfiguration))
        {
            return true;
        }

        var saved = new HashSet<(int Skill, int Level)>();
        try
        {
            Collect(JsonNode.Parse(plugInConfiguration.CustomConfiguration), saved);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // Settings this update can't read stay as they are.
            return false;
        }

        return saved.SetEquals(LearnSkillsByLevelPlugInConfiguration.CreateDefault().Skills.Select(s => ((int)s.SkillNumber, s.MinimumLevel)));
    }

    // The admin panel saves lists with reference markers, so the entries are searched instead of deserialized.
    private static void Collect(JsonNode? node, HashSet<(int Skill, int Level)> skills)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    Collect(item, skills);
                }

                break;
            case JsonObject obj:
                var values = obj.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
                if (values.TryGetValue(nameof(LearnSkillsByLevelPlugInConfiguration.SkillOfLevel.SkillNumber), out var number) && number is not null)
                {
                    skills.Add((number.GetValue<int>(), values.GetValueOrDefault(nameof(LearnSkillsByLevelPlugInConfiguration.SkillOfLevel.MinimumLevel))?.GetValue<int>() ?? 0));
                    break;
                }

                foreach (var value in values.Values)
                {
                    Collect(value, skills);
                }

                break;
            default:
                break;
        }
    }
}
