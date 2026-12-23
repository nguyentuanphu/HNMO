// <copyright file="PacketCryptoPipelines.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;

/// <summary>
/// Default server inbound decryptor chaining SimpleModulus decryption into <c>Xor32</c> decryption.
/// </summary>
public sealed class PipelinedDecryptor : IPipelinedDecryptor
{
    private readonly PipelinedSimpleModulusDecryptor simpleModulus;
    private readonly PipelinedXor32Decryptor xor32;

    /// <summary>Initializes a new instance of the <see cref="PipelinedDecryptor"/> class using runtime default keys.</summary>
    /// <param name="source">Raw inbound pipe reader.</param>
    public PipelinedDecryptor(PipeReader source)
        : this(source, PipelinedSimpleModulusDecryptor.DefaultServerKey, DefaultKeys.Xor32Key)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedDecryptor"/> class with explicit keys.</summary>
    /// <param name="source">Raw inbound pipe reader.</param>
    /// <param name="decryptionKeys">SimpleModulus decryption keys.</param>
    /// <param name="xor32Key">32-byte <c>Xor32</c> key.</param>
    public PipelinedDecryptor(PipeReader source, SimpleModulusKeys decryptionKeys, byte[] xor32Key)
    {
        this.simpleModulus = new PipelinedSimpleModulusDecryptor(source, decryptionKeys, new Counter(0, 255));
        this.xor32 = new PipelinedXor32Decryptor(this.simpleModulus.Reader, xor32Key);
    }

    /// <inheritdoc />
    public PipeReader Reader => this.xor32.Reader;
}

/// <summary>
/// Default server outbound encryptor applying SimpleModulus encryption to <c>C3</c>/<c>C4</c> frames only.
/// </summary>
public sealed class PipelinedEncryptor : IPipelinedEncryptor
{
    private readonly PipelinedSimpleModulusEncryptor simpleModulus;

    /// <summary>Initializes a new instance of the <see cref="PipelinedEncryptor"/> class using runtime default server key.</summary>
    /// <param name="target">Raw outbound pipe writer.</param>
    public PipelinedEncryptor(PipeWriter target)
        : this(target, PipelinedSimpleModulusEncryptor.DefaultServerKey)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PipelinedEncryptor"/> class with explicit keys.</summary>
    /// <param name="target">Raw outbound pipe writer.</param>
    /// <param name="encryptionKeys">SimpleModulus encryption keys.</param>
    public PipelinedEncryptor(PipeWriter target, SimpleModulusKeys encryptionKeys)
    {
        this.simpleModulus = new PipelinedSimpleModulusEncryptor(target, encryptionKeys, new Counter(0, 255));
    }

    /// <inheritdoc />
    public PipeWriter Writer => this.simpleModulus.Writer;
}
