// <copyright file="AddAgilityStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Adds free points to the agility.</summary>
[Guid("43156A52-03EE-42C0-88BF-CA9665DC8E1E")]
[PlugIn]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddAgilityStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("agi"), IDisabledByDefault
{
    private const string Command = "/addagi";

    /// <inheritdoc />
    public override string Key => Command;
}
