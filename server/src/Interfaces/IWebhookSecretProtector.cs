// <copyright file="IWebhookSecretProtector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;

/// <summary>
/// Protects webhook URLs and webhook bearer/HMAC secrets at rest using domain-separated contexts
/// while preserving backward-compatible reads of legacy plaintext values.
/// </summary>
public interface IWebhookSecretProtector
{
    /// <summary>Returns whether <paramref name="storedValue"/> carries the protected envelope prefix.</summary>
    /// <param name="storedValue">Raw stored string.</param>
    /// <returns><see langword="true"/> if protected at rest.</returns>
    bool IsProtected(string? storedValue);

    /// <summary>
    /// Protects a plaintext secret for persistence under <paramref name="context"/>.
    /// Always encrypts non-whitespace input, even if it starts with <see cref="WebhookSecretProtection.ProtectedPrefix"/>.
    /// </summary>
    /// <param name="plaintext">New plaintext secret value (empty stays empty).</param>
    /// <param name="context">Domain-separation sub-purpose binding this ciphertext to its owning field or contract.</param>
    /// <returns>Protected string for storage.</returns>
    string Protect(string? plaintext, string context);

    /// <summary>Unprotects a stored value under <paramref name="context"/>; legacy unprefixed plaintext values are returned as-is.</summary>
    /// <param name="storedValue">Stored secret value.</param>
    /// <param name="context">Expected domain-separation sub-purpose.</param>
    /// <returns>Plaintext secret.</returns>
    /// <exception cref="System.Security.Cryptography.CryptographicException">A protected value was tampered with, bound to another context, or cannot be decrypted.</exception>
    string Unprotect(string? storedValue, string context);

    /// <summary>Attempts to unprotect a stored value under <paramref name="context"/>; returns <see langword="false"/> if tampered, wrong-context, or undecryptable.</summary>
    /// <param name="storedValue">Stored secret value.</param>
    /// <param name="context">Expected domain-separation sub-purpose.</param>
    /// <param name="plaintext">Recovered plaintext when successful; empty otherwise.</param>
    /// <returns><see langword="true"/> on success or legacy plaintext; <see langword="false"/> when decryption failed.</returns>
    bool TryUnprotect(string? storedValue, string context, out string plaintext);
}

/// <summary>
/// Shared constants, domain sub-purposes, and fail-closed helpers for webhook secret protection across assemblies
/// that do not directly reference ASP.NET Core Data Protection.
/// </summary>
public static class WebhookSecretProtection
{
    /// <summary>Prefix identifying DataProtection-encrypted webhook secrets at rest.</summary>
    public const string ProtectedPrefix = "dp:v1:";

    /// <summary>Root Data Protection purpose string isolating webhook secrets from other protected payloads.</summary>
    public const string ProtectorPurpose = "HNMO.WebhookSecrets.v1";

    /// <summary>Sub-purpose for Discord channel webhook URLs.</summary>
    public const string DiscordWebhookContext = "discord:webhook";

    /// <summary>Sub-purpose for Discord bot tokens.</summary>
    public const string DiscordBotTokenContext = "discord:bot-token";

    /// <summary>Sub-purpose for Bank Top-Up Casso webhook bearer tokens.</summary>
    public const string BankTopUpCassoContext = "banktopup:casso";

    /// <summary>Sub-purpose for Bank Top-Up SePay API keys.</summary>
    public const string BankTopUpSepayContext = "banktopup:sepay";

    /// <summary>Sub-purpose for Event Alerts Discord webhook URLs.</summary>
    public const string EventAlertsWebhookContext = "eventalerts:webhook";

    /// <summary>Sub-purpose for Bug Reports developer Discord webhook URLs.</summary>
    public const string BugReportsWebhookContext = "bugreports:webhook";

    private static IWebhookSecretProtector? _current;

    /// <summary>Gets the currently registered process-wide protector, if configured by the web host.</summary>
    public static IWebhookSecretProtector? Current => System.Threading.Volatile.Read(ref _current);

