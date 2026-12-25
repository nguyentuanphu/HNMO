// <copyright file="HostRulesNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;
using System.Text.Json;

/// <summary>
/// The notice time of a server without a linked account: a server which was in use before the rules for such servers
/// keeps everything for <see cref="Days"/> days. The server notes the start in the state file; the launcher and the
/// settings only read it here, so they need no reference to the game logic.
/// </summary>
public static class HostRulesNotice
{
    /// <summary>The days of the notice time.</summary>
    public const int Days = 14;

    /// <summary>The name of the start in <see cref="HubFolderLimits.StateFileName"/>.</summary>
    public const string StatePropertyName = "HostRulesNoticeStartedUtc";

    /// <summary>
    /// Returns whether the notice time is over. Without a start which can be read it isn't: a server which hasn't run
    /// with these rules yet, or whose file is damaged, must not lose a season without notice.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns><c>true</c>, if it is over.</returns>
    public static bool IsOver(string saveDirectory, DateTime nowUtc)
    {
        try
        {
            var file = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
            if (!File.Exists(file))
            {
                return false;
            }

            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var state = JsonDocument.Parse(stream);
            return state.RootElement.ValueKind == JsonValueKind.Object
                && state.RootElement.TryGetProperty(StatePropertyName, out var value)
                && value.ValueKind == JsonValueKind.String
                && value.TryGetDateTimeOffset(out var started)
                && nowUtc >= started.UtcDateTime.AddDays(Days);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}
