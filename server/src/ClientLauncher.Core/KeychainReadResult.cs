// <copyright file="KeychainReadResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Outcome of reading a secret from macOS Keychain or an injected stand-in runner.
/// </summary>
/// <param name="Status">Structured status (<see cref="CredentialStoreStatus.Found"/>, <see cref="CredentialStoreStatus.NotFound"/>, etc.).</param>
/// <param name="Secret">Secret string when <paramref name="Status"/> is <see cref="CredentialStoreStatus.Found"/>; otherwise <c>null</c>.</param>
/// <param name="ExitCode">Helper exit code when available.</param>
/// <param name="ErrorDetail">Optional diagnostic message when a failure occurred.</param>
public sealed record KeychainReadResult(
    CredentialStoreStatus Status,
    string? Secret = null,
    int? ExitCode = null,
    string? ErrorDetail = null);
