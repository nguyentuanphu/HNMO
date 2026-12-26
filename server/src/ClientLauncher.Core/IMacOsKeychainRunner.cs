// <copyright file="IMacOsKeychainRunner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Abstraction over macOS Keychain secret reads and writes so unit tests can exercise
/// locked, denied, timed-out, missing, and existing Keychain states deterministically.
/// </summary>
public interface IMacOsKeychainRunner
{
    /// <summary>
    /// Reads the secret stored under <paramref name="service"/> and <paramref name="account"/>.
    /// </summary>
    /// <param name="service">Keychain service identifier.</param>
    /// <param name="account">Keychain account identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured <see cref="KeychainReadResult"/>.</returns>
    Task<KeychainReadResult> ReadSecretAsync(string service, string account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a new secret under <paramref name="service"/> and <paramref name="account"/> without overwriting an existing entry.
    /// </summary>
    /// <param name="service">Keychain service identifier.</param>
    /// <param name="account">Keychain account identifier.</param>
    /// <param name="secret">Secret payload to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured <see cref="KeychainWriteResult"/>.</returns>
    Task<KeychainWriteResult> WriteSecretAsync(string service, string account, string secret, CancellationToken cancellationToken = default);
}
