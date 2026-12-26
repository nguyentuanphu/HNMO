// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Integrity;

/// <summary>
/// Fetches and applies signed remote client updates from a host's update manifest endpoint,
/// including macOS <c>xattr -cr</c> and ad-hoc <c>codesign --force --sign - --deep</c> sealing after bundle updates.
/// </summary>
public static class ClientHostUpdater
{
    /// <summary>
    /// Default relative path queried on a server's website when no explicit manifest URL is set.
    /// </summary>
    public const string DefaultManifestPath = "/api/client-update/manifest.json";

    private const int MaxManifestBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan MacResignTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Resolves the writable directory where client updates and downloads are stored.
    /// On macOS, redirects away from paths inside a <c>.app</c> bundle into
    /// the per-user Application Support folder (<c>HNMO-client</c>, subfolder <c>client-data</c>).
    /// </summary>
    /// <param name="clientRoot">Detected client root directory.</param>
    /// <param name="overrideUserDataDir">Optional test override user-data directory.</param>
    /// <param name="forceBundleRedirect">When <c>true</c>, redirects bundle paths even on non-macOS hosts (for tests).</param>
    /// <returns>Writable update target root path.</returns>
    public static string ResolveUpdateTargetRoot(
        string clientRoot,
        string? overrideUserDataDir = null,
        bool forceBundleRedirect = false)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        if ((OperatingSystem.IsMacOS() || forceBundleRedirect) && FindEnclosingAppBundle(fullRoot) is not null)
        {
            return HostProfileLoader.GetUserClientDataDirectory(overrideUserDataDir);
        }

