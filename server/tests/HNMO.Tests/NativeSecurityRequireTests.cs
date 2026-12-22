// <copyright file="NativeSecurityRequireTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Configuration;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first unit tests for <c>Integrity:RequireNative</c> opt-in fail-closed enforcement
/// across <see cref="StartupIntegrityGate"/>, <see cref="NativeSecurityBridge"/>, and <see cref="IntegrityVerifier"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class NativeSecurityRequireTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>Initializes an ephemeral Ed25519 keypair and resets native bridge state.</summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        _ = IntegrityVerifier.TryUseNativeLibrary(null);
    }

    /// <summary>Restores default native bridge state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        _ = IntegrityVerifier.TryUseNativeLibrary(null);
    }

    /// <summary>Verifies <c>Integrity:RequireNative</c> and <c>HNMO_REQUIRE_NATIVE</c> default to <c>false</c> and parse truthy values strictly.</summary>
    [Test]
    public void ParseRequireNative_DefaultsFalseAndAcceptsTruthyConfigOrEnv()
    {
        Assert.Multiple(() =>
        {
            Assert.That(StartupIntegrityGate.ParseRequireNative(null), Is.False);
            Assert.That(StartupIntegrityGate.ParseRequireNative(string.Empty, null), Is.False);
            Assert.That(StartupIntegrityGate.ParseRequireNative("false", "0"), Is.False);
            Assert.That(StartupIntegrityGate.ParseRequireNative("no", "off"), Is.False);

            Assert.That(StartupIntegrityGate.ParseRequireNative("true", null), Is.True);
            Assert.That(StartupIntegrityGate.ParseRequireNative(" 1 ", null), Is.True);
            Assert.That(StartupIntegrityGate.ParseRequireNative("yes", null), Is.True);
            Assert.That(StartupIntegrityGate.ParseRequireNative(null, "true"), Is.True);
            Assert.That(StartupIntegrityGate.ParseRequireNative("false", "1"), Is.True);
        });

        var devConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Integrity:OnMismatch"] = "warn" })
            .Build();
        Assert.That(StartupIntegrityGate.ParseRequireNative(devConfig["Integrity:RequireNative"]), Is.False);

        var hardenedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Integrity:OnMismatch"] = "warn",
                ["Integrity:RequireNative"] = "true",
            })
            .Build();
        Assert.That(StartupIntegrityGate.ParseRequireNative(hardenedConfig["Integrity:RequireNative"]), Is.True);
    }

    /// <summary>Verifies missing native library is tolerated when <c>RequireNative</c> is false and fails closed when <c>RequireNative</c> is true.</summary>
    [Test]
    public void StartupIntegrityGate_RequireNative_FailsClosedWhenNativeMissingEvenWithWarn()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["server/HNMO.Startup.dll"] = Encoding.UTF8.GetBytes("startup"),
        };
        var manifest = this.BuildManifestBytes(HnmoBuildStamp.Stamp, files);
        var sig = this.SignBytes(manifest);

        var okResult = IntegrityVerifier.Verify(manifest, sig, this._publicKeyPem, path => files.GetValueOrDefault(path));
        var unsignedResult = IntegrityVerifier.Verify(null, null, this._publicKeyPem, path => files.GetValueOrDefault(path));
        var mismatchResult = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            _ => null);

        Assert.Multiple(() =>
        {
            Assert.That(
                StartupIntegrityGate.Evaluate(okResult, "warn", requireSigned: false, buildStampValid: true, requireNative: false, nativeLoaded: false).Allowed,
                Is.True);
            Assert.That(
                StartupIntegrityGate.Evaluate(unsignedResult, "warn", requireSigned: false, buildStampValid: true, requireNative: false, nativeLoaded: false).Allowed,
                Is.True);
            Assert.That(
                StartupIntegrityGate.Evaluate(mismatchResult, "warn", requireSigned: true, buildStampValid: true, requireNative: false, nativeLoaded: false).Allowed,
                Is.True);

            var okDenied = StartupIntegrityGate.Evaluate(okResult, "warn", requireSigned: true, buildStampValid: true, requireNative: true, nativeLoaded: false);
            Assert.That(okDenied.Allowed, Is.False);
            Assert.That(okDenied.TelemetryStatus, Is.EqualTo("modified"));
            Assert.That(okDenied.RefusalReason, Does.Contain("RequireNative"));

            var unsignedDenied = StartupIntegrityGate.Evaluate(unsignedResult, "warn", requireSigned: false, buildStampValid: true, requireNative: true, nativeLoaded: false);
            Assert.That(unsignedDenied.Allowed, Is.False);
            Assert.That(unsignedDenied.RefusalReason, Does.Contain("HNMO.Security.Native"));

            var mismatchDenied = StartupIntegrityGate.Evaluate(mismatchResult, "warn", requireSigned: true, buildStampValid: true, requireNative: true, nativeLoaded: false);
            Assert.That(mismatchDenied.Allowed, Is.False);
            Assert.That(mismatchDenied.TelemetryStatus, Is.EqualTo("modified"));

            var okAllowed = StartupIntegrityGate.Evaluate(okResult, "warn", requireSigned: true, buildStampValid: true, requireNative: true, nativeLoaded: true);
            Assert.That(okAllowed.Allowed, Is.True);
            Assert.That(okAllowed.TelemetryStatus, Is.EqualTo("ok"));
            Assert.That(okAllowed.RefusalReason, Is.Null);
        });
    }

    /// <summary>Verifies deleting or omitting the native library causes <see cref="NativeSecurityBridge.Create(string?, bool)"/> to fail closed when <c>requireNative</c> is true.</summary>
    [Test]
    public void NativeSecurityBridge_Create_WithRequireNative_ThrowsWhenLibraryDeletedOrMissing()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-native-req-");
        try
        {
            var missingPath = Path.Combine(tempDir.FullName, "deleted-HNMO.Security.Native.dll");

            using var fallback = NativeSecurityBridge.Create(missingPath);
            Assert.That(fallback.IsNativeLoaded, Is.False);
            Assert.That(fallback.IsNativeRequired, Is.False);
            Assert.That(fallback.GetAbiVersion(), Is.EqualTo(1));

            Assert.Throws<DllNotFoundException>(() => NativeSecurityBridge.Create(missingPath, requireNative: true));
            Assert.Throws<DllNotFoundException>(() => IntegrityVerifier.TryUseNativeLibrary(missingPath, requireNative: true));

            var corruptPath = Path.Combine(tempDir.FullName, "corrupt-HNMO.Security.Native.dll");
            File.WriteAllBytes(corruptPath, [0x4D, 0x5A, 0x00, 0x00]);
            Assert.Throws<DllNotFoundException>(() => NativeSecurityBridge.Create(corruptPath, requireNative: true));

            // Loading an existing native library with requireNative:true succeeds; deleting the native library
            // from a signed folder fails closed on required bridge creation and startup gate evaluation.
            var nativeLib = FindPublishedNativeLibrary();
            if (nativeLib is not null)
            {
                using (var loaded = NativeSecurityBridge.Create(nativeLib, requireNative: true))
                {
                    Assert.That(loaded.IsNativeLoaded, Is.True);
                    Assert.That(loaded.IsNativeRequired, Is.True);
                    Assert.That(loaded.GetAbiVersion(), Is.EqualTo(2));
                }

                Assert.That(IntegrityVerifier.TryUseNativeLibrary(nativeLib, requireNative: true), Is.True);
                Assert.That(IntegrityVerifier.IsNativeSecurityLoaded, Is.True);
            }

            // Stage a signed server folder containing the native library filename, then delete it before loading
            // (mirrors removing HNMO.Security.Native from a shipped package on disk).
            var nativeFileName = nativeLib is not null ? Path.GetFileName(nativeLib) : "HNMO.Security.Native.dll";
            var serverDir = Path.Combine(tempDir.FullName, "server");
            Directory.CreateDirectory(serverDir);
            var stagedNative = Path.Combine(serverDir, nativeFileName);
            File.WriteAllBytes(
                stagedNative,
                nativeLib is not null ? File.ReadAllBytes(nativeLib) : Encoding.UTF8.GetBytes("stub-native"));

            var signedFiles = new Dictionary<string, byte[]>
            {
                [$"server/{nativeFileName}"] = File.ReadAllBytes(stagedNative),
            };
            var manifest = this.BuildManifestBytes(HnmoBuildStamp.Stamp, signedFiles);
            var sig = this.SignBytes(manifest);
            File.WriteAllBytes(Path.Combine(serverDir, IntegrityVerifier.ManifestFileName), manifest);
            File.WriteAllText(Path.Combine(serverDir, IntegrityVerifier.SignatureFileName), Convert.ToBase64String(sig));

            _ = IntegrityVerifier.TryUseNativeLibrary(missingPath);
            File.Delete(stagedNative);

            Assert.Throws<DllNotFoundException>(() => NativeSecurityBridge.Create(stagedNative, requireNative: true));
            var afterDeleteResult = IntegrityVerifier.VerifyFolder(serverDir, tempDir.FullName, this._publicKeyPem);
            Assert.That(afterDeleteResult.Status, Is.EqualTo(IntegrityStatus.FileMismatch));

            var decision = StartupIntegrityGate.Evaluate(
                afterDeleteResult,
                onMismatchConfig: "warn",
                requireSigned: true,
                buildStampValid: true,
                requireNative: true);
            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.TelemetryStatus, Is.EqualTo("modified"));
        }
        finally
        {
            _ = IntegrityVerifier.TryUseNativeLibrary(null);
            if (tempDir.Exists)
            {
                try
                {
                    tempDir.Delete(true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static string? FindPublishedNativeLibrary()
    {
        var nativeFileName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "HNMO.Security.Native.dll"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? "libHNMO.Security.Native.dylib"
                : "libHNMO.Security.Native.so";
        var rid = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64")
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64")
                : (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64");

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var c1 = Path.Combine(dir.FullName, "bin", "Release", "Native", rid, "publish", nativeFileName);
            if (File.Exists(c1))
            {
                return c1;
            }

            var c2 = Path.Combine(dir.FullName, "server", "bin", "Release", "Native", rid, "publish", nativeFileName);
            if (File.Exists(c2))
            {
                return c2;
            }
        }

        return null;
    }

    private byte[] SignBytes(byte[] message)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    private byte[] BuildManifestBytes(string buildStamp, IDictionary<string, byte[]> files)
    {
        var arr = new JsonArray();
        foreach (var (path, data) in files)
        {
            arr.Add(new JsonObject
            {
                ["path"] = path,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
            });
        }

        var root = new JsonObject
        {
            ["buildStamp"] = buildStamp,
            ["files"] = arr,
        };
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }
}
