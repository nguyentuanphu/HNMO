// <copyright file="HostBrandResolverBrandPackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Tests <see cref="HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir"/> (off by default, Ed25519 verified,
/// and host-owned settings take precedence over Hub Brand Pack).
/// </summary>
[TestFixture]
public class HostBrandResolverBrandPackTests
{
    /// <summary>
    /// Verifies that <c>HNMO-BRAND-PACK-V1</c> stays off when the policy switch is absent, rejects bad signatures
    /// or mismatched hosts, and accepts valid signed packs for the active host.
    /// </summary>
    [Test]
    public void TryLoadVerifiedBrandPackEnforcesSwitchSignatureHostAndExpiry()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-resolver-brand-" + Guid.NewGuid().ToString("N"));
        var brandPath = Path.Combine(root, "hub-brain", "brand-pack.json");
        Directory.CreateDirectory(Path.GetDirectoryName(brandPath)!);

        var (pubPem, privKey) = GenerateTestKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const string hostId = "0123456789abcdef";

        try
        {
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, hostId, now.AddMinutes(-5), now.AddHours(1)));

            // 1. Default OFF (null or unverified policy): returns null.
            Assert.That(HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir(root, null, [pubPem], hostId, now), Is.Null);

            var enabledPolicy = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: true,
                GlobalDisable: [],
                EnabledFeatures: ["hub-brain:cloud-brand-studio"],
                DisabledFeatures: [],
                Revision: 1,
                IssuedAt: now.AddMinutes(-10),
                ExpiresAt: now.AddHours(2),
                Message: "ok");

            // 2. Valid signed envelope for this host: loaded.
            var loaded = HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir(root, enabledPolicy, [pubPem], hostId, now);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.ServerName, Is.EqualTo("HNMO Host"));
            Assert.That(loaded.Assets, Has.Count.EqualTo(1));

            // 3. Wrong signature: rejected.
            File.WriteAllText(
                brandPath,
                SignBrandEnvelope(privKey, kid, hostId, now.AddMinutes(-5), now.AddHours(1)).Replace("HNMO Host", "Tampered", StringComparison.Ordinal));
            Assert.That(HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir(root, enabledPolicy, [pubPem], hostId, now), Is.Null);

            // 4. Another host's pack: rejected.
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, "fedcba9876543210", now.AddMinutes(-5), now.AddHours(1)));
            Assert.That(HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir(root, enabledPolicy, [pubPem], hostId, now), Is.Null);

            // 5. Expired pack: rejected.
            File.WriteAllText(brandPath, SignBrandEnvelope(privKey, kid, hostId, now.AddHours(-2), now.AddMinutes(-1)));
            Assert.That(HostBrandResolver.TryLoadVerifiedBrandPackForSaveDir(root, enabledPolicy, [pubPem], hostId, now), Is.Null);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static (byte[] PublicKeyPem, Ed25519PrivateKeyParameters PrivateKey) GenerateTestKeyPair()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var pub = (Ed25519PublicKeyParameters)pair.Public;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pub).GetEncoded();
        var pem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----\n";
        return (Encoding.ASCII.GetBytes(pem), (Ed25519PrivateKeyParameters)pair.Private);
    }

    private static string SignBrandEnvelope(
        Ed25519PrivateKeyParameters privateKey,
        string kid,
        string hostId,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        var payloadObj = new
        {
            featureSwitch = "hub-brain:cloud-brand-studio",
            hostId,
            tier = "tier_1_brand",
            revision = 1,
            issuedAtUtc,
            expiresAtUtc,
            nonce = "nonce-1",
            serverName = "HNMO Host",
            tagline = new { en = "Welcome", vi = "Chao mung" },
            assets = new[]
            {
                new
                {
                    slot = "logo",
                    url = "https://download.hnmo.au/brand/logo.png",
                    sha256 = new string('a', 64),
                    bytes = 1024,
                },
            },
        };
        using var payloadDoc = JsonDocument.Parse(JsonSerializer.Serialize(payloadObj));
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payloadDoc.RootElement);
        var prefix = Encoding.UTF8.GetBytes(SignedStudioDomains.BrandPackPrefix);

        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(prefix, 0, prefix.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sig = signer.GenerateSignature();
        var sigB64Url = Convert.ToBase64String(sig).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            domain = SignedStudioDomains.BrandPackDomain,
            kid,
            signatureBase64Url = sigB64Url,
            payload = payloadObj,
        });
    }
}