        return fullRoot;
    }

    /// <summary>
    /// Builds the manifest query URL for the current OS and CPU architecture (<c>platform=macos&amp;arch=arm64|x64</c>).
    /// </summary>
    /// <param name="server">Selected server entry.</param>
    /// <returns>Absolute HTTP/HTTPS manifest URL, or <c>null</c> when unavailable.</returns>
    public static string? BuildManifestUrl(SavedServerEntry? server)
    {
        if (server is null)
        {
            return null;
        }

        var baseUrl = !string.IsNullOrWhiteSpace(server.ClientManifestUrl)
            ? ServerCatalog.ResolveWebsiteAssetUrl(server.WebsiteUrl, server.ClientManifestUrl)
            : ServerCatalog.ResolveWebsiteAssetUrl(server.WebsiteUrl, DefaultManifestPath);

        if (baseUrl is null)
        {
            return null;
        }

        var platform = OperatingSystem.IsMacOS()
            ? "macos"
            : OperatingSystem.IsWindows()
                ? "windows"
                : "linux";
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X64 => "x64",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };

        var sep = baseUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return $"{baseUrl}{sep}platform={platform}&arch={arch}";
    }

    /// <summary>
    /// Downloads and verifies the signed client update manifest and returns the incremental plan.
    /// </summary>
    /// <param name="clientRoot">Resolved client root folder.</param>
    /// <param name="manifestUrl">Verified HTTPS manifest URL (or loopback HTTP for non-official local testing).</param>
    /// <param name="httpClient">Optional HTTP client.</param>
    /// <param name="requireSignature">Whether Ed25519 signature check is enforced.</param>
    /// <param name="publicKeyPem">Optional public key PEM override.</param>
    /// <param name="forceFullHash">Whether to bypass size+mtime cache (Repair mode).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="server">Optional server entry carrying pinned <c>clientUpdatePublicKeyPem</c> or identity.</param>
    /// <param name="pinDirectory">Optional writable directory for persisting TOFU Ed25519 key pins.</param>
    /// <returns>Computed <see cref="ClientUpdatePlan"/>.</returns>
    public static async Task<ClientUpdatePlan> FetchAndPlanAsync(
        string clientRoot,
        string manifestUrl,
        HttpClient? httpClient = null,
        bool requireSignature = true,
        byte[]? publicKeyPem = null,
        bool forceFullHash = false,
        CancellationToken cancellationToken = default,
        SavedServerEntry? server = null,
        string? pinDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(manifestUrl))
        {
            throw new ArgumentException("Manifest URL is required.", nameof(manifestUrl));
        }

        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var manifestUri) ||
            !IsTrustedUpdateTransportUri(manifestUri))
        {
            throw new UntrustedUpdateUrlException(
                "Client update manifest URL must use HTTPS (or loopback HTTP for non-official local testing).");
        }

        var isOfficial = IsOfficialUpdateOrigin(manifestUri);
        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var response = await client.GetAsync(manifestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var bytes = await ReadBoundedBytesAsync(response, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
            var (filesBaseUrl, sigUrl, publicKeyUrl) = DeriveBridgeUpdateEndpoints(manifestUrl);

            if (!requireSignature)
            {
                return await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    bytes,
                    requireSignature: false,
                    publicKeyPem,
                    forceFullHash,
                    cancellationToken,
                    filesBaseUrl: filesBaseUrl).ConfigureAwait(false);
            }

            if (publicKeyPem is { Length: > 0 })
            {
                return await VerifyAndPlanWithKeyAsync(
                    clientRoot,
                    client,
                    bytes,
                    publicKeyPem,
                    sigUrl,
                    filesBaseUrl,
                    forceFullHash,
                    cancellationToken).ConfigureAwait(false);
            }

            if (isOfficial)
            {
                return await VerifyAndPlanOfficialAsync(
                    clientRoot,
                    client,
                    bytes,
                    sigUrl,
                    filesBaseUrl,
                    forceFullHash,
                    cancellationToken).ConfigureAwait(false);
            }

            // Precedence before touching network /public-key.pem:
            // embedded official key -> Data/trusted-host-keys/*.pem -> configured server profile -> stored Hosts[originKey].
            foreach (var embeddedKey in GetEmbeddedOfficialKeys())
            {
                if (PakRepairAndUpdater.VerifySignedJson(PakRepairAndUpdater.ClientManifestDomain, bytes, embeddedKey))
                {
                    return await PakRepairAndUpdater.PlanUpdateAsync(
                        clientRoot,
                        bytes,
                        requireSignature: true,
                        embeddedKey,
                        forceFullHash,
                        cancellationToken,
                        filesBaseUrl: filesBaseUrl).ConfigureAwait(false);
                }
            }

            var detachedSig = sigUrl is not null
                ? await TryFetchSmallBytesAsync(client, sigUrl, cancellationToken).ConfigureAwait(false)
                : null;
            if (detachedSig is null || detachedSig.Length == 0)
            {
                throw new InvalidOperationException("Client update manifest signature file is missing or unreadable.");
            }

            var presentedKeyId = ClientUpdateKeyPinStore.TryExtractDetachedKeyId(detachedSig) ?? "unknown";

            foreach (var embeddedKey in GetEmbeddedOfficialKeys())
            {
                if (PakRepairAndUpdater.VerifyDetachedManifestSignature(bytes, detachedSig, embeddedKey))
                {
                    return await PakRepairAndUpdater.PlanUpdateAsync(
                        clientRoot,
                        bytes,
                        requireSignature: true,
                        embeddedKey,
                        forceFullHash,
                        cancellationToken,
                        filesBaseUrl: filesBaseUrl,
                        detachedSignatureBytes: detachedSig).ConfigureAwait(false);
                }
            }

            var originKey = ClientUpdateKeyPinStore.NormalizeOriginKey(manifestUri);
            var dirPins = ClientUpdateKeyPinStore.LoadDistributionKeyPins(clientRoot);
            if (dirPins.Count > 0)
            {
                foreach (var dirPin in dirPins)
                {
                    if (PakRepairAndUpdater.VerifyDetachedManifestSignature(bytes, detachedSig, dirPin.PublicKeyPem))
                    {
                        return await PakRepairAndUpdater.PlanUpdateAsync(
                            clientRoot,
                            bytes,
                            requireSignature: true,
                            dirPin.PublicKeyPem,
                            forceFullHash,
                            cancellationToken,
                            filesBaseUrl: filesBaseUrl,
                            detachedSignatureBytes: detachedSig).ConfigureAwait(false);
                    }
                }

                var expectedIds = string.Join(", ", dirPins.Select(p => p.KeyId));
                throw new InvalidOperationException(
                    $"Client update manifest failed distribution key verification in '{ClientUpdateKeyPinStore.GetDistributionKeysDirectory(clientRoot)}' for '{originKey}'. Expected keyId(s) [{expectedIds}], presented '{presentedKeyId}'.");
            }

            var storedPin = ClientUpdateKeyPinStore.LoadPinnedHostKey(manifestUri, pinDirectory);

            if (!string.IsNullOrWhiteSpace(server?.ClientUpdatePublicKeyPem))
            {
                var configuredPem = Encoding.UTF8.GetBytes(server.ClientUpdatePublicKeyPem);
                if (!ClientUpdateKeyPinStore.TryValidatePublicKeyPem(configuredPem, out _, out var configuredKeyId))
                {
                    throw new InvalidOperationException("Configured server clientUpdatePublicKeyPem is not a valid Ed25519 SPKI public key.");
                }

                if (storedPin is { } existingPin && !ClientUpdateKeyPinStore.PublicKeysEqual(existingPin.PublicKeyPem, configuredPem))
                {
                    throw new InvalidOperationException(
                        $"Configured public keyId '{configuredKeyId}' for '{originKey}' conflicts with pinned keyId '{existingPin.KeyId}' in '{existingPin.FilePath}'.");
                }

                if (!PakRepairAndUpdater.VerifyDetachedManifestSignature(bytes, detachedSig, configuredPem))
                {
                    throw new InvalidOperationException(
                        $"Client update manifest signature mismatch for pinned server key '{originKey}'. Expected keyId '{configuredKeyId}', presented '{presentedKeyId}'.");
                }

                var configuredPlan = await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    bytes,
                    requireSignature: true,
                    configuredPem,
                    forceFullHash,
                    cancellationToken,
                    filesBaseUrl: filesBaseUrl,
                    detachedSignatureBytes: detachedSig).ConfigureAwait(false);

                ClientUpdateKeyPinStore.SavePinIfAbsent(manifestUri, configuredPem, source: "server-profile", pinDirectory: pinDirectory);
                return configuredPlan;
            }

            if (storedPin is { } hostPin)
            {
                if (!PakRepairAndUpdater.VerifyDetachedManifestSignature(bytes, detachedSig, hostPin.PublicKeyPem))
                {
                    throw new InvalidOperationException(
                        $"Pinned Ed25519 key mismatch for '{originKey}' (store: '{hostPin.FilePath}'). Expected keyId '{hostPin.KeyId}', presented '{presentedKeyId}'. Refusing auto-rotation.");
                }

                var pinnedPlan = await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    bytes,
                    requireSignature: true,
                    hostPin.PublicKeyPem,
                    forceFullHash,
                    cancellationToken,
                    filesBaseUrl: filesBaseUrl,
                    detachedSignatureBytes: detachedSig).ConfigureAwait(false);

                ClientUpdateKeyPinStore.TouchLastVerifiedUtc(manifestUri, pinDirectory);
                return pinnedPlan;
            }

            // First visit only: fetch /api/client-update/public-key.pem over HTTPS or loopback (<= 64 KiB),
            // validate SPKI keyId, verify manifest + .sig FIRST, then persist Hosts[originKey].
            if (publicKeyUrl is null ||
                !Uri.TryCreate(publicKeyUrl, UriKind.Absolute, out var publicKeyUri) ||
                !IsTrustedUpdateTransportUri(publicKeyUri))
            {
                throw new UntrustedUpdateUrlException(
                    $"Refusing first-visit public-key.pem fetch over untrusted transport: {publicKeyUrl ?? "(missing)"}");
            }

            var fetchedKeyPem = await TryFetchSmallBytesAsync(client, publicKeyUrl, cancellationToken).ConfigureAwait(false);
            if (!ClientUpdateKeyPinStore.TryValidatePublicKeyPem(fetchedKeyPem, out _, out _))
            {
                throw new InvalidOperationException("Client update public key is missing or not a valid Ed25519 SPKI PEM key (max 64 KiB).");
            }

            var plan = await PakRepairAndUpdater.PlanUpdateAsync(
                clientRoot,
                bytes,
                requireSignature: true,
                fetchedKeyPem,
                forceFullHash,
                cancellationToken,
                filesBaseUrl: filesBaseUrl,
                detachedSignatureBytes: detachedSig).ConfigureAwait(false);

            ClientUpdateKeyPinStore.SavePinIfAbsent(manifestUri, fetchedKeyPem!, source: "tofu", pinDirectory: pinDirectory);
            return plan;
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    /// <summary>
    /// Applies a verified <see cref="ClientUpdatePlan"/> and re-seals an enclosing macOS <c>.app</c> bundle
    /// when running inside macOS so Gatekeeper ad-hoc signatures stay consistent.
    /// </summary>
    /// <param name="clientRoot">Resolved client root directory.</param>
    /// <param name="plan">Update plan to execute.</param>
    /// <param name="httpClient">HTTP client used for downloading payloads.</param>
    /// <param name="progress">Optional progress callback (<c>0..1</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if update and optional bundle re-signing succeeded.</returns>
    public static async Task<bool> ApplyAndResealAsync(
        string clientRoot,
        ClientUpdatePlan plan,
        HttpClient httpClient,
        Action<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var applied = await PakRepairAndUpdater.ExecuteUpdateAsync(clientRoot, plan, httpClient, progress, cancellationToken)
            .ConfigureAwait(false);

        if (applied && OperatingSystem.IsMacOS())
        {
            var appBundle = FindEnclosingAppBundle(clientRoot);
            if (!string.IsNullOrWhiteSpace(appBundle))
            {
                var (ok, error) = await RefreshMacOsAdHocSignatureAsync(appBundle, cancellationToken).ConfigureAwait(false);
                if (!ok)
                {
                    throw new InvalidOperationException(error ?? "Failed to refresh macOS app bundle signature after update.");
                }
            }
        }

        return applied;
    }

    /// <summary>
    /// Refreshes macOS extended attributes and ad-hoc signature on <paramref name="appBundlePath"/>,
    /// returning structured failure information instead of ignoring non-zero exit codes.
    /// </summary>
    /// <param name="appBundlePath">Path to the <c>.app</c> bundle directory.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="xattrPath">Optional <c>xattr</c> executable override (for tests).</param>
    /// <param name="codesignPath">Optional <c>codesign</c> executable override (for tests).</param>
    /// <returns><c>(Ok, Error)</c> indicating whether both commands completed with exit code <c>0</c>.</returns>
    public static async Task<(bool Ok, string? Error)> RefreshMacOsAdHocSignatureAsync(
        string appBundlePath,
        CancellationToken cancellationToken = default,
        string xattrPath = "/usr/bin/xattr",
        string codesignPath = "/usr/bin/codesign")
    {
        try
        {
            var xattr = new ProcessStartInfo
            {
                FileName = xattrPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            xattr.ArgumentList.Add("-cr");
            xattr.ArgumentList.Add(appBundlePath);
            var xattrResult = await MacOsCredentialStore.RunHelperProcessAsync(xattr, standardInput: null, MacResignTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (xattrResult.TimedOut || xattrResult.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(xattrResult.StandardError)
                    ? (xattrResult.TimedOut ? "timed out" : $"exit code {xattrResult.ExitCode}")
                    : xattrResult.StandardError.Trim();
                return (false, $"xattr failed while refreshing macOS bundle: {detail}");
            }

            var codesign = new ProcessStartInfo
            {
                FileName = codesignPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            codesign.ArgumentList.Add("--force");
            codesign.ArgumentList.Add("--sign");
            codesign.ArgumentList.Add("-");
            codesign.ArgumentList.Add("--deep");
            codesign.ArgumentList.Add(appBundlePath);
            var signResult = await MacOsCredentialStore.RunHelperProcessAsync(codesign, standardInput: null, MacResignTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (signResult.TimedOut || signResult.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(signResult.StandardError)
                    ? (signResult.TimedOut ? "timed out" : $"exit code {signResult.ExitCode}")
                    : signResult.StandardError.Trim();
                return (false, $"codesign failed while refreshing macOS bundle: {detail}");
            }

            return (true, null);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (false, $"Failed to refresh macOS bundle signature: {exception.Message}");
        }
    }

    /// <summary>
    /// Walks up from <paramref name="clientRoot"/> to locate an enclosing <c>*.app</c> bundle, if any.
    /// </summary>
    /// <param name="clientRoot">Client folder (e.g. <c>HNMO.app/Contents/Resources</c>).</param>
    /// <returns>Path to the <c>.app</c> bundle directory, or <c>null</c>.</returns>
    public static string? FindEnclosingAppBundle(string clientRoot)
    {
        var current = new DirectoryInfo(Path.GetFullPath(clientRoot));
        while (current is not null)
        {
            if (current.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Determines whether <paramref name="uri"/> targets an official HNMO distribution or Hub origin
    /// whose client manifests must only verify against embedded official Ed25519 keys.
    /// </summary>
    /// <param name="uri">Absolute URI to inspect.</param>
    /// <returns><see langword="true"/> when targeting an official HNMO origin.</returns>
    public static bool IsOfficialUpdateOrigin(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        var host = uri.IdnHost;
        return host.Equals("hnmo.au", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".hnmo.au", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("hnmobug.netlify.app", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith("--hnmobug.netlify.app", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".hnmobug.netlify.app", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("hnmo.netlify.app", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith("--hnmo.netlify.app", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".hnmo.netlify.app", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Determines whether <paramref name="uri"/> satisfies update transport security
    /// (<c>https://</c>, or <c>http://</c> strictly on non-official loopback hosts).
    /// </summary>
    /// <param name="uri">Absolute URI to validate.</param>
    /// <returns><see langword="true"/> if transport requirements pass.</returns>
    public static bool IsTrustedUpdateTransportUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
               uri.IsLoopback &&
               !IsOfficialUpdateOrigin(uri);
    }

    private static byte[][] GetEmbeddedOfficialKeys()
    {
        var keys = new List<byte[]>(2);
        if (IntegrityVerifier.LoadEmbeddedPublicKeyPem() is { Length: > 0 } primary)
        {
            keys.Add(primary);
        }

        if (IntegrityVerifier.LoadEmbeddedReleaseKeyPem() is { Length: > 0 } release)
        {
            keys.Add(release);
        }

        return keys.ToArray();
    }

    private static async Task<ClientUpdatePlan> VerifyAndPlanWithKeyAsync(
        string clientRoot,
        HttpClient client,
        byte[] manifestBytes,
        byte[] verifiedKeyPem,
        string? sigUrl,
        string? filesBaseUrl,
        bool forceFullHash,
        CancellationToken cancellationToken)
    {
        if (PakRepairAndUpdater.VerifySignedJson(PakRepairAndUpdater.ClientManifestDomain, manifestBytes, verifiedKeyPem))
        {
            return await PakRepairAndUpdater.PlanUpdateAsync(
                clientRoot,
                manifestBytes,
                requireSignature: true,
                verifiedKeyPem,
                forceFullHash,
                cancellationToken,
                filesBaseUrl: filesBaseUrl).ConfigureAwait(false);
        }

        var detachedSig = sigUrl is not null
            ? await TryFetchSmallBytesAsync(client, sigUrl, cancellationToken).ConfigureAwait(false)
            : null;
        if (detachedSig is null || detachedSig.Length == 0)
        {
            throw new InvalidOperationException("Client update manifest signature file is missing or unreadable.");
        }

        return await PakRepairAndUpdater.PlanUpdateAsync(
            clientRoot,
            manifestBytes,
            requireSignature: true,
            verifiedKeyPem,
            forceFullHash,
            cancellationToken,
            filesBaseUrl: filesBaseUrl,
            detachedSignatureBytes: detachedSig).ConfigureAwait(false);
    }

    private static async Task<ClientUpdatePlan> VerifyAndPlanOfficialAsync(
        string clientRoot,
        HttpClient client,
        byte[] manifestBytes,
        string? sigUrl,
        string? filesBaseUrl,
        bool forceFullHash,
        CancellationToken cancellationToken)
    {
        var officialKeys = GetEmbeddedOfficialKeys();
        if (officialKeys.Length == 0)
        {
            throw new InvalidOperationException("Official HNMO embedded Ed25519 public key is unavailable.");
        }

        foreach (var officialKey in officialKeys)
        {
            if (PakRepairAndUpdater.VerifySignedJson(PakRepairAndUpdater.ClientManifestDomain, manifestBytes, officialKey))
            {
                return await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    manifestBytes,
                    requireSignature: true,
                    officialKey,
                    forceFullHash,
                    cancellationToken,
                    filesBaseUrl: filesBaseUrl).ConfigureAwait(false);
            }
        }

        var detachedSig = sigUrl is not null
            ? await TryFetchSmallBytesAsync(client, sigUrl, cancellationToken).ConfigureAwait(false)
            : null;
        if (detachedSig is null || detachedSig.Length == 0)
        {
            throw new InvalidOperationException("Client update manifest signature file is missing or unreadable.");
        }

        foreach (var officialKey in officialKeys)
        {
            if (PakRepairAndUpdater.VerifyDetachedManifestSignature(manifestBytes, detachedSig, officialKey))
            {
                return await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    manifestBytes,
                    requireSignature: true,
                    officialKey,
                    forceFullHash,
                    cancellationToken,
                    filesBaseUrl: filesBaseUrl,
                    detachedSignatureBytes: detachedSig).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("Official HNMO client update manifest failed embedded Ed25519 signature verification.");
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } cl && cl > maxBytes)
        {
            throw new InvalidDataException($"Update manifest exceeds maximum allowed size ({maxBytes} bytes).");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new InvalidDataException($"Update manifest exceeds maximum allowed size ({maxBytes} bytes).");
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return ms.ToArray();
    }

    private static (string? FilesBaseUrl, string? SigUrl, string? PublicKeyUrl) DeriveBridgeUpdateEndpoints(string manifestUrl)
    {
        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, null, null);
        }

        var authority = uri.GetLeftPart(UriPartial.Authority);
        var path = uri.AbsolutePath;
        if (!path.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null, null);
        }

        var dirPath = path[..^"manifest.json".Length];
        var filesBaseUrl = authority + dirPath + "files/";
        var sigUrl = authority + path + ".sig";

        string? publicKeyUrl = null;
        var genIdx = dirPath.IndexOf("/generations/", StringComparison.OrdinalIgnoreCase);
        if (genIdx >= 0)
        {
            publicKeyUrl = authority + dirPath[..(genIdx + 1)] + "public-key.pem";
        }
        else if (path.Contains("/api/client-update/", StringComparison.OrdinalIgnoreCase))
        {
            publicKeyUrl = authority + dirPath + "public-key.pem";
        }

        return (filesBaseUrl, sigUrl, publicKeyUrl);
    }

    private static async Task<byte[]?> TryFetchSmallBytesAsync(
        HttpClient client,
        string url,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is > 65536)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return bytes.Length is > 0 and <= 65536 ? bytes : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
