// <copyright file="ConfigurationPatch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;

/// <summary>Parses and validates configuration JSON patches (§3.5).</summary>
internal static class ConfigurationPatch
{
    private const int MaxPatchJsonLength = 6_000;
    private const int MaxPatchDepth = 8;

    /// <summary>Parses <paramref name="json"/> into a <see cref="JsonObject"/> enforcing length and depth limits.</summary>
    /// <param name="json">The raw JSON string.</param>
    /// <returns>The parsed JSON object.</returns>
    internal static JsonObject Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxPatchJsonLength)
        {
            throw new AdminOperationException("Configuration patch JSON is empty or exceeds the maximum length.", AdminOperationErrorKind.InvalidInput);
        }

        try
        {
            var node = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true }, new JsonDocumentOptions { MaxDepth = MaxPatchDepth });
            if (node is not JsonObject obj)
            {
                throw new AdminOperationException("Configuration patch must be a JSON object.", AdminOperationErrorKind.InvalidInput);
            }

            return obj;
        }
        catch (AdminOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AdminOperationException($"Invalid configuration patch JSON: {ex.Message}", AdminOperationErrorKind.InvalidInput, ex);
        }
    }

    /// <summary>Validates data annotations and domain bounds on <paramref name="candidate"/> (§3.5).</summary>
    /// <param name="candidate">The candidate configuration object.</param>
    internal static void Validate(object candidate)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(candidate);
        if (!Validator.TryValidateObject(candidate, context, results, validateAllProperties: true))
        {
            var joined = string.Join(" ", results.Select(r => r.ErrorMessage).Where(m => !string.IsNullOrWhiteSpace(m)));
            throw new AdminOperationException(
                string.IsNullOrWhiteSpace(joined)
                    ? "The candidate violates model validation rules. Check required references and field ranges."
                    : joined,
                AdminOperationErrorKind.InvalidInput);
        }

        switch (candidate)
        {
            case GameConfiguration gc when gc.ExperienceRate < 0 || gc.MasterExperienceRate < 0:
                throw new AdminOperationException("Experience rates must be non-negative.", AdminOperationErrorKind.InvalidInput);
            case GameServerDefinition gs when gs.ExperienceRate < 0:
                throw new AdminOperationException("Server experience rate must be non-negative.", AdminOperationErrorKind.InvalidInput);
            case MonsterSpawnArea spawn when spawn.Quantity < 0:
                throw new AdminOperationException("Monster spawn quantity must be non-negative.", AdminOperationErrorKind.InvalidInput);
            case DropItemGroup drop when !double.IsFinite(drop.Chance) || drop.Chance is < 0 or > 1:
                throw new AdminOperationException("Drop group chance must be finite and between 0 and 1.", AdminOperationErrorKind.InvalidInput);
        }
    }
}
