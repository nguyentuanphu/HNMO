// <copyright file="ChatCommandInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;

/// <summary>Describes a command, so that a client can offer it.</summary>
/// <param name="Command">The command, with its slash.</param>
/// <param name="Name">Its name in the language of the player.</param>
/// <param name="Description">What it does, in the language of the player; empty if nothing tells it.</param>
/// <param name="MinimumCharacterStatus">The lowest status of a character which may use it.</param>
/// <param name="Parameters">The values behind the command, in their order.</param>
public sealed record ChatCommandInfo(string Command, string Name, string Description, CharacterStatus MinimumCharacterStatus, IReadOnlyList<ChatCommandParameterInfo> Parameters);
