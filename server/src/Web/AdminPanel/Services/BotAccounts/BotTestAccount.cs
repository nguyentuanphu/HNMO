// <copyright file="BotTestAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>
/// An account which was made for the test with real accounts.
/// </summary>
/// <param name="LoginName">The login name.</param>
/// <param name="Password">The password. It is only in memory.</param>
/// <param name="CharacterName">The name of its character.</param>
internal sealed record BotTestAccount(string LoginName, string Password, string CharacterName)
{
    /// <summary>Without the password, so it can't get into a log.</summary>
    /// <returns>The name.</returns>
    public override string ToString() => this.LoginName;
}
