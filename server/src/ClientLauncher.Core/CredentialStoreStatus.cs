// <copyright file="CredentialStoreStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Structured outcome status returned by credential-store and macOS Keychain operations.
/// </summary>
public enum CredentialStoreStatus
{
    /// <summary>An existing credential item was found and read.</summary>
    Found,

    /// <summary>A credential item was saved cleanly.</summary>
    Saved,

    /// <summary>No credential item exists yet for the requested key.</summary>
    NotFound,

    /// <summary>The macOS Keychain is locked or user interaction is currently disallowed.</summary>
    Locked,

    /// <summary>The user denied access or authentication failed for the Keychain item.</summary>
    Denied,

    /// <summary>The Keychain helper exceeded its timeout and was terminated.</summary>
    TimedOut,

    /// <summary>No OS Keychain or injected secret runner is available on this platform.</summary>
    Unavailable,

    /// <summary>An unexpected Keychain or vault storage error occurred.</summary>
    Error,
}
