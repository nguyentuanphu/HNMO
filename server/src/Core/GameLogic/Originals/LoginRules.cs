// <copyright file="LoginRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Login;

/// <summary>Stands in for the original rules about logins.</summary>
/// <remarks>Missing: the lock after wrong passwords, moderation, maintenance, accounts of hosts and accounts which realms share.</remarks>
public sealed class LoginRules : ILoginRules
{
    /// <summary>Gets the instance.</summary>
    public static LoginRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsLocked(Player player, string loginName) => false;

    /// <inheritdoc />
    public void RecordAttempt(Player player, string loginName, bool isRight)
    {
        // Nothing is locked here.
    }

    /// <inheritdoc />
    public ValueTask<LoginResult?> RefuseAsync(Player player, string loginName) => new((LoginResult?)null);
}
