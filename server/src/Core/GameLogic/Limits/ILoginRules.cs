// <copyright file="ILoginRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.GameLogic.Views.Login;

/// <summary>Rules for logins, which come from HNMO itself.</summary>
public interface ILoginRules
{
    /// <summary>Gets a value indicating whether the same account may be logged in across different seasons simultaneously. Defaults to <c>true</c>.</summary>
    bool AllowSameAccountAcrossSeasons => true;

    /// <summary>Determines whether there were too many wrong passwords.</summary>
    /// <param name="player">The player, who isn't logged in yet.</param>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c>, if nobody can log in there now.</returns>
    bool IsLocked(Player player, string loginName);

    /// <summary>Remembers whether a password was right.</summary>
    /// <param name="player">The player.</param>
    /// <param name="loginName">The login name.</param>
    /// <param name="isRight">Whether it was right.</param>
    void RecordAttempt(Player player, string loginName, bool isRight);

    /// <summary>Refuses a login before the password is checked, for example during maintenance, and brings a shared account up to date.</summary>
    /// <param name="player">The player.</param>
    /// <param name="loginName">The login name.</param>
    /// <returns>The answer to the client; <c>null</c> if the login can go on.</returns>
    ValueTask<LoginResult?> RefuseAsync(Player player, string loginName);
}
