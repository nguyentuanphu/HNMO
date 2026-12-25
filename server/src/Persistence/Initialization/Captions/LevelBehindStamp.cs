// <copyright file="LevelBehindStamp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Captions;

using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>
/// Descriptions of drop groups for tickets with several levels. Older versions added the level ("+3") behind the stamp of
/// the texts, where nobody saw it and where it kept corrected names away. The group has the level in a field of its own.
/// </summary>
internal static partial class LevelBehindStamp
{
    /// <summary>Removes the level, so that the description is linked to the name of the item again. Texts which the host changed stay.</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The number of corrected descriptions.</returns>
    public static int Remove(GameConfiguration gameConfiguration)
    {
        var corrected = 0;
        foreach (var group in gameConfiguration.DropItemGroups)
        {
            if (Pattern().Match(group.Description.Value ?? string.Empty) is { Success: true } match
                && new LocalizedString(match.Groups["texts"].Value) is { IsUnchangedSinceSourceStamp: true } texts)
            {
                group.Description = texts;
                corrected++;
            }
        }

        return corrected;
    }

    [GeneratedRegex(@"^(?<texts>.*\|\|@stamp=[0-9a-f]{8})\+[0-9]{1,2}$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Pattern();
}
