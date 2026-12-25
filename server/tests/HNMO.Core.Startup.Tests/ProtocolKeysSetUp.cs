// <copyright file="ProtocolKeysSetUp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Network;

/// <summary>Gives the tests made-up keys. The real ones aren't part of the repository.</summary>
[SetUpFixture]
public sealed class ProtocolKeysSetUp
{
    /// <summary>Sets the keys.</summary>
    [OneTimeSetUp]
    public void SetUp() => Configure();

    /// <summary>Forgets the keys.</summary>
    [OneTimeTearDown]
    public void TearDown() => ProtocolKeyStore.Reset();

    /// <summary>Sets the keys.</summary>
    internal static void Configure() => ProtocolKeyStore.Configure(new MadeUpKeys());

    private sealed class MadeUpKeys : IProtocolKeyProvider
    {
        private readonly uint[] _modulusKey = [.. Enumerable.Range(1, 12).Select(x => (uint)x)];

        public byte[] Xor3Keys { get; } = [0x11, 0x22, 0x33];

        public byte[] Xor32Key { get; } = [.. Enumerable.Range(0, 32).Select(x => (byte)(3 + (7 * x)))];

        public byte[] PreSeason6Xor32Key { get; } = [.. Enumerable.Range(0, 32).Select(x => (byte)(0x55 + (7 * x)))];

        public uint[] SimpleModulusServerDecryptKey => this._modulusKey;

        public uint[] SimpleModulusClientDecryptKey => this._modulusKey;

        public uint[] SimpleModulusServerEncryptKey => this._modulusKey;

        public uint[] SimpleModulusClientEncryptKey => this._modulusKey;

        public uint[] FileKeyMask { get; } = [.. Enumerable.Range(1, 16).Select(x => (uint)x)];
    }
}
