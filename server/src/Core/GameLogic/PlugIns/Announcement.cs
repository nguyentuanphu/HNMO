// <copyright file="Announcement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.Interfaces;

/// <summary>A message which is shown to all players now and then.</summary>
public class Announcement
{
    /// <summary>Gets or sets the text. Each player sees it in the own language.</summary>
    public LocalizedString Text { get; set; } = string.Empty;

    /// <summary>Gets or sets where it's shown.</summary>
    public MessageType Type { get; set; }
}
