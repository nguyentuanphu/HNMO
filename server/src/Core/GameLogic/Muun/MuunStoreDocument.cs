// <copyright file="MuunStoreDocument.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Root JSON document stored under section <c>s9.muun</c> in <see cref="PlugIns.IHnmoStateStore"/>.</summary>
public sealed class MuunStoreDocument
{
    /// <summary>Gets or sets Muun state records keyed by character identifier.</summary>
    public Dictionary<string, MuunCharacterState> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
