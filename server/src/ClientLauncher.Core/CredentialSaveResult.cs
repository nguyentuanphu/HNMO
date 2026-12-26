// <copyright file="CredentialSaveResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Structured outcome of saving credentials for a server via <see cref="MacOsCredentialStore"/>.
/// </summary>
/// <param name="Status">Structured Keychain/vault status.</param>
/// <param name="Saved"><c>true</c> if credentials were encrypted and written.</param>
/// <param name="ErrorDetail">Optional diagnostic message when saving failed.</param>
public sealed record CredentialSaveResult(
    CredentialStoreStatus Status,
    bool Saved,
    string? ErrorDetail = null);
