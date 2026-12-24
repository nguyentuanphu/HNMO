// <copyright file="NoticeChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Shows a golden text in the middle of the screen.</summary>
[Guid("2BFC9464-4B76-4D76-8CE1-69B712B65E6C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.NoticeChatCommandPlugIn_Name), Description = nameof(PlugInResources.NoticeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command)]
public class NoticeChatCommandPlugIn() : NoticeChatCommandPlugInBase(MessageType.GoldenCenter)
{
    private const string Command = "/goldnotice";

    /// <inheritdoc />
    public override string Key => Command;
}
