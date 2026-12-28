// <copyright file="BannedWordChatAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How <see cref="HnmoBannedWordsFilterPlugIn"/> handles matching chat messages.</summary>
public enum BannedWordChatAction
{
    /// <summary>Replaces matched words with asterisks.</summary>
    Censor = 0,

    /// <summary>Drops the entire chat message.</summary>
    Block = 1,
}
