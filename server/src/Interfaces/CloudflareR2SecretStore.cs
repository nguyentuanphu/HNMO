// <copyright file="CloudflareR2SecretStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// Persists the Host's Cloudflare R2 Secret Access Key encrypted at rest outside <c>hnmo-settings.json</c>
/// (never included in settings backups) using the shared OS-protected store (<see cref="CloudflaredTokenStore"/>:
/// Windows DPAPI + owner-only ACL, Unix AES-256-GCM + <c>0600</c> atomic write + symlink refusal).
/// Exposes only a write-only public API (<see cref="HasSecret"/>, <see cref="SaveSecret"/>, <see cref="ClearSecret"/>).
/// </summary>
public static class CloudflareR2SecretStore
{
    private const string StoreFolder = "cloudflare-r2-secrets";
    private const string Domain = "HNMO-CLOUDFLARE-R2-SECRET-V1";

    /// <summary>Returns whether a valid encrypted Cloudflare R2 secret access key is saved for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> when a saved secret decrypts cleanly.</returns>
    public static bool HasSecret(string? saveDirectory)
        => TryReadSecret(saveDirectory, out var secret) && !string.IsNullOrWhiteSpace(secret);

    /// <summary>Encrypts and atomically saves the R2 secret access key for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="secretAccessKey">Secret access key to persist encrypted at rest.</param>
    /// <returns><see langword="true"/> when saved cleanly; otherwise <see langword="false"/>.</returns>
    public static bool SaveSecret(string? saveDirectory, string? secretAccessKey)
        => CloudflaredTokenStore.SaveScopedSecret(StoreFolder, Domain, saveDirectory, secretAccessKey);

    /// <summary>Deletes any saved Cloudflare R2 secret access key for <paramref name="saveDirectory"/>.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <returns><see langword="true"/> if cleared or absent; otherwise <see langword="false"/>.</returns>
    public static bool ClearSecret(string? saveDirectory)
        => CloudflaredTokenStore.ClearScopedSecret(StoreFolder, saveDirectory);

    /// <summary>
    /// Reads and decrypts the saved Cloudflare R2 secret access key strictly inside the bridge for S3 SigV4 signing.
    /// </summary>
    /// <param name="saveDirectory">Host <c>save</c> directory path.</param>
    /// <param name="secretAccessKey">Decrypted secret access key when present; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when a valid secret was read; otherwise <see langword="false"/>.</returns>
    internal static bool TryReadSecret(string? saveDirectory, out string? secretAccessKey)
        => CloudflaredTokenStore.TryReadScopedSecret(StoreFolder, Domain, saveDirectory, out secretAccessKey);
}
