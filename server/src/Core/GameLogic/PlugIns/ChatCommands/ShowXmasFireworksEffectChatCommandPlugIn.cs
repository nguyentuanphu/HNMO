// <copyright file="ShowXmasFireworksEffectChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;

/// <summary>Shows the fireworks of Christmas.</summary>
[Guid("0E23E4CE-6E7B-4F29-92D8-04A1335EC722")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowXmasFireworksEffectChatCommandPlugIn_Name), Description = nameof(PlugInResources.ShowXmasFireworksEffectChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CoordinatesCommandArgs))]
public class ShowXmasFireworksEffectChatCommandPlugIn() : FireworksChatCommandPlugInBase(ItemDropEffect.ChristmasFireworks)
{
    private const string Command = "/xmasfireworks";

    /// <inheritdoc />
    public override string Key => Command;
}
