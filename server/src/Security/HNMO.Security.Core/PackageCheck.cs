// <copyright file="PackageCheck.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.IO;
using System.Security.Cryptography;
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

        var unreadable = new List<string>();
        var status = SecurityManifestVerifier.VerifyHashes(list, signature, publicKeyPem, path => HashOrNull(Path.Combine(contentRoot, path)), unreadableFiles: unreadable).Status;
        return status == SecurityIntegrityStatus.Ok && unreadable.Count > 0
            ? throw new IOException("A program file is held by another program.")
            : status;
    }

    /// <summary>Works out the SHA-256 of a file piece by piece: the program files are too large to hold in memory.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The hash; <c>null</c> when there is no such file.</returns>
    /// <exception cref="IOException">Another program holds the file.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static byte[]? HashOrNull(string path) => OpenAnd(path, static stream => SHA256.HashData(stream));

    /// <summary>Reads a small file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its bytes; <c>null</c> when there is no such file.</returns>
    /// <exception cref="IOException">Another program holds the file.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static byte[]? ReadOrNull(string path) => OpenAnd(path, static stream =>
    {
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    });

    private static byte[]? OpenAnd(string path, Func<FileStream, byte[]> read)
    {
        // A virus scanner or a backup may hold a file for a moment: that is no change.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                return read(stream);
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
