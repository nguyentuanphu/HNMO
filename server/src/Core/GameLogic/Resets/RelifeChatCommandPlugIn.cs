// <copyright file="RelifeChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Executes or previews a grand reset (<c>/relife [info]</c>).</summary>
[Guid("5B8E2D14-C7A3-4F96-8D01-3A6E9C42F7B5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RelifeChatCommandPlugIn_Name), Description = nameof(PlugInResources.RelifeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(RelifeChatCommandArgs))]
public class RelifeChatCommandPlugIn : ChatCommandPlugInBase<RelifeChatCommandArgs>
{
    private const string Command = "/relife";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, RelifeChatCommandArgs arguments)
    {
        if (ResetOptionsPlugIn.Find(player.GameContext) is not { } options)
        {
            player.ShowMessage(() => player.GetText("Reset options plug-in is inactive.", "Hệ thống tùy chọn reset chưa được bật."));
            return;
        }

        if (string.Equals(arguments.Action, "info", StringComparison.OrdinalIgnoreCase))
        {
            var info = options.BuildInfoText(player, forRelife: true);
            player.ShowMessage(() => info);
            return;
        }

        var (success, message) = await options.RelifeAsync(player).ConfigureAwait(false);
        if (!success && !string.IsNullOrEmpty(message))
        {
            player.ShowMessage(() => message);
        }
    }
}
