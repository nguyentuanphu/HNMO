// <copyright file="IWebhookSecretProtector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;

/// <summary>
/// Protects webhook URLs and webhook bearer/HMAC secrets at rest while preserving backward-compatible
/// reads of legacy plaintext values.
/// </summary>
public interface IWebhookSecretProtector
{
    /// <summary>Returns whether <paramref name="storedValue"/> carries the protected envelope prefix.</summary>
    /// <param name="storedValue">Raw stored string.</param>
    /// <returns><see langword="true"/> if protected at rest.</returns>
    bool IsProtected(string? storedValue);

    /// <summary>Protects a plaintext secret for persistence (idempotent if already protected; empty stays empty).</summary>
    /// <param name="plaintext">Plaintext or already-protected value.</param>
    /// <returns>Protected string for storage.</returns>
    string Protect(string? plaintext);

    /// <summary>Unprotects a stored value; legacy unprefixed plaintext values are returned as-is.</summary>
    /// <param name="storedValue">Stored secret value.</param>
    /// <returns>Plaintext secret.</returns>
    /// <exception cref="System.Security.Cryptography.CryptographicException">A protected value was tampered with or cannot be decrypted.</exception>
    string Unprotect(string? storedValue);

    /// <summary>Attempts to unprotect a stored value; returns <see langword="false"/> if a protected value is tampered or undecryptable.</summary>
    /// <param name="storedValue">Stored secret value.</param>
    /// <param name="plaintext">Recovered plaintext when successful; empty otherwise.</param>
    /// <returns><see langword="true"/> on success or legacy plaintext; <see langword="false"/> when decryption failed.</returns>
    bool TryUnprotect(string? storedValue, out string plaintext);
}

/// <summary>
/// Shared constants and fail-closed fallback helpers for webhook secret protection across assemblies
/// that do not directly reference ASP.NET Core Data Protection.
/// </summary>
public static class WebhookSecretProtection
{
    /// <summary>Prefix identifying DataProtection-encrypted webhook secrets at rest.</summary>
    public const string ProtectedPrefix = "dp:v1:";

    /// <summary>Data Protection purpose string isolating webhook secrets from other protected payloads.</summary>
    public const string ProtectorPurpose = "HNMO.WebhookSecrets.v1";

    private static IWebhookSecretProtector? _current;

    /// <summary>Gets the currently registered process-wide protector, if configured by the web host.</summary>
    public static IWebhookSecretProtector? Current => System.Threading.Volatile.Read(ref _current);

    /// <summary>Configures or clears the process-wide protector (used by host startup and tests).</summary>
    /// <param name="protector">Protector instance, or <see langword="null"/> to clear.</param>
    public static void Configure(IWebhookSecretProtector? protector)
    {
        System.Threading.Volatile.Write(ref _current, protector);
    }

    /// <summary>Returns whether <paramref name="storedValue"/> carries <see cref="ProtectedPrefix"/>.</summary>
    /// <param name="storedValue">Raw stored string.</param>
    /// <returns><see langword="true"/> if protected.</returns>
    public static bool IsProtected(string? storedValue)
    {
        return !string.IsNullOrEmpty(storedValue) && storedValue.StartsWith(ProtectedPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Protects <paramref name="value"/> using <paramref name="protector"/> (or <see cref="Current"/> when omitted).
    /// When no protector is configured, returns trimmed input unchanged so non-web callers continue to operate.
    /// </summary>
    /// <param name="value">Plaintext or already-protected value.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns>Protected string when a protector is available; otherwise trimmed input.</returns>
    public static string ProtectOrKeep(string? value, IWebhookSecretProtector? protector = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        if (IsProtected(trimmed))
        {
            return trimmed;
        }

        var active = protector ?? Current;
        return active is not null ? active.Protect(trimmed) : trimmed;
    }

    /// <summary>
    /// Attempts to unprotect <paramref name="storedValue"/> using <paramref name="protector"/> (or <see cref="Current"/> when omitted).
    /// Legacy plaintext values succeed directly. Protected (<c>dp:v1:</c>) values fail closed when no protector is available
    /// or when decryption fails (never returning raw ciphertext as a secret).
    /// </summary>
    /// <param name="storedValue">Stored value.</param>
    /// <param name="plaintext">Recovered plaintext when successful; empty on failure.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns><see langword="true"/> when plaintext is safely available; <see langword="false"/> otherwise.</returns>
    public static bool TryUnprotect(string? storedValue, out string plaintext, IWebhookSecretProtector? protector = null)
    {
        if (string.IsNullOrEmpty(storedValue))
        {
            plaintext = string.Empty;
            return true;
        }

        if (!IsProtected(storedValue))
        {
            plaintext = storedValue;
            return true;
        }

        var active = protector ?? Current;
        if (active is null)
        {
            plaintext = string.Empty;
            return false;
        }

        return active.TryUnprotect(storedValue, out plaintext);
    }
}
