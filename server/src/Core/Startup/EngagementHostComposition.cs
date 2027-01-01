// <copyright file="EngagementHostComposition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Engagement;
using Microsoft.Extensions.Logging;

/// <summary>Composes optional host settings, fail-closed signed policy verification, and session identity lookup for <see cref="EngagementPlugIn"/>.</summary>
public static class EngagementHostComposition
{
    /// <summary>Environment variable specifying an optional engagement host settings JSON file.</summary>
    public const string SettingsPathVariable = "HNMO_ENGAGEMENT_SETTINGS_PATH";

    /// <summary>Environment variable specifying an optional UTF-8 JSON signed engagement policy payload file.</summary>
    public const string PolicyPathVariable = "HNMO_ENGAGEMENT_POLICY_PATH";

    /// <summary>Environment variable specifying an optional detached raw signature file for the policy (defaults to <c>&lt;policyPath&gt;.sig</c>).</summary>
    public const string PolicySignaturePathVariable = "HNMO_ENGAGEMENT_POLICY_SIGNATURE_PATH";

    /// <summary>Environment variable specifying the PEM-encoded public key (ECDSA or RSA SPKI) verifying the engagement policy.</summary>
    public const string PolicyPublicKeyPathVariable = "HNMO_ENGAGEMENT_POLICY_PUBLIC_KEY_PATH";

    /// <summary>Environment variable specifying the expected host identifier bound inside the engagement policy.</summary>
    public const string PolicyHostIdVariable = "HNMO_ENGAGEMENT_HOST_ID";

