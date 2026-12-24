// <copyright file="SlideNoticeChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Shows a text which slides over the screen.</summary>
[Guid("6F0B8F37-3C1D-4E5A-9B7E-2D4C8A1F5E93")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SlideNoticeChatCommandPlugIn_Name), Description = nameof(PlugInResources.SlideNoticeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command)]
public class SlideNoticeChatCommandPlugIn() : NoticeChatCommandPlugInBase(MessageType.SlideNotice)
{
    private const string Command = "/slidenotice";

    /// <inheritdoc />
    public override string Key => Command;
}
