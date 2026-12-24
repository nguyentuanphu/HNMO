// <copyright file="AddCommandStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Adds free points to the command.</summary>
[Guid("EFE421FB-BE79-4656-AF39-D22A105D1455")]
[PlugIn]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddCommandStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("cmd"), IDisabledByDefault
{
    private const string Command = "/addcmd";

    /// <inheritdoc />
    public override string Key => Command;
}
