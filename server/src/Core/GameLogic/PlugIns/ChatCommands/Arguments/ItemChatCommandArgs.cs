// <copyright file="ItemChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

using System.ComponentModel.DataAnnotations;

/// <summary>A new item.</summary>
public class ItemChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the group of the item.</summary>
    [Argument("group")]
    [ValueReference(ChatCommandValueReference.ItemGroup)]
    public byte Group { get; set; }

    /// <summary>Gets or sets the number of the item in its group.</summary>
    [Argument("number")]
    [ValueReference(ChatCommandValueReference.ItemNumber, GroupWith = nameof(Group))]
    public short Number { get; set; }

    /// <summary>Gets or sets the level.</summary>
    [Argument("lvl", false)]
    public byte Level { get; set; }

    /// <summary>Gets or sets the excellent options; each option is a bit, and the first one is 1.</summary>
    [Argument("ex", false)]
    public byte ExcellentOptions { get; set; }

    /// <summary>Gets or sets a value indicating whether it has its skill.</summary>
    [Argument("sk", false)]
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether it has luck.</summary>
    [Argument("lu", false)]
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the level of the usual option.</summary>
    [Argument("opt", false)]
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the number of the ancient set of this item.</summary>
    [Argument("anc", false)]
    [Range(0, 2)]
    public byte AncientSet { get; set; }

    /// <summary>Gets or sets the level of the bonus of the ancient set: 2, or else 1.</summary>
    [Argument("ancBonuslvl", false)]
    public byte AncientBonusLevel { get; set; }

    /// <summary>Gets or sets why the item is made.</summary>
    [Argument("reason", false)]
    public string? Reason { get; set; }
}
