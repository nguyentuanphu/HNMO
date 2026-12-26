// <copyright file="CredentialLoadResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Structured outcome of loading saved credentials for a server from <see cref="MacOsCredentialStore"/>.
/// </summary>
/// <param name="Status">Structured Keychain/vault status.</param>
/// <param name="Credentials">Loaded username/password pair when <paramref name="Status"/> is <see cref="CredentialStoreStatus.Found"/>.</param>
/// <param name="ErrorDetail">Optional diagnostic message when loading failed.</param>
public sealed record CredentialLoadResult(
    CredentialStoreStatus Status,
    (string Username, string Password)? Credentials = null,
    string? ErrorDetail = null);
