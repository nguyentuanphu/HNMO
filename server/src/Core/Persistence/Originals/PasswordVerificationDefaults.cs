// <copyright file="PasswordVerificationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>What is needed to check a password when there is no account.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public static class PasswordVerificationDefaults
{
    /// <summary>Gets a hash which no password has. To check it takes as long as for an account.</summary>
    public static string DummyBCryptHash { get; } = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), 11);
}
