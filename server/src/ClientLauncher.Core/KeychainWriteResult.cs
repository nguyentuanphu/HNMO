// <copyright file="KeychainWriteResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Outcome of writing a secret to macOS Keychain or an injected stand-in runner.
/// </summary>
/// <param name="Status">Structured status (<see cref="CredentialStoreStatus.Saved"/> on success).</param>
/// <param name="ExitCode">Helper exit code when available.</param>
/// <param name="ErrorDetail">Optional diagnostic message when a failure occurred.</param>
public sealed record KeychainWriteResult(
    CredentialStoreStatus Status,
    int? ExitCode = null,
    string? ErrorDetail = null);
