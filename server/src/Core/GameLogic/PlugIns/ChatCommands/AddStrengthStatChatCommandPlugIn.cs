// <copyright file="AddStrengthStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Adds free points to the strength.</summary>
[Guid("21B15D95-BA2F-40A3-AB7D-8BD886FAEAE5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddStrengthStatChatCommandPlugIn_Name), Description = nameof(PlugInResources.AddStrengthStatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddStrengthStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("str"), IDisabledByDefault
{
    private const string Command = "/addstr";

    /// <inheritdoc />
    public override string Key => Command;
}
