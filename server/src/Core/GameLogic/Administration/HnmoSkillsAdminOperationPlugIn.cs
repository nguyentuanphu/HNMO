// <copyright file="HnmoSkillsAdminOperationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Admin operation allowing operators to learn or unlearn Season 9 / high-ID skills (700..727) on an online character.</summary>
[Guid("e2b54c17-6a9d-4f38-b1c0-7d83a5f9e264")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoSkillsAdminOperationPlugIn_Name), Description = nameof(PlugInResources.HnmoSkillsAdminOperationPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HnmoSkillsAdminOperationPlugIn : IAdminOperationPlugIn
{
    private const string OperationName = "hnmo_skills_set";
    private const short MinSkillNumber = 700;
    private const short MaxSkillNumber = 727;

    private static readonly JsonObject Schema = new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("characterName", "characterId", "skillNumber", "learn"),
        ["properties"] = new JsonObject
        {
            ["characterName"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 10 },
            ["characterId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid" },
            ["skillNumber"] = new JsonObject { ["type"] = "integer", ["minimum"] = MinSkillNumber, ["maximum"] = MaxSkillNumber },
            ["learn"] = new JsonObject { ["type"] = "boolean" },
        },
    };

    /// <inheritdoc />
    public string Key => OperationName;

    /// <inheritdoc />
    public AdminPluginOperationInfo Operation { get; } = new(
        PlugInId: new("e2b54c17-6a9d-4f38-b1c0-7d83a5f9e264"),
        Name: OperationName,
        Description: "Learns or removes a class-qualified skill (700..727) on an online character.",
        MinimumRole: "Operator",
        ReadOnly: false,
        Destructive: false,
        Idempotent: true,
        InputSchema: Schema);

    /// <inheritdoc />
    public async ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken)
    {
        var (_, _, skill, learn, knownBefore) = await ResolveAsync(context, arguments).ConfigureAwait(false);
        return BuildPreviewObject(knownBefore, learn, skill.Number);
    }

    /// <inheritdoc />
    public async ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
    {
        var (player, skillList, skill, learn, knownBefore) = await ResolveAsync(context, arguments).ConfigureAwait(false);
        if (expectedPreview is not null)
        {
            if (!TryReadBool(expectedPreview["before"], out var expectedBefore))
            {
                throw new ArgumentException("Character skill state changed after preview.");
            }

            var expectedSkill = TryReadInt(expectedPreview["skillNumber"]);
            if (expectedBefore != knownBefore || (expectedSkill is not null && expectedSkill != skill.Number))
            {
                throw new ArgumentException("Character skill state changed after preview.");
            }
        }

        if (knownBefore == learn)
        {
            return BuildResultObject(player.Name, skill.Number, learn, knownBefore, learn, changed: false);
        }

        if (learn)
        {
            skillList.Learn(skill);
        }
        else
        {
            ((SkillList)skillList).ForgetLearnedSkill(skill.Number);
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
        return BuildResultObject(player.Name, skill.Number, learn, knownBefore, learn, changed: true);
    }

    private static async ValueTask<(Player Player, ISkillList SkillList, Skill Skill, bool Learn, bool KnownBefore)> ResolveAsync(IGameContext context, JsonObject arguments)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arguments);

        if (!TryReadString(arguments["characterName"], out var rawCharacterName))
        {
            throw new ArgumentException("characterName must be 1 to 10 characters.");
        }

        var characterName = rawCharacterName?.Trim();
        if (string.IsNullOrEmpty(characterName) || characterName.Length > 10)
        {
            throw new ArgumentException("characterName must be 1 to 10 characters.");
        }

        if (!TryReadString(arguments["characterId"], out var idStr) || !Guid.TryParse(idStr, out var characterId))
        {
            throw new ArgumentException("Invalid characterId.");
        }

        if (TryReadInt(arguments["skillNumber"]) is not { } rawSkill || rawSkill < MinSkillNumber || rawSkill > MaxSkillNumber)
        {
            throw new ArgumentException($"skillNumber must be between {MinSkillNumber} and {MaxSkillNumber}.");
        }

        if (!TryReadBool(arguments["learn"], out var learn))
        {
            throw new ArgumentException("learn boolean flag is required.");
        }

        var skill = context.Configuration.Skills.FirstOrDefault(s => s.Number == rawSkill)
            ?? throw new ArgumentException($"Skill {rawSkill} does not exist.");

        var players = await context.GetPlayersAsync().ConfigureAwait(false);
        var player = players.FirstOrDefault(p =>
            p.PlayerState.CurrentState == PlayerState.EnteredWorld
            && p.SelectedCharacter is { } ch
            && ch.Id == characterId
            && string.Equals(ch.Name, characterName, StringComparison.OrdinalIgnoreCase));

        if (player is not { SelectedCharacter: { } character, SkillList: { } skillList })
        {
            throw new ArgumentException($"Character '{characterName}' is not currently in the game.");
        }

        if (character.CharacterClass is null || !skill.QualifiedCharacters.Contains(character.CharacterClass))
        {
            throw new ArgumentException($"Skill {rawSkill} cannot be used by class '{character.CharacterClass?.Name}'.");
        }

        var knownBefore = character.LearnedSkills.Any(e => e.Skill?.Number == skill.Number);
        return (player, skillList, skill, learn, knownBefore);
    }

    private static bool TryReadString(JsonNode? node, out string? value)
    {
        if (node is JsonValue val && val.TryGetValue<string>(out var text))
        {
            value = text;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryReadBool(JsonNode? node, out bool value)
    {
        if (node is JsonValue val && val.TryGetValue<bool>(out var flag))
        {
            value = flag;
            return true;
        }

        value = false;
        return false;
    }

    private static int? TryReadInt(JsonNode? node)
    {
        if (node is not JsonValue val)
        {
            return null;
        }

        if (val.TryGetValue<int>(out var intVal))
        {
            return intVal;
        }

        if (val.TryGetValue<short>(out var shortVal))
        {
            return shortVal;
        }

        return val.TryGetValue<long>(out var longVal) && longVal is >= int.MinValue and <= int.MaxValue ? (int)longVal : null;
    }

    private static JsonObject BuildPreviewObject(bool before, bool after, int skillNumber) => new()
    {
        ["skillNumber"] = skillNumber,
        ["before"] = before,
        ["after"] = after,
    };

    private static JsonObject BuildResultObject(string characterName, int skillNumber, bool learn, bool before, bool after, bool changed) => new()
    {
        ["characterName"] = characterName,
        ["skillNumber"] = skillNumber,
        ["learn"] = learn,
        ["before"] = before,
        ["after"] = after,
        ["changed"] = changed,
    };
}
