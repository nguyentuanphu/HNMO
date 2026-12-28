// <copyright file="DelegatedResetViChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Vietnamese alias for delegated auto-reset (<c>/uythac [on|off|bat|tat]</c>).</summary>
[Guid("7C1F5A38-9E24-4D7B-B6A0-58E2F4C19D73")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DelegatedResetViChatCommandPlugIn_Name), Description = nameof(PlugInResources.DelegatedResetViChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DelegatedResetChatCommandArgs))]
public class DelegatedResetViChatCommandPlugIn : ChatCommandPlugInBase<DelegatedResetChatCommandArgs>
{
    private const string Command = "/uythac";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, DelegatedResetChatCommandArgs arguments)
        => DelegatedResetChatCommandPlugIn.HandleToggleAsync(player, arguments.Mode);
}
