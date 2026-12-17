// <copyright file="UpdateTrustCrossCheckTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Security.Core;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace HNMO.Launcher.Tests;

/// <summary>Verifies UpdateTrust rejects invalid/forged update signatures via managed Ed25519 cross-checking.</summary>
[TestFixture]
public class UpdateTrustCrossCheckTests
{
    /// <summary>Checks valid and corrupted Ed25519 signature envelopes through UpdateTrust and IntegrityVerifier.</summary>
    [Test]
    public void UpdateTrust_CheckSignature_RejectsInvalidAndAcceptsValidManagedCrossCheck()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        var pubPem = Encoding.UTF8.GetBytes(sw.ToString());
        var keyId = Ed25519Verifier.ComputeKeyId(pubPem);

        var payload = "{\"version\":\"1.0.8\"}"u8.ToArray();
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)kp.Private);
        signer.BlockUpdate(payload, 0, payload.Length);
        var validSig = signer.GenerateSignature();
        var validSigFile = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, algorithm = "Ed25519", keyId, signature = Convert.ToBase64String(validSig) });

        var trust = new UpdateTrust([pubPem]);
        Assert.That(trust.CheckSignature(payload, validSigFile), Is.Null);

        var corrupted = (byte[])validSig.Clone();
        corrupted[0] ^= 0xFF;
        var corruptedSigFile = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, algorithm = "Ed25519", keyId, signature = Convert.ToBase64String(corrupted) });
        Assert.That(trust.CheckSignature(payload, corruptedSigFile), Does.Contain("invalid"));
        Assert.That(IntegrityVerifier.VerifySignature(payload, corrupted, pubPem), Is.False);
    }
}
