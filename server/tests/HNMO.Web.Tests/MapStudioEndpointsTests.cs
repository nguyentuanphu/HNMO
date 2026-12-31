// <copyright file="MapStudioEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.MapStudio;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Api;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

[TestFixture]
public class MapStudioEndpointsTests
{
    [Test]
    public void AddMapStudioServices_ResolvesHostSaveDirectory_NotProgramDirectory()
    {
        var tempHostSaveDir = Path.Combine(Path.GetTempPath(), "hnmo-host-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempHostSaveDir);
        try
        {
            var services = new ServiceCollection();
            services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService(Path.Combine(tempHostSaveDir, "hnmo-settings.json")));
            services.AddMapStudioServices();

            using var sp = services.BuildServiceProvider();
            var expectedPacksDir = Path.Combine(tempHostSaveDir, "studio-packs");
            Assert.That(MapStudioEndpoints.ResolveStudioPacksDirectory(sp), Is.EqualTo(expectedPacksDir));

            var realmDir = Path.Combine(expectedPacksDir, "s6");
            Directory.CreateDirectory(realmDir);
            File.WriteAllText(Path.Combine(realmDir, "map-0.json"), "{}");

            var store = sp.GetRequiredService<MapOverridePackStore>();
            var context = new HNMO.Interfaces.SignedStudio.SignedPackVerificationContext
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6",
                SeasonCode = "s6",
                NowUtc = DateTimeOffset.UtcNow,
                TrustedKeysByKid = MapStudioEndpoints.BuildTrustedKeys(),
            };

            var snapshot = store.GetOrLoadFromDisk(0, context);
            Assert.That(snapshot.IsVanilla, Is.True);
            Assert.That(store.DiskReadCount, Is.EqualTo(1));
        }
        finally
        {
            if (Directory.Exists(tempHostSaveDir))
            {
                Directory.Delete(tempHostSaveDir, recursive: true);
            }
        }
    }

    [Test]
    public void AddMapStudioServices_BuildTrustedKeys_UsesRealEmbeddedPemKeysAcceptedByVerifier()
    {
        var services = new ServiceCollection();
        services.AddMapStudioServices();
        using var sp = services.BuildServiceProvider();
        _ = sp.GetRequiredService<MapOverridePackStore>();

        var licencePem = IntegrityVerifier.LoadEmbeddedLicenceKeyPem();
        var buildPem = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        Assert.That(licencePem, Is.Not.Null.And.Not.Empty);
        Assert.That(buildPem, Is.Not.Null.And.Not.Empty);

        var trustedKeys = MapStudioEndpoints.BuildTrustedKeys();
        var licenceKid = Ed25519Verifier.ComputeKeyId(licencePem!);
        var buildKid = Ed25519Verifier.ComputeKeyId(buildPem!);
        Assert.That(licenceKid, Is.Not.Null.And.Not.Empty);
        Assert.That(buildKid, Is.Not.Null.And.Not.Empty);
        Assert.That(trustedKeys.ContainsKey(licenceKid!), Is.True);
        Assert.That(trustedKeys.ContainsKey(buildKid!), Is.True);

        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var (kid, keyBytes) in trustedKeys)
        {
            Assert.That(Ed25519Verifier.TryParsePemPublicKey(keyBytes, rawKey, out var parsedKid), Is.True);
            Assert.That(parsedKid, Is.EqualTo(kid));
        }

        // Prove SignedMapPackVerifier.VerifyWithKeyMaterial accepts SPKI PEM bytes (same form as embedded keys).
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        var spkiDer = new byte[] { 0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00 }
            .Concat(pub).ToArray();
        var pem = Encoding.UTF8.GetBytes(
            $"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(spkiDer)}\n-----END PUBLIC KEY-----\n");

        var prefix = Encoding.UTF8.GetBytes("HNMO-MAP-OVERRIDE-V1\n");
        var payload = Encoding.UTF8.GetBytes("{\"test\":true}");
        var signer = new Ed25519Signer();
        signer.Init(true, new Ed25519PrivateKeyParameters(priv, 0));
        signer.BlockUpdate(prefix, 0, prefix.Length);
        signer.BlockUpdate(payload, 0, payload.Length);
        var sig = signer.GenerateSignature();

        Assert.That(SignedMapPackVerifier.VerifyWithKeyMaterial(prefix, payload, sig, pem), Is.True);
    }

    private sealed class FakeHostSettingsService(string settingsFilePath) : IHostSettingsService
    {
        public string SettingsFilePath { get; } = settingsFilePath;
        public HostSettings Load() => new();
        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];
        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => throw new NotSupportedException();
        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
