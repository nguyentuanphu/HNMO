// <copyright file="AddEnergyStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Adds free points to the energy.</summary>
[Guid("A597B6E7-9395-4CF4-8439-A1D60134B63E")]
[PlugIn]
[ChatCommandHelp(Command, typeof(AddSingleStatChatCommandArgs))]
public class AddEnergyStatChatCommandPlugIn() : AddOneStatChatCommandPlugInBase("ene"), IDisabledByDefault
{
    private const string Command = "/addene";

    /// <inheritdoc />
    public override string Key => Command;
}
