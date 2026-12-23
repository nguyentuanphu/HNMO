// <copyright file="EncryptionFactories.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.IO.Pipelines;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Network.Properties;
using HNMO.Network.SimpleModulus;
using HNMO.Network.Xor;

/// <summary>
/// Encryption pipeline factory for open-source client version <c>(106, 3, English)</c>.
/// Also used by Classic 0.97d ChatServer after PR #742 (spec Q8).
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.OpenSourceClientNetworkEncryptionFactoryPlugIn_Name),
    Description = nameof(PlugInResources.OpenSourceClientNetworkEncryptionFactoryPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("AB9EBD28-7A45-4FBA-A282-E2120E70FF17")]
public sealed class OpenSourceClientNetworkEncryptionFactoryPlugIn : INetworkEncryptionFactoryPlugIn
{
    /// <inheritdoc />
    public ClientVersion Key { get; } = new(106, 3, ClientLanguage.English);

    /// <inheritdoc />
    public IPipelinedDecryptor? CreateDecryptor(PipeReader source, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new PipelinedDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultServerKey, DefaultKeys.Xor32Key)
            : new PipelinedSimpleModulusDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultClientKey, new Counter(0, 255));

    /// <inheritdoc />
    public IPipelinedEncryptor? CreateEncryptor(PipeWriter target, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new ClientToServerEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultClientKey, DefaultKeys.Xor32Key)
            : new PipelinedEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultServerKey);
}

/// <summary>
/// Fallback encryption pipeline factory for Pre-Season 6 clients (key <c>default</c> = <c>(0, 0, Invariant)</c>).
/// Used by Classic 0.97d ConnectServer/GameServer port <c>44705</c> (spec Q8).
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.PreSeason6NetworkEncryptionFactoryPlugIn_Name),
    Description = nameof(PlugInResources.PreSeason6NetworkEncryptionFactoryPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("E72839BF-5ADE-419D-91C5-278EC2A7CEBF")]
public sealed class PreSeason6NetworkEncryptionFactoryPlugIn : INetworkEncryptionFactoryPlugIn
{
    /// <inheritdoc />
    public ClientVersion Key { get; }

    /// <inheritdoc />
    public IPipelinedDecryptor? CreateDecryptor(PipeReader source, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new PipelinedDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultServerKey, ProtocolKeyStore.GetRequired().PreSeason6Xor32Key)
            : new PipelinedSimpleModulusDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultClientKey, new Counter(0, 255));

    /// <inheritdoc />
    public IPipelinedEncryptor? CreateEncryptor(PipeWriter target, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new ClientToServerEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultClientKey, ProtocolKeyStore.GetRequired().PreSeason6Xor32Key)
            : new PipelinedEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultServerKey);
}

/// <summary>
/// Encryption pipeline factory for Season 6 Episode 3 clients <c>(6, 3, English)</c>.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.Season6Episode3NetworkEncryptionFactoryPlugIn_Name),
    Description = nameof(PlugInResources.Season6Episode3NetworkEncryptionFactoryPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("AC79C81C-36A1-49A0-85AD-E4DAC7D5C5CE")]
public sealed class Season6Episode3NetworkEncryptionFactoryPlugIn : INetworkEncryptionFactoryPlugIn
{
    /// <inheritdoc />
    public ClientVersion Key { get; } = new(6, 3, ClientLanguage.English);

    /// <inheritdoc />
    public IPipelinedDecryptor? CreateDecryptor(PipeReader source, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new PipelinedDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultServerKey, DefaultKeys.Xor32Key)
            : new PipelinedSimpleModulusDecryptor(source, PipelinedSimpleModulusDecryptor.DefaultClientKey, new Counter(0, 255));

    /// <inheritdoc />
    public IPipelinedEncryptor? CreateEncryptor(PipeWriter target, DataDirection direction)
        => direction == DataDirection.ClientToServer
            ? new ClientToServerEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultClientKey, DefaultKeys.Xor32Key)
            : new PipelinedEncryptor(target, PipelinedSimpleModulusEncryptor.DefaultServerKey);
}

/// <summary>
/// Chains client-side <c>Xor32</c> encryption before SimpleModulus encryption.
/// </summary>
internal sealed class ClientToServerEncryptor : IPipelinedEncryptor
{
    private readonly PipelinedSimpleModulusEncryptor simpleModulus;
    private readonly PipelinedXor32Encryptor xor32;

    internal ClientToServerEncryptor(PipeWriter target, SimpleModulusKeys encryptionKeys, byte[] xor32Key)
    {
        this.simpleModulus = new PipelinedSimpleModulusEncryptor(target, encryptionKeys, new Counter(0, 255));
        this.xor32 = new PipelinedXor32Encryptor(this.simpleModulus.Writer, xor32Key);
    }

    public PipeWriter Writer => this.xor32.Writer;
}
