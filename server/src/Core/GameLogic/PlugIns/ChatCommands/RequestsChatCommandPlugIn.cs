// <copyright file="RequestsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/requests</c> to allow or block incoming party and duel invitations.</summary>
[Guid("7d1a2b3c-4e5f-4a6b-8c7d-9e0f1a2b3c4d")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RequestsChatCommandPlugIn_Name), Description = nameof(PlugInResources.RequestsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(RequestsChatCommandArgs))]
public class RequestsChatCommandPlugIn : ChatCommandPlugInBase<RequestsChatCommandArgs>
{
    private const string Command = "/requests";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, RequestsChatCommandArgs arguments)
    {
        if (QolPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("The /requests command is disabled.", "Lệnh /requests đang tắt."));
            return default;
        }

        var (_, _, message) = plugIn.SetRequestsMode(player, arguments.Mode);
        player.ShowMessage(() => message);
        return default;
    }
}