    /// <summary>Wires <see cref="EngagementPlugIn.SessionIdentityProvider"/>, fail-closed <see cref="EngagementPlugIn.PolicyVerifier"/>, and optional settings JSON.</summary>
    /// <param name="engagement">The engagement plug-in instance.</param>
    /// <param name="logger">Logger receiving non-secret warnings when optional files are configured but invalid.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable reader (defaults to <see cref="Environment.GetEnvironmentVariable(string)"/>).</param>
    public static void Configure(
        EngagementPlugIn engagement,
        ILogger logger,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(engagement);
        ArgumentNullException.ThrowIfNull(logger);
        var readVar = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        engagement.SessionIdentityProvider = ResolveSessionIdentity;
        engagement.PolicyVerifier = LoadPolicyVerifier(logger, readVar);

        var settingsPath = readVar(SettingsPathVariable);
        if (!string.IsNullOrWhiteSpace(settingsPath))
        {
            try
            {
                var json = File.Exists(settingsPath)
                    ? File.ReadAllText(settingsPath)
                    : null;
                engagement.TryApplySettingsJson(json, logger);
            }
#pragma warning disable CA1031 // Optional startup engagement JSON must fall back cleanly to disabled defaults.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogWarning(ex, "Could not load engagement settings JSON from '{Path}'; falling back to disabled defaults.", settingsPath);
                engagement.TryApplySettingsJson(null, logger);
            }
        }
    }

    /// <summary>Extracts IP address and client machine ID from <paramref name="player"/> when exposed via <see cref="IHasIpAddress"/> or <see cref="IHasClientMachineId"/>.</summary>
    /// <param name="player">The player, or <c>null</c>.</param>
    /// <returns>The trimmed <c>(Address, MachineId)</c> pair, with <c>null</c> entries when absent.</returns>
    public static (string? Address, string? MachineId) ResolveSessionIdentity(Player? player)
    {
        if (player is null)
        {
            return (null, null);
        }

        var address = (player as IHasIpAddress)?.IpAddress;
        var machineId = (player as IHasClientMachineId)?.ClientMachineId;
        return (
            string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
            string.IsNullOrWhiteSpace(machineId) ? null : machineId.Trim());
    }

    /// <summary>Loads an optional detached-signed policy verifier from environment variables, failing closed to <see cref="DisabledEngagementPolicyVerifier.Instance"/>.</summary>
    /// <param name="logger">Logger receiving non-secret warnings when configured values are incomplete or invalid.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable reader.</param>
    /// <returns>A verified <see cref="SignedEngagementPolicyVerifier"/> or <see cref="DisabledEngagementPolicyVerifier.Instance"/>.</returns>
    public static IEngagementPolicyVerifier LoadPolicyVerifier(
        ILogger logger,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var readVar = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;

        var policyPath = readVar(PolicyPathVariable)?.Trim();
        var publicKeyPath = readVar(PolicyPublicKeyPathVariable)?.Trim();
        if (string.IsNullOrEmpty(policyPath) && string.IsNullOrEmpty(publicKeyPath))
        {
            return DisabledEngagementPolicyVerifier.Instance;
        }

        if (string.IsNullOrEmpty(policyPath) || string.IsNullOrEmpty(publicKeyPath))
        {
            logger.LogWarning(
                "Engagement policy configuration is incomplete (both {PolicyVar} and {KeyVar} are required); keeping feature disabled.",
                PolicyPathVariable,
                PolicyPublicKeyPathVariable);
            return DisabledEngagementPolicyVerifier.Instance;
        }

        var expectedHostId = readVar(PolicyHostIdVariable)?.Trim();
        if (string.IsNullOrEmpty(expectedHostId))
        {
            logger.LogWarning(
                "Engagement policy host binding ({HostVar}) is unset; keeping feature disabled.",
                PolicyHostIdVariable);
            return DisabledEngagementPolicyVerifier.Instance;
        }

        var signaturePath = readVar(PolicySignaturePathVariable)?.Trim();
        if (string.IsNullOrEmpty(signaturePath))
        {
            signaturePath = policyPath + ".sig";
        }

        try
        {
            if (!File.Exists(policyPath) || !File.Exists(signaturePath) || !File.Exists(publicKeyPath))
            {
                logger.LogWarning("Engagement policy, signature, or public key file is missing; keeping feature disabled.");
                return DisabledEngagementPolicyVerifier.Instance;
            }

            var payloadBytes = File.ReadAllBytes(policyPath);
            var signatureBytes = File.ReadAllBytes(signaturePath);
            var publicKeyPem = File.ReadAllText(publicKeyPath);

            if (payloadBytes.Length == 0 || signatureBytes.Length == 0 || string.IsNullOrWhiteSpace(publicKeyPem))
            {
                logger.LogWarning("Engagement policy, signature, or public key file is empty; keeping feature disabled.");
                return DisabledEngagementPolicyVerifier.Instance;
            }

            var verifier = TryCreateSignatureVerifier(publicKeyPem);
            if (verifier is null)
            {
                logger.LogWarning("Engagement policy public key is invalid or unsupported (expected PEM ECDSA or RSA public key); keeping feature disabled.");
                return DisabledEngagementPolicyVerifier.Instance;
            }

            if (!verifier(payloadBytes, signatureBytes))
            {
                logger.LogWarning("Engagement policy signature verification failed; keeping feature disabled.");
                return DisabledEngagementPolicyVerifier.Instance;
            }

            return new SignedEngagementPolicyVerifier(verifier, payloadBytes, signatureBytes, expectedHostId);
        }
#pragma warning disable CA1031 // Optional signed policy loading must fail closed without interrupting startup.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Could not load engagement policy from configured paths; keeping feature disabled.");
            return DisabledEngagementPolicyVerifier.Instance;
        }
    }

    private static Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, bool>? TryCreateSignatureVerifier(string publicKeyPem)
    {
        if (TryExportEcdsaSpki(publicKeyPem, out var ecdsaSpki))
        {
            return (data, sig) =>
            {
                using var key = ECDsa.Create();
                key.ImportSubjectPublicKeyInfo(ecdsaSpki, out _);
                return key.VerifyData(data.Span, sig.Span, HashAlgorithmName.SHA256);
            };
        }

        if (TryExportRsaSpki(publicKeyPem, out var rsaSpki))
        {
            return (data, sig) =>
            {
                using var key = RSA.Create();
                key.ImportSubjectPublicKeyInfo(rsaSpki, out _);
                return key.VerifyData(data.Span, sig.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            };
        }

        return null;
    }

    private static bool TryExportEcdsaSpki(string pem, out byte[] spki)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            spki = key.ExportSubjectPublicKeyInfo();
            return true;
        }
        catch (ArgumentException)
        {
            spki = [];
            return false;
        }
        catch (CryptographicException)
        {
            spki = [];
            return false;
        }
    }

    private static bool TryExportRsaSpki(string pem, out byte[] spki)
    {
        try
        {
            using var key = RSA.Create();
            key.ImportFromPem(pem);
            spki = key.ExportSubjectPublicKeyInfo();
            return true;
        }
        catch (ArgumentException)
        {
            spki = [];
            return false;
        }
        catch (CryptographicException)
        {
            spki = [];
            return false;
        }
    }
}
