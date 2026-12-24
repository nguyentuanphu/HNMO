// <copyright file="UnBanAccChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The account which isn't banned anymore.</summary>
public class UnBanAccChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the login name of the account.</summary>
    [Argument("acc")]
    [ValueReference(ChatCommandValueReference.AccountName)]
    public string AccountName { get; set; } = string.Empty;
}
