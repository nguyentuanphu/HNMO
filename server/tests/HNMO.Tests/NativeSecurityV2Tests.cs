// <copyright file="NativeSecurityV2Tests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HNMO.Integrity;
using HNMO.Security.Core;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// The rules for the limits of a server (<see cref="EntitlementRules"/>), and that the native library gives the same answers.
/// </summary>
/// <remarks>
/// The comparison with the library runs when <c>HNMO_TEST_NATIVE_LIBRARY</c> names a library which was built with the throwaway key
/// in <c>HNMO_TEST_NATIVE_KEY</c> (a private key, PEM). With <c>HNMO_TEST_NATIVE_REQUIRED=1</c> a missing library is a failure.
/// </remarks>
[TestFixture]
public class NativeSecurityV2Tests
{
    private const string Here = "0123456789abcdef";
    private const string Elsewhere = "fedcba9876543210";
    private static readonly DateOnly Today = new(2026, 12, 23);

    private readonly Ed25519PrivateKeyParameters _key = new(new SecureRandom());
    private readonly Ed25519PrivateKeyParameters _otherKey = new(new SecureRandom());
    private string _folder = null!;

    /// <summary>Makes a folder.</summary>
    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-ent-").FullName;

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, true);

    /// <summary>All cases with their expected reason, limit and folders.</summary>
    /// <returns>The cases.</returns>
    public static IEnumerable<TestCaseData> Cases()
    {
        foreach (var season in new[] { "s6", "s9", "arena", "classic" })
        {
            yield return Case($"licensed {season}", EntitlementReason.Licensed, 50, 2, q => q with { Season = season });
            yield return Case($"no licence {season}", EntitlementReason.NoLicence, 10, 1, q => q with { Season = season }, licence: null);
        }

        yield return Case("empty licence", EntitlementReason.NoLicence, 10, 1, licence: string.Empty);
        yield return Case("no licence, changed files", EntitlementReason.PackageChanged, 10, 1, q => q with { Package = SecurityIntegrityStatus.FileMismatch }, licence: null);
        yield return Case("free licence", EntitlementReason.Licensed, 10, 1, licence: """{"maxPlayers":10,"machine":"0123456789abcdef"}""", isPaid: false);
        yield return Case("folders only", EntitlementReason.Licensed, 10, 3, licence: """{"maxPlayers":10,"folders":3}""");
        yield return Case("season included", EntitlementReason.Licensed, 50, 1, q => q with { Season = "arena" }, licence: """{"maxPlayers":50,"seasons":["s6","arena"]}""");
        yield return Case("season not included", EntitlementReason.OtherSeason, 10, 1, q => q with { Season = "classic" }, licence: """{"maxPlayers":50,"seasons":["s6","arena"]}""", isPaid: false);
        yield return Case("last day", EntitlementReason.Licensed, 50, 1, licence: """{"maxPlayers":50,"expires":"2026-12-23"}""");
        yield return Case("ended", EntitlementReason.LicenceExpired, 10, 1, licence: """{"maxPlayers":50,"expires":"2026-12-22"}""", isPaid: false);
        yield return Case("no players", EntitlementReason.LicenceUnreadable, 10, 1, licence: """{"maxPlayers":0}""", isPaid: false);
        yield return Case("not a licence", EntitlementReason.LicenceUnreadable, 10, 1, licence: "[]", isPaid: false);
        yield return Case("other computer", EntitlementReason.OtherComputer, 10, 1, q => q with { MachineId = Elsewhere }, isPaid: false);
        yield return Case("other computer, kept", EntitlementReason.Licensed, 50, 2, q => q with { MachineId = Elsewhere, KeepsPlanOnNewComputer = true });
        yield return Case("other computer, kept, ended", EntitlementReason.LicenceExpired, 10, 1, q => q with { MachineId = Elsewhere, KeepsPlanOnNewComputer = true, Today = new(2028, 1, 1) }, isPaid: false);
        yield return Case("earlier id", EntitlementReason.Licensed, 50, 2, q => q with { MachineId = Elsewhere, LegacyMachineId = Here });
        yield return Case("earlier id retired", EntitlementReason.OtherComputer, 10, 1, q => q with { MachineId = Elsewhere, LegacyMachineId = Here, IsLegacyRetired = true }, isPaid: false);
        yield return Case("withdrawn", EntitlementReason.Withdrawn, 10, 1, q => q with { IsWithdrawn = true }, isPaid: false);
        yield return Case("not confirmed", EntitlementReason.NotConfirmed, 10, 1, q => q with { IsConfirmationOverdue = true });
        yield return Case("developer's build", EntitlementReason.Licensed, 50, 2, q => q with { Package = SecurityIntegrityStatus.Unsigned });
        yield return Case("list not genuine", EntitlementReason.PackageChanged, 10, 1, q => q with { Package = SecurityIntegrityStatus.SignatureInvalid });
        yield return Case("list unreadable", EntitlementReason.PackageChanged, 10, 1, q => q with { Package = SecurityIntegrityStatus.ManifestInvalid });
        yield return Case("changed files", EntitlementReason.PackageChanged, 10, 1, q => q with { Package = SecurityIntegrityStatus.FileMismatch });
    }

    /// <summary>Each case gives its limits, in this program and the same ones in the library.</summary>
    /// <param name="change">What is different from a licensed server.</param>
    /// <param name="licence">The licence; <c>null</c>: none.</param>
    /// <param name="reason">The reason expected.</param>
    /// <param name="players">The players expected.</param>
    /// <param name="folders">The folders expected.</param>
    /// <param name="isPaid">Whether a paid plan is expected.</param>
    [TestCaseSource(nameof(Cases))]
    public void Limits(Func<EntitlementQuery, EntitlementQuery> change, string? licence, EntitlementReason reason, int players, int folders, bool isPaid)
    {
        var expected = new EntitlementAnswer(reason, players, folders, isPaid);
        Assert.That(this.Evaluate(change(Query(Sign(licence, this._key)))), Is.EqualTo(expected));

        using var native = OpenLibrary(out var testKey);
        if (native is not null)
        {
            var query = change(Query(Sign(licence, testKey!)));
            Assert.That(native.Evaluate(query), Is.EqualTo(expected), "native library");
            var full = native.Admit(query, players);
            var room = native.Admit(query, players - 1);
            Assert.That((full!.Value.IsAdmitted, room!.Value.IsAdmitted, room.Value.Limits), Is.EqualTo((false, true, expected)));
        }
    }

    /// <summary>A licence signed by somebody else isn't one; each of the three keys is accepted.</summary>
    [Test]
    public void OnlyTheKeysBuiltInCount()
    {
        Assert.Multiple(() =>
        {
            Assert.That(this.Evaluate(Query(Sign(Paid, this._otherKey))).Reason, Is.EqualTo(EntitlementReason.LicenceNotGenuine));
            Assert.That(EntitlementRules.Evaluate(Query(Sign(Paid, this._key))).Reason, Is.EqualTo(EntitlementReason.LicenceNotGenuine), "with the real keys");
            for (var position = 0; position < 3; position++)
            {
                var keys = Enumerable.Range(0, 3).Select(i => Pem(i == position ? this._key : new Ed25519PrivateKeyParameters(new SecureRandom()))).ToArray();
                Assert.That(EntitlementRules.Evaluate(Query(Sign(Paid, this._key)), keys, []).IsLicensed, Is.True, $"key {position}");
            }
        });

        using var native = OpenLibrary(out _);
        if (native is not null)
        {
            Assert.That(native.Evaluate(Query(Sign(Paid, this._otherKey)))!.Reason, Is.EqualTo(EntitlementReason.LicenceNotGenuine));
        }
    }

    /// <summary>The keys of the rules are the same as those of the rest of the program.</summary>
    [Test]
    public void KeysAreTheProgramsKeys()
    {
        Assert.That(SecurityKeys.Package, Is.EqualTo(IntegrityVerifier.LoadEmbeddedPublicKeyPem()));
        Assert.That(SecurityKeys.Licences, Is.EqualTo(new[] { IntegrityVerifier.LoadEmbeddedPublicKeyPem(), IntegrityVerifier.LoadEmbeddedLicenceKeyPem(), IntegrityVerifier.LoadEmbeddedLegacyBuildKeyPem() }));
        Assert.That(SecurityKeys.Documents, Is.EqualTo(new[] { IntegrityVerifier.LoadEmbeddedLicenceKeyPem() }));
    }

    /// <summary>A licence in the hub's signed list is withdrawn; a list which isn't genuine or can't be read changes nothing.</summary>
    [Test]
    public void ListOfWithdrawnLicences()
    {
        const string list = """{"v":1,"revision":4,"issued":"2026-12-20T00:00:00Z","withdrawn":["lic-7","LIC-8"]}""";
        EntitlementReason With(byte[]? withdrawals, string id = "lic-8")
            => this.Evaluate(Query(Sign($$"""{"maxPlayers":50,"id":"{{id}}"}""", this._key)) with { WithdrawalList = withdrawals }).Reason;

        var genuine = SignDocument("HNMO-LICENCE-WITHDRAWN-V1\n", list, this._key);
        Assert.Multiple(() =>
        {
            Assert.That(With(null), Is.EqualTo(EntitlementReason.Licensed));
            Assert.That(With(genuine), Is.EqualTo(EntitlementReason.Withdrawn));
            Assert.That(With(genuine, "lic-9"), Is.EqualTo(EntitlementReason.Licensed));
            Assert.That(With(SignDocument("HNMO-LICENCE-WITHDRAWN-V1\n", list, this._otherKey)), Is.EqualTo(EntitlementReason.Licensed), "signed by somebody else");
            Assert.That(With(SignDocument("HNMO-DOWNLOAD-MARK-V1\n", list, this._key)), Is.EqualTo(EntitlementReason.Licensed), "another kind of document");
            Assert.That(With("{"u8.ToArray()), Is.EqualTo(EntitlementReason.Licensed), "unreadable");
            Assert.That(SignedHubDocument.TryReadWithdrawals(genuine, [Pem(this._key)], out var revision, out var ids), Is.True);
            Assert.That(revision, Is.EqualTo(4));
            Assert.That(ids, Has.Count.EqualTo(2));
            foreach (var wrong in new[] { "[]", "{}", """{"v":2,"revision":1,"withdrawn":[]}""", """{"v":1,"revision":0,"withdrawn":[]}""", """{"v":1,"revision":1}""", """{"v":"1","revision":1,"withdrawn":[]}""", "no json" })
            {
                Assert.That(SignedHubDocument.TryReadWithdrawals(SignDocument("HNMO-LICENCE-WITHDRAWN-V1\n", wrong, this._key), [Pem(this._key)], out _, out _), Is.False, wrong);
            }
        });

        using var native = OpenLibrary(out var testKey);
        if (native is not null)
        {
            var document = SignDocument("HNMO-LICENCE-WITHDRAWN-V1\n", list, testKey!);
            var query = Query(Sign("""{"maxPlayers":50,"id":"lic-8"}""", testKey!)) with { WithdrawalList = document };
            Assert.That(native.Evaluate(query)!.Reason, Is.EqualTo(EntitlementReason.Withdrawn));
            Assert.That(Encoding.UTF8.GetString(native.OpenWithdrawalList(document)!), Is.EqualTo(list));
            Assert.That(native.OpenDownloadNote(document), Is.Null);
            Assert.That(native.OpenWithdrawalList([]), Is.Null);
        }
    }

    /// <summary>The program files are read and compared with their signed list.</summary>
    [Test]
    public void FilesOfThePackage()
    {
        using var native = OpenLibrary(out var testKey);
        var signer = testKey ?? this._key;
        var file = Path.Combine(this._folder, "server", "HNMO.Startup.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "program");
        var listFile = Path.Combine(this._folder, SecurityManifestVerifier.ManifestFileName);
        var signatureFile = Path.Combine(this._folder, SecurityManifestVerifier.SignatureFileName);
        var hash = Convert.ToHexString(SHA256.HashData("program"u8)).ToLowerInvariant();
        var list = Encoding.UTF8.GetBytes($$"""{"buildStamp":"test","files":[{"path":"server/HNMO.Startup.dll","sha256":"{{hash}}"}]}""");

        void Expect(SecurityIntegrityStatus expected, string why)
        {
            Assert.That(PackageCheck.Check(this._folder, this._folder, Pem(signer)), Is.EqualTo(expected), why);
            if (native is not null)
            {
                Assert.That(native.CheckPackage(this._folder, this._folder), Is.EqualTo(expected), "native: " + why);
                var answer = native.Evaluate(Query(Sign(Paid, signer)), this._folder, this._folder);
                Assert.That(answer!.IsLicensed, Is.EqualTo(expected is SecurityIntegrityStatus.Ok or SecurityIntegrityStatus.Unsigned), "native limits: " + why);
            }
        }

        Expect(SecurityIntegrityStatus.Unsigned, "no list");
        File.WriteAllBytes(listFile, list);
        Expect(SecurityIntegrityStatus.Unsigned, "no signature");
        File.WriteAllText(signatureFile, "?");
        Expect(SecurityIntegrityStatus.SignatureInvalid, "damaged signature");
        File.WriteAllText(signatureFile, Convert.ToBase64String(SignBytes(list, this._otherKey)) + "\n");
        Expect(SecurityIntegrityStatus.SignatureInvalid, "signed by somebody else");
        File.WriteAllText(signatureFile, Convert.ToBase64String(SignBytes(list, signer)) + "\n");
        Expect(SecurityIntegrityStatus.Ok, "genuine");
        File.WriteAllText(file, "changed");
        Expect(SecurityIntegrityStatus.FileMismatch, "changed");
        File.Delete(file);
        Expect(SecurityIntegrityStatus.FileMismatch, "missing");
        File.WriteAllText(file, "program");
        Expect(SecurityIntegrityStatus.Ok, "put back");
    }

    /// <summary>A file another program holds is no change: nothing is thrown at the server, and a file which did change is still found.</summary>
    [Test]
    public void HeldFilesAreNoChange()
    {
        using var native = OpenLibrary(out var testKey);
        var signer = testKey ?? this._key;
        var held = Path.Combine(this._folder, "held.html");
        var other = Path.Combine(this._folder, "other.html");
        File.WriteAllText(held, "program");
        File.WriteAllText(other, "program");
        var hash = Convert.ToHexString(SHA256.HashData("program"u8)).ToLowerInvariant();
        var list = Encoding.UTF8.GetBytes($$"""{"buildStamp":"test","files":[{"path":"held.html","sha256":"{{hash}}","role":"credit"},{"path":"other.html","sha256":"{{hash}}"}]}""");
        var listFile = Path.Combine(this._folder, SecurityManifestVerifier.ManifestFileName);
        File.WriteAllBytes(listFile, list);
        File.WriteAllText(Path.Combine(this._folder, SecurityManifestVerifier.SignatureFileName), Convert.ToBase64String(SignBytes(list, signer)));

        IntegrityResult Look() => IntegrityVerifier.VerifyFolder(this._folder, this._folder, Pem(signer));

        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = Look();
            Assert.That((result.Status, result.IsIncomplete), Is.EqualTo((IntegrityStatus.Ok, true)));
            Assert.That(result.UnreadableFiles, Is.EqualTo(new[] { "held.html" }));
            Assert.Throws<IOException>(() => PackageCheck.Check(this._folder, this._folder, Pem(signer)));
            Assert.That(native?.CheckPackage(this._folder, this._folder), Is.Null, "the library has no answer either");

            File.WriteAllText(other, "changed");
            Assert.That(Look().MismatchedFiles, Is.EqualTo(new[] { "other.html (changed)" }));
            Assert.That(PackageCheck.Check(this._folder, this._folder, Pem(signer)), Is.EqualTo(SecurityIntegrityStatus.FileMismatch));
            File.WriteAllText(other, "program");
        }

        using (new FileStream(listFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(Look().IsIncomplete, Is.True, "the list itself");
        }

        var free = Look();
        Assert.That((free.Status, free.IsIncomplete), Is.EqualTo((IntegrityStatus.Ok, false)));
    }

    /// <summary>The stricter of two answers counts, whichever comes first.</summary>
    [Test]
    public void StricterAnswerCounts()
    {
        var licensed = new EntitlementAnswer(EntitlementReason.Licensed, 50, 2, true);
        var free = EntitlementAnswer.Free(EntitlementReason.PackageChanged);
        var small = new EntitlementAnswer(EntitlementReason.Licensed, 10, 3, false);
        Assert.Multiple(() =>
        {
            Assert.That(licensed.Strictest(free), Is.EqualTo(free with { HasPaidPlan = true }));
            Assert.That(free.Strictest(licensed), Is.EqualTo(free with { HasPaidPlan = true }));
            Assert.That(small.Strictest(free).Reason, Is.EqualTo(EntitlementReason.PackageChanged), "same limit, but not in force");
            Assert.That(licensed.Strictest(small), Is.EqualTo(new EntitlementAnswer(EntitlementReason.Licensed, 10, 2, true)));
            Assert.That(licensed.Strictest(licensed), Is.EqualTo(licensed));
        });
    }

    /// <summary>A question the library can't read gives no answer; it never ends the program.</summary>
    [Test]
    public void UnreadableQuestions()
    {
        foreach (var text in new[] { string.Empty, "{", "[]", "{}", "\"x\"", """{"package":99,"today":"2026-12-23"}""" })
        {
            Assert.That(EntitlementWire.TryReadQuery(Encoding.UTF8.GetBytes(text), out _, out _), Is.False, text);
        }

        var whole = Encoding.UTF8.GetString(EntitlementWire.WriteQuery(Query(null), othersInGame: 3));
        Assert.That(EntitlementWire.TryReadQuery(Encoding.UTF8.GetBytes(whole), out var query, out var others), Is.True);
        Assert.That((query, others), Is.EqualTo((Query(null), 3)));
        Assert.That(EntitlementWire.TryReadQuery(Encoding.UTF8.GetBytes(whole.Replace("\"withdrawn\":false", "\"withdrawn\":\"no\"")), out _, out _), Is.False);
        Assert.That(EntitlementWire.TryReadQuery(Encoding.UTF8.GetBytes(whole.Replace("{\"licence\"", "{\"later\":1,\"licence\"")), out _, out _), Is.True, "a field of a later version");
        Assert.That(EntitlementRules.Admit(Query(null), -1).IsAdmitted, Is.False);
    }

    /// <summary>The library belongs to the program's own architecture and is expected only where the package brought it.</summary>
    [Test]
    public void WhereTheLibraryIsExpected()
    {
        Assert.Multiple(() =>
        {
            Assert.That(NativeRequirement.RidOf("win", Architecture.X64), Is.EqualTo("win-x64"));
            Assert.That(NativeRequirement.RidOf("osx", Architecture.Arm64), Is.EqualTo("osx-arm64"));
            Assert.That(NativeRequirement.CurrentRid, Does.EndWith(RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()));
            Assert.That(NativeRequirement.IsRequired("win-x64+linux-x64", "linux-x64"), Is.True);
            Assert.That(NativeRequirement.IsRequired("win-x64+linux-x64", "linux-arm64"), Is.False);
            Assert.That(NativeRequirement.IsRequired(string.Empty, "win-x64"), Is.False);
            Assert.That(NativeRequirement.IsRequiredHere, Is.False, "this build brings none");
            Assert.That(NativeSecurityBridge.GetDefaultCandidatePaths(), Has.Some.Contains(Path.Combine("runtimes", NativeRequirement.CurrentRid, "native")));
        });
    }

    /// <summary>Without the library the program works out the same itself.</summary>
    [Test]
    public void WithoutTheLibrary()
    {
        using var bridge = NativeSecurityBridge.Create(Path.Combine(this._folder, "missing"));
        Assert.Multiple(() =>
        {
            Assert.That(bridge.HasEntitlementRules, Is.False);
            Assert.That(bridge.Evaluate(Query(null)), Is.EqualTo(EntitlementAnswer.Free(EntitlementReason.NoLicence)));
            Assert.That(bridge.Admit(Query(null), 9)!.Value.IsAdmitted, Is.True);
            Assert.That(bridge.Admit(Query(null), 10)!.Value.IsAdmitted, Is.False);
            Assert.That(bridge.CheckPackage(this._folder, this._folder), Is.EqualTo(SecurityIntegrityStatus.Unsigned));
            Assert.That(bridge.OpenWithdrawalList("{}"u8), Is.Null);
        });
    }

    private const string Paid = """{"licensee":"Host","maxPlayers":50,"folders":2,"expires":"2027-12-31","machine":"0123456789abcdef","id":"lic-1"}""";

    private static TestCaseData Case(string name, EntitlementReason reason, int players, int folders, Func<EntitlementQuery, EntitlementQuery>? change = null, string? licence = Paid, bool? isPaid = null)
        => new TestCaseData(change ?? (q => q), licence, reason, players, folders, isPaid ?? licence is { Length: > 0 }).SetArgDisplayNames(name);

    private static EntitlementQuery Query(byte[]? licence) => new() { Licence = licence, MachineId = Here, Today = Today };

    private static byte[]? Sign(string? payload, Ed25519PrivateKeyParameters key)
        => payload is null ? null : payload.Length == 0 ? [] : SignDocument(string.Empty, payload, key);

    private static byte[] SignDocument(string kind, string payload, Ed25519PrivateKeyParameters key)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        return Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"payload":"{{Convert.ToBase64String(bytes)}}","signature":"{{Convert.ToBase64String(SignBytes([.. Encoding.UTF8.GetBytes(kind), .. bytes], key))}}"}"""));
    }

    private static byte[] SignBytes(byte[] bytes, Ed25519PrivateKeyParameters key)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(bytes, 0, bytes.Length);
        return signer.GenerateSignature();
    }

    private static byte[] Pem(Ed25519PrivateKeyParameters key)
    {
        using var writer = new StringWriter();
        using var pem = new PemWriter(writer);
        pem.WriteObject(key.GeneratePublicKey());
        return Encoding.UTF8.GetBytes(writer.ToString());
    }

    private static NativeSecurityBridge? OpenLibrary(out Ed25519PrivateKeyParameters? key)
    {
        key = null;
        if (Environment.GetEnvironmentVariable("HNMO_TEST_NATIVE_LIBRARY") is not { Length: > 0 } library
            || Environment.GetEnvironmentVariable("HNMO_TEST_NATIVE_KEY") is not { Length: > 0 } keyFile)
        {
            Assert.That(Environment.GetEnvironmentVariable("HNMO_TEST_NATIVE_REQUIRED"), Is.Not.EqualTo("1"), "The native library is required for this run, but not given.");
            return null;
        }

        using var reader = new PemReader(new StreamReader(keyFile));
        key = (Ed25519PrivateKeyParameters)reader.ReadObject();
        var bridge = NativeSecurityBridge.Create(library, requireNative: true);
        Assert.That(bridge.HasEntitlementRules, Is.True);
        return bridge;
    }

    private EntitlementAnswer Evaluate(EntitlementQuery query) => EntitlementRules.Evaluate(query, [Pem(this._key)], [Pem(this._key)]);
}
