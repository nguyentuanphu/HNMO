// <copyright file="ChatCommandValueReference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>What the number in a value of a command stands for, so that a client can offer a choice.</summary>
public enum ChatCommandValueReference
{
    /// <summary>Only the number itself.</summary>
    None = 0,

    /// <summary>An item, together with its group.</summary>
    Item = 1,
}