    /// <summary>Builds the domain-separation sub-purpose for a Direct P2P VND escrow contract webhook secret.</summary>
    /// <param name="contractId">Escrow contract identifier.</param>
    /// <returns>Normalized escrow sub-purpose string.</returns>
    public static string EscrowContractContext(string contractId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractId);
        return $"escrow:{contractId.Trim().ToLowerInvariant()}";
    }

    /// <summary>Configures or clears the process-wide protector (used eagerly at host startup and by tests).</summary>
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
    /// Encrypts untrusted or newly entered <paramref name="value"/> under <paramref name="context"/>.
    /// Never skips encryption for values starting with <see cref="ProtectedPrefix"/> and fails closed
    /// when no protector is configured.
    /// </summary>
    /// <param name="value">Plaintext secret value.</param>
    /// <param name="context">Domain-separation sub-purpose.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns>Protected string, or empty string when input is empty or whitespace.</returns>
    /// <exception cref="InvalidOperationException">No protector is configured to encrypt a non-empty secret.</exception>
    public static string Protect(string? value, string context, IWebhookSecretProtector? protector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var active = protector ?? Current
            ?? throw new InvalidOperationException("No webhook secret protector is configured; refusing to store secret in plaintext.");
        return active.Protect(value.Trim(), context);
    }

    /// <summary>
    /// Protects a newly submitted secret (always encrypting even if prefixed with <see cref="ProtectedPrefix"/>),
    /// or preserves <paramref name="existingStoredValue"/> verbatim when <paramref name="newValue"/> is blank.
    /// </summary>
    /// <param name="newValue">Newly entered secret input (write-only field).</param>
    /// <param name="existingStoredValue">Currently persisted value to retain if no new input was supplied.</param>
    /// <param name="context">Domain-separation sub-purpose.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns>Protected new value, or retained stored value.</returns>
    public static string ProtectNewOrKeepStored(string? newValue, string? existingStoredValue, string context, IWebhookSecretProtector? protector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        if (!string.IsNullOrWhiteSpace(newValue))
        {
            return Protect(newValue, context, protector);
        }

        return existingStoredValue ?? string.Empty;
    }

    /// <summary>
    /// Keeps an already-protected stored value unchanged (even if undecryptable under the current key ring,
    /// so unrelated saves never silently wipe it), and encrypts legacy plaintext values under <paramref name="context"/>.
    /// Fails closed when no protector is configured for a non-empty legacy plaintext value.
    /// </summary>
    /// <param name="storedValue">Value read directly from persistent storage (never untrusted external input).</param>
    /// <param name="context">Domain-separation sub-purpose.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns>Protected value ready to persist.</returns>
    public static string ProtectIfLegacyOrKeepStored(string? storedValue, string context, IWebhookSecretProtector? protector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        if (string.IsNullOrWhiteSpace(storedValue))
        {
            return string.Empty;
        }

        var trimmed = storedValue.Trim();
        if (IsProtected(trimmed))
        {
            return trimmed;
        }

        return Protect(trimmed, context, protector);
    }

    /// <summary>
    /// Attempts to unprotect <paramref name="storedValue"/> under <paramref name="context"/> using <paramref name="protector"/>
    /// (or <see cref="Current"/> when omitted). Legacy plaintext values succeed directly. Protected (<c>dp:v1:</c>) values
    /// fail closed when no protector is available, when context mismatches, or when decryption fails.
    /// </summary>
    /// <param name="storedValue">Stored value.</param>
    /// <param name="context">Expected domain-separation sub-purpose.</param>
    /// <param name="plaintext">Recovered plaintext when successful; empty on failure.</param>
    /// <param name="protector">Optional explicit protector override.</param>
    /// <returns><see langword="true"/> when plaintext is safely available; <see langword="false"/> otherwise.</returns>
    public static bool TryUnprotect(string? storedValue, string context, out string plaintext, IWebhookSecretProtector? protector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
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

        return active.TryUnprotect(storedValue, context, out plaintext);
    }
}
