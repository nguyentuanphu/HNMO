// <copyright file="AddVitalityStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Adds free points to the vitality.</summary>
[Guid("370CE86C-E382-4E0F-93F4-AD75FA079129")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddVitalityStatChatCommandPlugIn_Name), Description = nameof(PlugInResources.AddVitalityStatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddVitalityStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("vit"), IDisabledByDefault
{
    private const string Command = "/addvit";

    /// <inheritdoc />
    public override string Key => Command;
}
