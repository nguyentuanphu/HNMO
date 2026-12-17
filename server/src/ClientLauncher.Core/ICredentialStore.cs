// <copyright file="ICredentialStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Abstraction for storing and retrieving per-server fallback account credentials securely.
/// </summary>
public interface ICredentialStore
{
    /// <summary>
    /// Reads stored username and password for <paramref name="serverKey"/>, if present.
    /// </summary>
    /// <param name="serverKey">Canonical server key.</param>
    /// <returns>Saved username/password pair or <c>null</c>.</returns>
    (string Username, string Password)? TryLoad(string serverKey);

    /// <summary>
    /// Saves fallback credentials for <paramref name="serverKey"/>.
    /// </summary>
    /// <param name="serverKey">Canonical server key.</param>
    /// <param name="username">Account username.</param>
    /// <param name="password">Account password.</param>
    /// <returns><c>true</c> if stored securely; otherwise <c>false</c>.</returns>
    bool Save(string serverKey, string username, string password);

    /// <summary>
    /// Deletes saved credentials for <paramref name="serverKey"/>.
    /// </summary>
    /// <param name="serverKey">Canonical server key.</param>
    void Delete(string serverKey);
}
