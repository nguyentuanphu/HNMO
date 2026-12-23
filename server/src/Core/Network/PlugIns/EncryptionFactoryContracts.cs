// <copyright file="EncryptionFactoryContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.PlugIns;

using System.IO.Pipelines;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>
/// Strategy plug-in point constructing wire-level decryptors and encryptors per <see cref="ClientVersion"/>.
/// </summary>
[Guid("97DF394A-513B-43AA-A833-40F322FC8E43")]
[PlugInPoint("Network Encryption Factory", "Creates packet decryptor and encryptor pipelines for a specific client version.")]
public interface INetworkEncryptionFactoryPlugIn : IStrategyPlugIn<ClientVersion>
{
    /// <summary>Creates a decryptor pipeline for inbound bytes.</summary>
    /// <param name="source">Raw inbound pipe reader.</param>
    /// <param name="direction">Traffic direction.</param>
    /// <returns>The decryptor pipeline, or <see langword="null"/> for plaintext traffic.</returns>
    IPipelinedDecryptor? CreateDecryptor(PipeReader source, DataDirection direction);

    /// <summary>Creates an encryptor pipeline for outbound bytes.</summary>
    /// <param name="target">Raw outbound pipe writer.</param>
    /// <param name="direction">Traffic direction.</param>
    /// <returns>The encryptor pipeline, or <see langword="null"/> for plaintext traffic.</returns>
    IPipelinedEncryptor? CreateEncryptor(PipeWriter target, DataDirection direction);
}
