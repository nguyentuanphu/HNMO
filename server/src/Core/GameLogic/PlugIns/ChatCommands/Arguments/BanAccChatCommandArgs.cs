// <copyright file="BanAccChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The account which is banned.</summary>
public class BanAccChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the login name of the account.</summary>
    [Argument("acc")]
    [ValueReference(ChatCommandValueReference.AccountName)]
    public string AccountName { get; set; } = string.Empty;
}
