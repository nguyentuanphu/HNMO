// <copyright file="SimpleModulusKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

/// <summary>
/// Holds modulus, XOR, encryption, and decryption parameter arrays for SimpleModulus (<c>Variant.New</c>).
/// </summary>
public sealed class SimpleModulusKeys
{
    /// <summary>Initializes a new instance of the <see cref="SimpleModulusKeys"/> class with 4-word default arrays.</summary>
    public SimpleModulusKeys()
        : this(new uint[4], new uint[4], new uint[4], new uint[4])
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SimpleModulusKeys"/> class.</summary>
    /// <param name="modulusKey">Modulus words.</param>
    /// <param name="xorKey">XOR words.</param>
    /// <param name="encryptKey">Encryption multiplier words.</param>
    /// <param name="decryptKey">Decryption multiplier words.</param>
    public SimpleModulusKeys(uint[] modulusKey, uint[] xorKey, uint[] encryptKey, uint[] decryptKey)
    {
        ArgumentNullException.ThrowIfNull(modulusKey);
        ArgumentNullException.ThrowIfNull(xorKey);
        ArgumentNullException.ThrowIfNull(encryptKey);
        ArgumentNullException.ThrowIfNull(decryptKey);

        this.ModulusKey = (uint[])modulusKey.Clone();
        this.XorKey = (uint[])xorKey.Clone();
        this.EncryptKey = (uint[])encryptKey.Clone();
        this.DecryptKey = (uint[])decryptKey.Clone();
    }

    /// <summary>Gets the modulus array.</summary>
    public uint[] ModulusKey { get; }

    /// <summary>Gets the XOR coupling array.</summary>
    public uint[] XorKey { get; }

    /// <summary>Gets the encryption multiplier array.</summary>
    public uint[] EncryptKey { get; }

    /// <summary>Gets the decryption multiplier array.</summary>
    public uint[] DecryptKey { get; }

    /// <summary>
    /// Creates a decryption key instance from a serialized 12-word layout <c>[Modulus[0..3], Decrypt[0..3], Xor[0..3]]</c>.
    /// </summary>
    /// <param name="decryptionKey">12-element word array.</param>
    /// <returns>Constructed <see cref="SimpleModulusKeys"/>.</returns>
    public static SimpleModulusKeys CreateDecryptionKeys(uint[] decryptionKey)
    {
        ArgumentNullException.ThrowIfNull(decryptionKey);
        if (decryptionKey.Length != 12)
        {
            throw new ArgumentException("SimpleModulus Variant.New decryption keys must contain exactly 12 uint32 words.", nameof(decryptionKey));
        }

        return new SimpleModulusKeys(
            decryptionKey[0..4],
            decryptionKey[8..12],
            new uint[4],
            decryptionKey[4..8]);
    }

    /// <summary>
    /// Creates an encryption key instance from a serialized 12-word layout <c>[Modulus[0..3], Encrypt[0..3], Xor[0..3]]</c>.
    /// Preserves <see cref="DecryptKey"/> length 4 (spec Q3).
    /// </summary>
    /// <param name="encryptionKey">12-element word array.</param>
    /// <returns>Constructed <see cref="SimpleModulusKeys"/>.</returns>
    public static SimpleModulusKeys CreateEncryptionKeys(uint[] encryptionKey)
    {
        ArgumentNullException.ThrowIfNull(encryptionKey);
        if (encryptionKey.Length != 12)
        {
            throw new ArgumentException("SimpleModulus Variant.New encryption keys must contain exactly 12 uint32 words.", nameof(encryptionKey));
        }

        return new SimpleModulusKeys(
            encryptionKey[0..4],
            encryptionKey[8..12],
            encryptionKey[4..8],
            new uint[4]);
    }

    /// <summary>Serializes <c>[Modulus, EncryptKey, XorKey]</c> into a contiguous word array.</summary>
    /// <returns>12-word encryption key layout.</returns>
    public uint[] GetEncryptionKeys() => Combine(this.ModulusKey, this.EncryptKey, this.XorKey);

    /// <summary>Serializes <c>[Modulus, DecryptKey, XorKey]</c> into a contiguous word array.</summary>
    /// <returns>12-word decryption key layout.</returns>
    public uint[] GetDecryptionKeys() => Combine(this.ModulusKey, this.DecryptKey, this.XorKey);

    private static uint[] Combine(uint[] modulus, uint[] crypt, uint[] xor)
    {
        var count = modulus.Length;
        var result = new uint[count * 3];
        Array.Copy(modulus, 0, result, 0, count);
        Array.Copy(crypt, 0, result, count, count);
        Array.Copy(xor, 0, result, count * 2, count);
        return result;
    }
}
