// <copyright file="ShowFireworksEffectChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Shows the usual fireworks.</summary>
[Guid("658F7F9D-B8FF-4D52-A835-5B3D658B6B9F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowFireworksEffectChatCommandPlugIn_Name), Description = nameof(PlugInResources.ShowFireworksEffectChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CoordinatesCommandArgs))]
public class ShowFireworksEffectChatCommandPlugIn() : FireworksChatCommandPlugInBase(ItemDropEffect.Fireworks)
{
    private const string Command = "/fireworks";

    /// <inheritdoc />
    public override string Key => Command;
}
