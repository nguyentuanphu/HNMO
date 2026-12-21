// <copyright file="Xor3Transforms.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Xor;

/// <summary>
/// Stateless self-inverse 3-byte rotating XOR encryptor.
/// </summary>
public sealed class Xor3Encryptor : ISpanEncryptor
{
    private readonly byte[] key;

    /// <summary>Initializes a new instance of the <see cref="Xor3Encryptor"/> class using <see cref="DefaultKeys.Xor3Keys"/>.</summary>
    public Xor3Encryptor()
        : this(DefaultKeys.Xor3Keys)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="Xor3Encryptor"/> class.</summary>
    /// <param name="key">3-byte XOR key.</param>
    public Xor3Encryptor(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 3)
        {
            throw new ArgumentException("Xor3 key must be exactly 3 bytes.", nameof(key));
        }

        this.key = (byte[])key.Clone();
    }

    /// <summary>Applies the 3-byte rotating XOR transform starting at <paramref name="startOffset"/>.</summary>
    /// <param name="data">Packet buffer modified in place.</param>
    /// <param name="startOffset">Start offset in <paramref name="data"/>.</param>
    /// <param name="key">3-byte XOR key.</param>
    public static void ApplyInPlace(Span<byte> data, int startOffset, ReadOnlySpan<byte> key)
    {
        if (key.Length != 3)
        {
            throw new ArgumentException("Xor3 key must be exactly 3 bytes.", nameof(key));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(startOffset);
        if (startOffset >= data.Length)
        {
            return;
        }

        var slice = data[startOffset..];
        for (var j = 0; j < slice.Length; j++)
        {
            slice[j] ^= key[j % 3];
        }
    }

    /// <inheritdoc />
    public void Encrypt(Span<byte> data) => ApplyInPlace(data, 0, this.key);

    /// <summary>Encrypts <paramref name="data"/> in place starting at <paramref name="startOffset"/>.</summary>
    /// <param name="data">Buffer modified in place.</param>
    /// <param name="startOffset">Zero-based start offset.</param>
    public void Encrypt(Span<byte> data, int startOffset) => ApplyInPlace(data, startOffset, this.key);
}

/// <summary>
/// Stateless self-inverse 3-byte rotating XOR decryptor.
/// </summary>
public sealed class Xor3Decryptor : ISpanDecryptor
{
    private readonly byte[] key;

    /// <summary>Initializes a new instance of the <see cref="Xor3Decryptor"/> class using <see cref="DefaultKeys.Xor3Keys"/>.</summary>
    public Xor3Decryptor()
        : this(DefaultKeys.Xor3Keys)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="Xor3Decryptor"/> class.</summary>
    /// <param name="key">3-byte XOR key.</param>
    public Xor3Decryptor(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 3)
        {
            throw new ArgumentException("Xor3 key must be exactly 3 bytes.", nameof(key));
        }

        this.key = (byte[])key.Clone();
    }

    /// <inheritdoc />
    public void Decrypt(Span<byte> data) => Xor3Encryptor.ApplyInPlace(data, 0, this.key);

    /// <summary>Decrypts <paramref name="data"/> in place starting at <paramref name="startOffset"/>.</summary>
    /// <param name="data">Buffer modified in place.</param>
    /// <param name="startOffset">Zero-based start offset.</param>
    public void Decrypt(Span<byte> data, int startOffset) => Xor3Encryptor.ApplyInPlace(data, startOffset, this.key);
}
