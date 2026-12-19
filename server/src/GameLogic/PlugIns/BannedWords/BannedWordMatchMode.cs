// <copyright file="BannedWordMatchMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BannedWords;

using System.Text.Json.Serialization;

/// <summary>
/// Match mode used when evaluating candidate character, guild, or account names.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BannedWordMatchMode
{
    /// <summary>
    /// Matches any folded, repeat-collapsed occurrence anywhere inside the name.
    /// </summary>
    Substring = 0,

    /// <summary>
    /// Matches exact names (case-insensitively) or prefixes followed by a digit, underscore,
    /// or uppercase letter right after a lowercase letter.
    /// </summary>
    WholeOrPrefix = 1,
}
