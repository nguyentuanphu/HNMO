// <copyright file="PipeInterfaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;

/// <summary>
/// Pipeline stage decrypting inbound byte streams into plaintext frames.
/// </summary>
public interface IPipelinedDecryptor
{
    /// <summary>Gets the decrypted frame reader.</summary>
    PipeReader Reader { get; }
}

/// <summary>
/// Pipeline stage encrypting outbound plaintext frames into wire bytes.
/// </summary>
public interface IPipelinedEncryptor
{
    /// <summary>Gets the plaintext frame writer.</summary>
    PipeWriter Writer { get; }
}

/// <summary>
/// In-place span decryptor.
/// </summary>
public interface ISpanDecryptor
{
    /// <summary>Decrypts <paramref name="data"/> in place.</summary>
    /// <param name="data">The buffer to decrypt.</param>
    void Decrypt(Span<byte> data);
}

/// <summary>
/// In-place span encryptor.
/// </summary>
public interface ISpanEncryptor
{
    /// <summary>Encrypts <paramref name="data"/> in place.</summary>
    /// <param name="data">The buffer to encrypt.</param>
    void Encrypt(Span<byte> data);
}
