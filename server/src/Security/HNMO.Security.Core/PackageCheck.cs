// <copyright file="PackageCheck.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.IO;
using System.Threading;

/// <summary>Checks the program files of a folder against the signed list which came with them.</summary>
public static class PackageCheck
{
    /// <summary>Checks a folder with the key built into this library.</summary>
    /// <param name="listFolder">The folder of the list and its signature.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <returns>The result; <see cref="SecurityIntegrityStatus.Unsigned"/> when there is no list.</returns>
    public static SecurityIntegrityStatus Check(string listFolder, string contentRoot) => Check(listFolder, contentRoot, SecurityKeys.Package);

    /// <summary>Checks a folder.</summary>
    /// <param name="listFolder">The folder of the list and its signature.</param>
    /// <param name="contentRoot">The folder the paths in the list start from.</param>
    /// <param name="publicKeyPem">The key the list is signed with.</param>
    /// <returns>The result.</returns>
    internal static SecurityIntegrityStatus Check(string listFolder, string contentRoot, byte[] publicKeyPem)
    {
        var list = ReadOrNull(Path.Combine(listFolder, SecurityManifestVerifier.ManifestFileName));
        if (list is not { Length: > 0 })
        {
            return SecurityIntegrityStatus.Unsigned;
        }

        // A list without its signature counts as unsigned, as at the start of the server; one with a damaged signature doesn't.
        var signatureText = ReadOrNull(Path.Combine(listFolder, SecurityManifestVerifier.SignatureFileName));
        if (signatureText is null)
        {
            return SecurityIntegrityStatus.Unsigned;
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(Encoding.UTF8.GetString(signatureText).Trim('\uFEFF', ' ', '\r', '\n', '\t'));
        }
        catch (FormatException)
        {
            return SecurityIntegrityStatus.SignatureInvalid;
        }

        if (signature.Length == 0)
        {
            return SecurityIntegrityStatus.SignatureInvalid;
        }

        return SecurityManifestVerifier.Verify(list, signature, publicKeyPem, path => ReadOrNull(Path.Combine(contentRoot, path))).Status;
    }

    private static byte[]? ReadOrNull(string path)
    {
        // A virus scanner or a backup may hold a file for a moment: that is no change.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return bytes;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 4)
                {
                    throw;
                }

                Thread.Sleep(100);
            }
        }
    }
}
