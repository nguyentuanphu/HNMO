// <copyright file="ProtocolKeyStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers.Binary;
using System.IO;
using System.Threading;

/// <summary>
/// Supplies runtime wire-compatibility protocol keys without embedding key literals in Core source code (spec Q6).
/// </summary>
public interface IProtocolKeyProvider
{
    /// <summary>Gets the 3-byte <c>Xor3</c> key.</summary>
    byte[] Xor3Keys { get; }

    /// <summary>Gets the 32-byte standard <c>Xor32</c> key.</summary>
    byte[] Xor32Key { get; }

    /// <summary>Gets the 32-byte Pre-Season 6 fallback <c>Xor32</c> key.</summary>
    byte[] PreSeason6Xor32Key { get; }

    /// <summary>Gets the 12-word server SimpleModulus decryption key.</summary>
    uint[] SimpleModulusServerDecryptKey { get; }

    /// <summary>Gets the 12-word client SimpleModulus decryption key.</summary>
    uint[] SimpleModulusClientDecryptKey { get; }

    /// <summary>Gets the 12-word server SimpleModulus encryption key.</summary>
    uint[] SimpleModulusServerEncryptKey { get; }

    /// <summary>Gets the 12-word client SimpleModulus encryption key.</summary>
    uint[] SimpleModulusClientEncryptKey { get; }

    /// <summary>Gets the 16-word <c>.dat</c> key-file XOR mask.</summary>
    uint[] FileKeyMask { get; }
}

/// <summary>
/// Process-wide registry for runtime-loaded protocol keys.
/// Zero real key bytes ship inside the clean-room Core assembly; hosts or tests must register keys via
/// <see cref="Configure"/> or embed a private runtime resource named <c>HNMO.Network.protocol-keys.bin</c>.
/// </summary>
public static class ProtocolKeyStore
{
    /// <summary>Optional private embedded resource logical name checked on first access.</summary>
    public const string EmbeddedResourceName = "HNMO.Network.protocol-keys.bin";

    private static readonly byte[] BundleMagic = [(byte)'H', (byte)'N', (byte)'P', (byte)'K', 0x01];
    private static readonly Lock Sync = new();
    private static IProtocolKeyProvider? current;
    private static bool resourceAttempted;

    /// <summary>Gets a value indicating whether a key provider is currently configured or loadable.</summary>
    public static bool IsConfigured => TryGetCurrent() is not null;

    /// <summary>Registers a runtime protocol key provider.</summary>
    /// <param name="provider">The provider instance.</param>
    public static void Configure(IProtocolKeyProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (Sync)
        {
            current = provider;
            resourceAttempted = true;
        }
    }

    /// <summary>Clears the currently registered provider (primarily for test isolation).</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            current = null;
            resourceAttempted = false;
        }
    }

    /// <summary>
    /// Parses a binary protocol key bundle stream and registers it if valid.
    /// Layout: magic <c>HNPK\x01</c>, 3B Xor3, 32B Xor32, 32B PreS6 Xor32, 4x12 uint32 LE SM keys, 16 uint32 LE mask.
    /// </summary>
    /// <param name="stream">Input stream.</param>
    /// <returns><see langword="true"/> if loaded and registered; otherwise <see langword="false"/>.</returns>
    public static bool TryLoadFromStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        const int TotalBytes = 5 + 3 + 32 + 32 + (4 * 12 * 4) + (16 * 4);
        Span<byte> buffer = stackalloc byte[TotalBytes];
        var offset = 0;
        while (offset < TotalBytes)
        {
            var read = stream.Read(buffer[offset..]);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        if (!buffer[..5].SequenceEqual(BundleMagic))
        {
            return false;
        }

        var cursor = 5;
        var xor3 = buffer.Slice(cursor, 3).ToArray();
        cursor += 3;
        var xor32 = buffer.Slice(cursor, 32).ToArray();
        cursor += 32;
        var preS6Xor32 = buffer.Slice(cursor, 32).ToArray();
        cursor += 32;

        static uint[] ReadWords(ReadOnlySpan<byte> data, ref int pos, int count)
        {
            var words = new uint[count];
            for (var i = 0; i < count; i++)
            {
                words[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
                pos += 4;
            }

            return words;
        }

        var smServerDec = ReadWords(buffer, ref cursor, 12);
        var smClientDec = ReadWords(buffer, ref cursor, 12);
        var smServerEnc = ReadWords(buffer, ref cursor, 12);
        var smClientEnc = ReadWords(buffer, ref cursor, 12);
        var fileMask = ReadWords(buffer, ref cursor, 16);

        Configure(new StaticProtocolKeyProvider(xor3, xor32, preS6Xor32, smServerDec, smClientDec, smServerEnc, smClientEnc, fileMask));
        return true;
    }

    /// <summary>Gets the active provider or throws if none has been configured.</summary>
    /// <returns>The configured provider.</returns>
    internal static IProtocolKeyProvider GetRequired()
    {
        return TryGetCurrent()
            ?? throw new InvalidOperationException(
                "Protocol keys are not configured. Call ProtocolKeyStore.Configure(...) or supply the private runtime resource 'HNMO.Network.protocol-keys.bin'.");
    }

    private static IProtocolKeyProvider? TryGetCurrent()
    {
        lock (Sync)
        {
            if (current is not null)
            {
                return current;
            }

            if (resourceAttempted)
            {
                return null;
            }

            resourceAttempted = true;
            using var resourceStream = typeof(ProtocolKeyStore).Assembly.GetManifestResourceStream(EmbeddedResourceName);
            if (resourceStream is not null)
            {
                TryLoadFromStream(resourceStream);
            }

            return current;
        }
    }

    private sealed class StaticProtocolKeyProvider(
        byte[] xor3Keys,
        byte[] xor32Key,
        byte[] preSeason6Xor32Key,
        uint[] smServerDecryptKey,
        uint[] smClientDecryptKey,
        uint[] smServerEncryptKey,
        uint[] smClientEncryptKey,
        uint[] fileKeyMask) : IProtocolKeyProvider
    {
        public byte[] Xor3Keys => xor3Keys;

        public byte[] Xor32Key => xor32Key;

        public byte[] PreSeason6Xor32Key => preSeason6Xor32Key;

        public uint[] SimpleModulusServerDecryptKey => smServerDecryptKey;

        public uint[] SimpleModulusClientDecryptKey => smClientDecryptKey;

        public uint[] SimpleModulusServerEncryptKey => smServerEncryptKey;

        public uint[] SimpleModulusClientEncryptKey => smClientEncryptKey;

        public uint[] FileKeyMask => fileKeyMask;
    }
}
