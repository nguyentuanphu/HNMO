// <copyright file="MessageType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The way in which a message is shown to players.</summary>
public enum MessageType
{
    /// <summary>A golden text in the center.</summary>
    GoldenCenter = 0,

    /// <summary>A blue text.</summary>
    BlueNormal = 1,

    /// <summary>A notice of the guild.</summary>
    GuildNotice = 2,

    /// <summary>A sliding notice.</summary>
    SlideNotice = 3,
}
