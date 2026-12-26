// <copyright file="RemoteBackup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A backup which is kept on another computer. That computer never gets the key: the file opens only with the recovery key,
/// which the host reads on this computer and keeps. The key of this computer's own backups (<see cref="BackupCrypto"/>) would
/// be of no use when this computer is lost.
/// </summary>
/// <remarks>
/// The file: 12 bytes "HNMO-ENC-V1\n", 32 bytes salt, then parts of 1 MiB, each with its 16-byte tag. The key of a file is
/// derived from the recovery key and the salt. The number of a part, and whether it is the last one, are in its nonce, so a
/// file which was cut, mixed up or lengthened doesn't open.
/// </remarks>
public static class RemoteBackup
{
    /// <summary>The name of the file in the save folder which holds the recovery key, encrypted with the key of this computer.</summary>
    public const string KeyFileName = "remote-backup-key";

    private const string KeyContext = "remote-backup-key";
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int RecoveryKeyBytes = 20;
    private const int SaltSize = 32;
    private const int TagSize = 16;
    private const int NonceSize = 12;
    private const int PartSize = 1024 * 1024;

    private static readonly byte[] Magic = "HNMO-ENC-V1\n"u8.ToArray();
    private static readonly object KeyLock = new();

    /// <summary>Gets the recovery key of this server, and makes one the first time.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The key.</returns>
    /// <exception cref="IOException">The file can't be read or written now. No new key is made then.</exception>
    public static RemoteBackupKeyState GetOrCreateKey(string saveDirectory)
    {
        lock (KeyLock)
        {
            var path = Path.Combine(saveDirectory, KeyFileName);
            var computerKey = BackupCrypto.ResolveOrCreateKey();
            try
            {
                if (File.Exists(path))
                {
                    try
                    {
                        var plain = BackupCrypto.Decrypt(File.ReadAllBytes(path), computerKey, KeyContext);
                        if (JsonSerializer.Deserialize<RemoteBackupKeyState>(plain) is { } state && ParseKey(state.RecoveryKey) is not null)
                        {
                            return state;
                        }
                    }
                    catch (Exception ex) when (ex is CryptographicException or InvalidDataException or JsonException)
                    {
                        // From another computer (a restored or copied folder), or damaged: it can't be read here any more.
                    }

                    File.Move(path, $"{path}.{Guid.NewGuid():N}.old");
                }

                var created = new RemoteBackupKeyState { RecoveryKey = FormatKey(RandomNumberGenerator.GetBytes(RecoveryKeyBytes)) };
                Write(path, created, computerKey);
                return created;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(computerKey);
            }
        }
    }

    /// <summary>Remembers that the host wrote the recovery key down.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="keyId">The id of the key which the host saw; another one isn't confirmed.</param>
    /// <returns><see langword="true"/>, if this is the key of the server.</returns>
    public static bool ConfirmKeySaved(string saveDirectory, string? keyId)
    {
        lock (KeyLock)
        {
            var state = GetOrCreateKey(saveDirectory);
            if (!string.Equals(GetKeyId(state.RecoveryKey), keyId, StringComparison.Ordinal))
            {
                return false;
            }

            if (!state.IsSaved)
            {
                var computerKey = BackupCrypto.ResolveOrCreateKey();
                try
                {
                    Write(Path.Combine(saveDirectory, KeyFileName), new() { RecoveryKey = state.RecoveryKey, IsSaved = true }, computerKey);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(computerKey);
                }
            }

            return true;
        }
    }

