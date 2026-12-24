// <copyright file="AddStrengthStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Adds free points to the strength.</summary>
[Guid("21B15D95-BA2F-40A3-AB7D-8BD886FAEAE5")]
[PlugIn]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddStrengthStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("str"), IDisabledByDefault
{
    private const string Command = "/addstr";

    /// <inheritdoc />
    public override string Key => Command;
}
