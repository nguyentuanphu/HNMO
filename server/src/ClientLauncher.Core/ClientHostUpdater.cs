// <copyright file="ClientHostUpdater.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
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
    /// <param name="manifestUrl">Verified HTTP/HTTPS manifest URL.</param>
    /// <param name="httpClient">Optional HTTP client.</param>
    /// <param name="requireSignature">Whether Ed25519 signature check is enforced.</param>
    /// <param name="publicKeyPem">Optional public key PEM override.</param>
    /// <param name="forceFullHash">Whether to bypass size+mtime cache (Repair mode).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Computed <see cref="ClientUpdatePlan"/>.</returns>
    public static async Task<ClientUpdatePlan> FetchAndPlanAsync(
        string clientRoot,
        string manifestUrl,
        HttpClient? httpClient = null,
        bool requireSignature = true,
        byte[]? publicKeyPem = null,
        bool forceFullHash = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifestUrl))
        {
            throw new ArgumentException("Manifest URL is required.", nameof(manifestUrl));
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var response = await client.GetAsync(manifestUrl, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var (filesBaseUrl, sigUrl, publicKeyUrl) = DeriveBridgeUpdateEndpoints(manifestUrl);

            if (!requireSignature ||
                PakRepairAndUpdater.VerifySignedJson(PakRepairAndUpdater.ClientManifestDomain, bytes, publicKeyPem))
            {
                return await PakRepairAndUpdater.PlanUpdateAsync(
                    clientRoot,
                    bytes,
                    requireSignature,
                    publicKeyPem,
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

            var effectiveKeyPem = publicKeyPem;
            if (effectiveKeyPem is null)
            {
                var embedded = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
                if (embedded is not null &&
                    PakRepairAndUpdater.VerifyDetachedManifestSignature(bytes, detachedSig, embedded))
                {
                    effectiveKeyPem = embedded;
                }
                else if (publicKeyUrl is not null)
                {
                    effectiveKeyPem = await TryFetchSmallBytesAsync(client, publicKeyUrl, cancellationToken).ConfigureAwait(false);
                }
            }

            return await PakRepairAndUpdater.PlanUpdateAsync(
                clientRoot,
                bytes,
                requireSignature: true,
                effectiveKeyPem,
                forceFullHash,
                cancellationToken,
                filesBaseUrl: filesBaseUrl,
                detachedSignatureBytes: detachedSig).ConfigureAwait(false);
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
                await TryRefreshMacOsAdHocSignatureAsync(appBundle, cancellationToken).ConfigureAwait(false);
            }
        }

        return applied;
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

    private static async Task TryRefreshMacOsAdHocSignatureAsync(string appBundlePath, CancellationToken cancellationToken)
    {
        try
        {
            var xattr = new ProcessStartInfo
            {
                FileName = "/usr/bin/xattr",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            xattr.ArgumentList.Add("-cr");
            xattr.ArgumentList.Add(appBundlePath);
            using (var xattrProc = Process.Start(xattr))
            {
                if (xattrProc is not null)
                {
                    await xattrProc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            var codesign = new ProcessStartInfo
            {
                FileName = "/usr/bin/codesign",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            codesign.ArgumentList.Add("--force");
            codesign.ArgumentList.Add("--sign");
            codesign.ArgumentList.Add("-");
            codesign.ArgumentList.Add("--deep");
            codesign.ArgumentList.Add(appBundlePath);
            using var signProc = Process.Start(codesign);
            if (signProc is not null)
            {
                await signProc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
        {
        }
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