    /// <summary>Gets the id of a recovery key: it tells which key opens a file, and nothing about the key.</summary>
    /// <param name="recoveryKey">The recovery key.</param>
    /// <returns>The id.</returns>
    public static string GetKeyId(string recoveryKey)
    {
        var key = ParseKey(recoveryKey) ?? throw new ArgumentException("This is no recovery key.", nameof(recoveryKey));
        return Convert.ToHexStringLower(HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 8, info: "hnmo-remote-backup-id"u8.ToArray()));
    }

    /// <summary>Reads a recovery key as somebody typed it: small letters, spaces and dashes don't matter, O is 0, I and L are 1.</summary>
    /// <param name="text">The typed text.</param>
    /// <returns>The key; <see langword="null"/>, if this is none.</returns>
    public static byte[]? ParseKey(string? text)
    {
        var result = new byte[RecoveryKeyBytes];
        var count = 0;
        foreach (var typed in (text ?? string.Empty).ToUpperInvariant())
        {
            if (typed is '-' || char.IsWhiteSpace(typed))
            {
                continue;
            }

            var value = Alphabet.IndexOf(typed switch { 'O' => '0', 'I' or 'L' => '1', _ => typed });
            if (value < 0 || count >= RecoveryKeyBytes * 8 / 5)
            {
                return null;
            }

            for (var bit = 0; bit < 5; bit++)
            {
                if ((value & (16 >> bit)) != 0)
                {
                    var position = (count * 5) + bit;
                    result[position / 8] |= (byte)(128 >> (position % 8));
                }
            }

            count++;
        }

        return count == RecoveryKeyBytes * 8 / 5 ? result : null;
    }

    /// <summary>Encrypts a backup for another computer.</summary>
    /// <param name="input">The backup.</param>
    /// <param name="output">Where the file goes.</param>
    /// <param name="recoveryKey">The recovery key.</param>
    public static void Encrypt(Stream input, Stream output, string recoveryKey)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        using var aes = CreateCipher(recoveryKey, salt);
        output.Write(Magic);
        output.Write(salt);

        var part = new byte[PartSize];
        var next = new byte[PartSize];
        var sealedPart = new byte[PartSize];
        var tag = new byte[TagSize];
        try
        {
            var length = input.ReadAtLeast(part, PartSize, throwOnEndOfStream: false);
            for (ulong number = 0; ; number++)
            {
                var nextLength = length == PartSize ? input.ReadAtLeast(next, PartSize, throwOnEndOfStream: false) : 0;
                aes.Encrypt(Nonce(number, nextLength == 0), part.AsSpan(0, length), sealedPart.AsSpan(0, length), tag, Magic);
                output.Write(sealedPart, 0, length);
                output.Write(tag);
                if (nextLength == 0)
                {
                    return;
                }

                (part, next) = (next, part);
                length = nextLength;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(part);
            CryptographicOperations.ZeroMemory(next);
        }
    }

    /// <summary>Opens a file which <see cref="Encrypt"/> made. What was written before an exception must be thrown away.</summary>
    /// <param name="input">The file.</param>
    /// <param name="output">Where the backup goes.</param>
    /// <param name="recoveryKey">The recovery key.</param>
    /// <exception cref="InvalidDataException">This is no such file.</exception>
    /// <exception cref="CryptographicException">The key is another one, or the file was changed or cut.</exception>
    public static void Decrypt(Stream input, Stream output, string recoveryKey)
    {
        var header = new byte[Magic.Length + SaltSize];
        if (input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new InvalidDataException("This is no encrypted HNMO backup.");
        }

        using var aes = CreateCipher(recoveryKey, header[Magic.Length..]);
        var part = new byte[PartSize + TagSize];
        var next = new byte[PartSize + TagSize];
        var plain = new byte[PartSize];
        try
        {
            var length = input.ReadAtLeast(part, part.Length, throwOnEndOfStream: false);
            for (ulong number = 0; ; number++)
            {
                if (length < TagSize)
                {
                    throw new CryptographicException("The encrypted backup is cut.");
                }

                var nextLength = length == part.Length ? input.ReadAtLeast(next, next.Length, throwOnEndOfStream: false) : 0;
                var size = length - TagSize;
                aes.Decrypt(Nonce(number, nextLength == 0), part.AsSpan(0, size), part.AsSpan(size, TagSize), plain.AsSpan(0, size), Magic);
                output.Write(plain, 0, size);
                if (nextLength == 0)
                {
                    return;
                }

                (part, next) = (next, part);
                length = nextLength;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static AesGcm CreateCipher(string recoveryKey, byte[] salt)
    {
        var key = ParseKey(recoveryKey) ?? throw new CryptographicException("This is no recovery key.");
        var fileKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, salt, "hnmo-remote-backup-file"u8.ToArray());
        try
        {
            return new AesGcm(fileKey, TagSize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(fileKey);
        }
    }

    /// <summary>Decrypts an encrypted backup file written by <see cref="Encrypt"/> and deletes any partial output on failure.</summary>
    /// <param name="sourceFile">The encrypted <c>.enc</c> source path.</param>
    /// <param name="destinationFile">The destination <c>.zip</c> path.</param>
    /// <param name="recoveryKey">The recovery key.</param>
    public static void DecryptFile(string sourceFile, string destinationFile, string recoveryKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFile);
        ArgumentNullException.ThrowIfNull(recoveryKey);

        try
        {
            using var input = File.OpenRead(sourceFile);
            using var output = new FileStream(destinationFile, FileMode.Create, FileAccess.Write, FileShare.None);
            Decrypt(input, output, recoveryKey);
            output.Flush(flushToDisk: true);
        }
        catch
        {
            try
            {
                if (File.Exists(destinationFile))
                {
                    File.Delete(destinationFile);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    private static byte[] Nonce(ulong number, bool isLast)
    {
        var nonce = new byte[NonceSize];
        BinaryPrimitives.WriteUInt64BigEndian(nonce, number);
        nonce[^1] = isLast ? (byte)1 : (byte)0;
        return nonce;
    }

    private static string FormatKey(ReadOnlySpan<byte> key)
    {
        var text = new StringBuilder();
        for (var i = 0; i < key.Length * 8 / 5; i++)
        {
            var value = 0;
            for (var bit = 0; bit < 5; bit++)
            {
                var position = (i * 5) + bit;
                value = (value << 1) | ((key[position / 8] >> (7 - (position % 8))) & 1);
            }

            if (i > 0 && i % 4 == 0)
            {
                text.Append('-');
            }

            text.Append(Alphabet[value]);
        }

        return text.ToString();
    }

    private static void Write(string path, RemoteBackupKeyState state, byte[] computerKey)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(BackupCrypto.Encrypt(JsonSerializer.SerializeToUtf8Bytes(state), computerKey, KeyContext));
                file.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}

/// <summary>The recovery key of the backups on another computer.</summary>
public sealed class RemoteBackupKeyState
{
    /// <summary>Gets or sets the key as the host reads it.</summary>
    [JsonPropertyName("recoveryKey")]
    public string RecoveryKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the host confirmed that the key is written down.</summary>
    [JsonPropertyName("isSaved")]
    public bool IsSaved { get; set; }
}
