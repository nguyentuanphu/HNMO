// <copyright file="WebhookSecretProtector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Security.Cryptography;
using HNMO.Interfaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Protects webhook URLs and bearer/HMAC secrets at rest using ASP.NET Core Data Protection
/// while accepting legacy unprefixed plaintext values for backward compatibility.
/// </summary>
public sealed class WebhookSecretProtector : IWebhookSecretProtector
{
    private readonly IDataProtector _protector;
    private readonly ILogger<WebhookSecretProtector>? _logger;

    /// <summary>Initializes a new instance of the <see cref="WebhookSecretProtector"/> class.</summary>
    /// <param name="dataProtectionProvider">Persisted Data Protection provider.</param>
    /// <param name="logger">Optional logger for decryption failure warnings (never logs secret values).</param>
    public WebhookSecretProtector(IDataProtectionProvider dataProtectionProvider, ILogger<WebhookSecretProtector>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        this._protector = dataProtectionProvider.CreateProtector(WebhookSecretProtection.ProtectorPurpose);
        this._logger = logger;
    }

    /// <inheritdoc />
    public bool IsProtected(string? storedValue) => WebhookSecretProtection.IsProtected(storedValue);

    /// <inheritdoc />
    public string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        var trimmed = plaintext.Trim();
        if (this.IsProtected(trimmed))
        {
            return trimmed;
        }

        return WebhookSecretProtection.ProtectedPrefix + this._protector.Protect(trimmed);
    }

    /// <inheritdoc />
    public string Unprotect(string? storedValue)
    {
        if (string.IsNullOrEmpty(storedValue))
        {
            return string.Empty;
        }

        if (!this.IsProtected(storedValue))
        {
            return storedValue;
        }

        var payload = storedValue[WebhookSecretProtection.ProtectedPrefix.Length..];
        if (payload.Length == 0)
        {
            throw new CryptographicException("Protected webhook secret payload is empty.");
        }

        return this._protector.Unprotect(payload);
    }

    /// <inheritdoc />
    public bool TryUnprotect(string? storedValue, out string plaintext)
    {
        if (string.IsNullOrEmpty(storedValue))
        {
            plaintext = string.Empty;
            return true;
        }

        if (!this.IsProtected(storedValue))
        {
            plaintext = storedValue;
            return true;
        }

        try
        {
            plaintext = this.Unprotect(storedValue);
            return true;
        }
        catch (CryptographicException ex)
        {
            this._logger?.LogWarning(ex, "A protected webhook secret could not be decrypted (tampered payload or changed key ring).");
            plaintext = string.Empty;
            return false;
        }
        catch (FormatException ex)
        {
            this._logger?.LogWarning(ex, "A protected webhook secret had an invalid format.");
            plaintext = string.Empty;
            return false;
        }
    }
}
