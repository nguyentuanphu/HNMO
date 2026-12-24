// <copyright file="ExternalChatScope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>For whom a message from outside of the game is. The numbers are those of the packet.</summary>
public enum ExternalChatScope
{
    /// <summary>The guild.</summary>
    Guild = 0,

    /// <summary>The alliance.</summary>
    Alliance = 1,

    /// <summary>Everybody.</summary>
    World = 2,
}
