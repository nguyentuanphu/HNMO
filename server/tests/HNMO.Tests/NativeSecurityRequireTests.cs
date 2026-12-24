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

    /// <summary>
    /// Verifies the version is asked right after loading. The native runtime sets itself up inside its first call and
    /// changes its stack-protection value there, so a function with a stack buffer must never be that first call.
    /// </summary>
    [Test]
    [Platform("Linux")]
    public void NativeSecurityBridge_Create_AsksTheVersionBeforeAnyOtherCall()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-native-first-");
        try
        {
            using var bridge = NativeSecurityBridge.Create(BuildStubLibrary(tempDir.FullName, abiVersion: 1), requireNative: true);

            // The stub answers "manifest invalid" unless its version function was called before.
            var status = bridge.VerifyManifestSignatureAndStructure("{}"u8, new byte[64], this._publicKeyPem, default, out _);

            Assert.That(status, Is.EqualTo(SecurityIntegrityStatus.Ok));
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    /// <summary>Verifies a library with another version of the interface isn't used.</summary>
    [Test]
    [Platform("Linux")]
    public void NativeSecurityBridge_Create_RejectsAnotherInterfaceVersion()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-native-abi-");
        try
        {
            var path = BuildStubLibrary(tempDir.FullName, abiVersion: 3);
            using var fallback = NativeSecurityBridge.Create(path);

            Assert.That(fallback.IsNativeLoaded, Is.False);
            Assert.Throws<EntryPointNotFoundException>(() => NativeSecurityBridge.Create(path, requireNative: true));
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    /// <summary>
    /// Verifies the real library in a new process, where the signed list is its first use: in this process another test
    /// may have started its runtime before. The process also releases it and loads it again.
    /// </summary>
    [Test]
    public void NativeSecurityBridge_InANewProcess_ChecksTheSignedListFirst()
    {
        var nativeLib = FindPublishedNativeLibrary();
        if (nativeLib is null)
        {
            Assert.Ignore("The native library isn't published on this computer.");
        }

        var tempDir = Directory.CreateTempSubdirectory("hnmo-native-process-");
        try
        {
            var manifest = this.BuildManifestBytes(HnmoBuildStamp.Stamp, new Dictionary<string, byte[]> { ["server/a.txt"] = [1], ["server/b.txt"] = [2] });
            string Write(string name, byte[] bytes)
            {
                var path = Path.Combine(tempDir.FullName, name);
                File.WriteAllBytes(path, bytes);
                return path;
            }

            var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var probe = Path.GetFullPath(Path.Combine(baseDirectory, "..", "..", "..", "HNMO.FolderProbe", "bin", Path.GetFileName(baseDirectory), "HNMO.FolderProbe.dll"));
            var info = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var argument in new[] { probe, "native-first-call", nativeLib, Write("list.json", manifest), Write("list.sig", this.SignBytes(manifest)), Write("key.pem", this._publicKeyPem) })
            {
                info.ArgumentList.Add(argument);
            }

            using var process = System.Diagnostics.Process.Start(info)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            Assert.Multiple(() =>
            {
                Assert.That(process.ExitCode, Is.Zero, "The library ended the process.");
                Assert.That(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Is.EqualTo(Enumerable.Repeat("Ok,2", 5)));
            });
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    private static string BuildStubLibrary(string directory, int abiVersion)
    {
        var source = Path.Combine(directory, "stub.c");
        var library = Path.Combine(directory, "libHNMO.Security.Native.so");
        File.WriteAllText(
            source,
            $$"""
            static int asked;
            int hnmo_security_abi_version(void) { asked = 1; return {{abiVersion}}; }
            int hnmo_verify_manifest_v1(void) { return asked ? 0 : 3; }
            int hnmo_verify_ed25519_pem(void) { return 1; }
            int hnmo_validate_build_stamp(void) { return 1; }
            int hnmo_validate_license_json(void) { return 1; }
            """);
        try
        {
            using var compiler = System.Diagnostics.Process.Start("cc", ["-shared", "-fPIC", "-o", library, source]);
            compiler.WaitForExit();
            Assert.That(compiler.ExitCode, Is.Zero, "The stub library didn't compile.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Ignore("No C compiler on this computer.");
        }

        return library;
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
