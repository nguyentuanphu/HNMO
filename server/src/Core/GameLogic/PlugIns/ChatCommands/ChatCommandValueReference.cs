// <copyright file="ChatCommandValueReference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>What a value of a command stands for, so that a client can offer a choice. The numbers are those of the packet.</summary>
public enum ChatCommandValueReference
{
    /// <summary>Only the value itself.</summary>
    None = 0,

    /// <summary>The name of a character.</summary>
    CharacterName = 1,

    /// <summary>The name of an account.</summary>
    AccountName = 2,

    /// <summary>The name of a guild.</summary>
    GuildName = 3,

    /// <summary>The number or the name of a map.</summary>
    Map = 4,

    /// <summary>The x-coordinate on a map.</summary>
    MapCoordinateX = 5,

    /// <summary>The y-coordinate on a map.</summary>
    MapCoordinateY = 6,

    /// <summary>The group of an item.</summary>
    ItemGroup = 7,

    /// <summary>The number of an item in its group.</summary>
    ItemNumber = 8,

    /// <summary>The number of a kind of monsters or NPCs.</summary>
    MonsterNumber = 9,

    /// <summary>The number of something on the map.</summary>
    ObjectId = 10,

    /// <summary>The number of a skill.</summary>
    SkillNumber = 11,

    /// <summary>The code of a language.</summary>
    LanguageIsoCode = 12,
}
