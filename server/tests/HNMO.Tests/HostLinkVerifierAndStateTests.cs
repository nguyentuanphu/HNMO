// <copyright file="HostLinkVerifierAndStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first tests for offline HNMO Hub host-link receipt verification (<see cref="HostLinkVerifier"/>)
/// and <see cref="DeveloperHub"/> / <see cref="DeveloperHubState"/> persistence.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostLinkVerifierAndStateTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousLegacyMachine = string.Empty;
    private string _previousFolder = string.Empty;
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private byte[] _otherPublicKeyPem = null!;

    /// <summary>Initializes an isolated temp folder, Ed25519 keypairs, and DeveloperHub state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-host-link-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "0123456789abcdef";
        this._previousLegacyMachine = DeveloperHub.LegacyMachineId;
        DeveloperHub.LegacyMachineId = "fedcba9876543210";
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder0011223344";
        DeveloperHub.ResetMemoryState();

        this._keyPair = GenerateKeyPair();
        this._publicKeyPem = ExportPublicKeyPem(this._keyPair.Public);
        this._otherPublicKeyPem = ExportPublicKeyPem(GenerateKeyPair().Public);
    }

    /// <summary>Restores global state and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.LegacyMachineId = this._previousLegacyMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Valid signed receipt verifies offline with exact domain separation, machine, and folder.</summary>
    [Test]
    public void ValidSignedReceiptVerifiesOffline()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var (payload, signature) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_google_01",
            ["maskedEmail"] = "ho***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["legacyMachine"] = "fedcba9876543210",
            ["folder"] = "folder0011223344",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var result = HostLinkVerifier.VerifyWithTestKey(
            payload,
            signature,
            keyId: "key-1",
            machineId: "0123456789abcdef",
            legacyMachineId: "fedcba9876543210",
            folderCode: "folder0011223344",
            nowUtc: now,
            overridePublicKeyPem: this._publicKeyPem);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True, result.Reason);
            Assert.That(result.Status, Is.EqualTo(HostLinkValidationStatus.Valid));
            Assert.That(result.Claims, Is.Not.Null);
            Assert.That(result.Claims!.AccountId, Is.EqualTo("acc_google_01"));
            Assert.That(result.Claims.MaskedEmail, Is.EqualTo("ho***@gmail.com"));
            Assert.That(result.Claims.AuthMethods, Is.EqualTo(new[] { "google" }));
            Assert.That(result.Claims.UnlimitedSeasons, Is.True);
            Assert.That(result.Claims.Revision, Is.EqualTo(1));
        });
    }

    /// <summary>Tampered payload, wrong key, or missing/wrong domain prefix must be rejected.</summary>
    [Test]
    public void TamperedSignatureWrongKeyOrWrongDomainFails()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var claims = new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_1",
            ["maskedEmail"] = "a***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["legacyMachine"] = null,
            ["folder"] = null,
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        };

        var (payload, sig) = this.SignReceipt(claims);

        // Tamper payload bytes (flip email without re-signing).
        var rawPayload = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
        var tamperedPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawPayload.Replace("a***@gmail.com", "b***@gmail.com", StringComparison.Ordinal)));
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(tamperedPayload, sig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.InvalidSignature));

        // Wrong public key.
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: this._otherPublicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.InvalidSignature));

        // Missing domain prefix (raw payload signed directly).
        var (_, noDomainSig) = this.SignReceipt(claims, domainPrefix: string.Empty);
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, noDomainSig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.InvalidSignature));

        // Wrong domain prefix.
        var (_, wrongDomainSig) = this.SignReceipt(claims, domainPrefix: "HNMO-FEATURE-POLICY-V1\n");
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, wrongDomainSig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
    }

    /// <summary>Machine mismatch fails while legacy machine fallback succeeds.</summary>
    [Test]
    public void MachineMismatchAndLegacyFallbackAreEnforced()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var (payload, sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_m",
            ["maskedEmail"] = "m***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "old-legacy-id",
            ["legacyMachine"] = "alt-legacy-id",
            ["folder"] = null,
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "completely-other-machine", legacyMachineId: "other-legacy", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.MachineMismatch));

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "new-machine-id", legacyMachineId: "old-legacy-id", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).IsValid,
            Is.True);

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "alt-legacy-id", legacyMachineId: null, nowUtc: now, overridePublicKeyPem: this._publicKeyPem).IsValid,
            Is.True);
    }

    /// <summary>
    /// Receipt bound to a different folder on the SAME machine remains valid offline with a soft warning
    /// (<see cref="HostLinkValidationResult.FolderMismatchWarning"/>) rather than hard-locking the host,
    /// while machine mismatch still fails closed.
    /// </summary>
    [Test]
    public void SameMachineFolderDifferenceWarnsSoftlyWithoutLockingWhileWildcardAndMatchingSucceed()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var (boundPayload, boundSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["authMethod"] = "account",
            ["purpose"] = "account",
            ["accountId"] = "acc_f",
            ["maskedEmail"] = "f***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "m1",
            ["legacyMachine"] = null,
            ["folder"] = "folder-A",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var diffFolder = HostLinkVerifier.VerifyWithTestKey(boundPayload, boundSig, null, "m1", folderCode: "folder-B", nowUtc: now, overridePublicKeyPem: this._publicKeyPem);
        Assert.Multiple(() =>
        {
            Assert.That(diffFolder.IsValid, Is.True);
            Assert.That(diffFolder.FolderMismatchWarning, Is.True);
            Assert.That(diffFolder.Claims?.AuthMethod, Is.EqualTo("account"));
            Assert.That(diffFolder.Claims?.Purpose, Is.EqualTo("account"));
        });

        var exactFolder = HostLinkVerifier.VerifyWithTestKey(boundPayload, boundSig, null, "m1", folderCode: "folder-A", nowUtc: now, overridePublicKeyPem: this._publicKeyPem);
        Assert.Multiple(() =>
        {
            Assert.That(exactFolder.IsValid, Is.True);
            Assert.That(exactFolder.FolderMismatchWarning, Is.False);
        });

        var wildcardFolder = HostLinkVerifier.VerifyWithTestKey(boundPayload, boundSig, null, "m1", folderCode: null, nowUtc: now, overridePublicKeyPem: this._publicKeyPem);
        Assert.Multiple(() =>
        {
            Assert.That(wildcardFolder.IsValid, Is.True);
            Assert.That(wildcardFolder.FolderMismatchWarning, Is.False);
        });

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(boundPayload, boundSig, null, "different-machine", folderCode: "folder-A", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.MachineMismatch));
    }

    /// <summary>Invalid claims (version, issuer, unlimitedSeasons, empty accountId), stale revision, and clock rollback fail.</summary>
    [Test]
    public void InvalidClaimsAndAntiRollbackAreRejected()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);

        var (badVerPayload, badVerSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 2,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(badVerPayload, badVerSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.UnsupportedVersion));

        var (badIssPayload, badIssSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "evil-hub",
            ["accountId"] = "acc",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(badIssPayload, badIssSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.InvalidIssuer));

        var (falseSeasonsPayload, falseSeasonsSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = false,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(falseSeasonsPayload, falseSeasonsSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        var (validPayload, validSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc",
            ["machine"] = "m1",
            ["rev"] = 2,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(validPayload, validSig, null, "m1", nowUtc: now, persistedMinRevision: 3, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.StaleRevision));

        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(validPayload, validSig, null, "m1", nowUtc: now.AddMinutes(-15), persistedClockHighWaterUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClockRollback));
    }

    /// <summary>
    /// <see cref="DeveloperHub"/> persists <see cref="DeveloperHubState.HostAccountLink"/> and token atomically,
    /// verifies offline via <see cref="DeveloperHub.IsHostLinkedToHub"/>, never leaks token in DTOs, and clears cleanly.
    /// </summary>
    [Test]
    public void DeveloperHubPersistenceRoundTripOfflineVerifyAndClearWorkAtomically()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        DeveloperHub.ChangeState(s =>
        {
            s.HostName = "My Server";
            s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = now.UtcDateTime };
        });

        var (payload, sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_persist",
            ["maskedEmail"] = "pe***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["legacyMachine"] = "fedcba9876543210",
            ["folder"] = "folder0011223344",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var savedOk = HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            DeveloperHub.StateFile!,
            payload,
            sig,
            "kid-1",
            "secret-account-token-never-shown",
            "0123456789abcdef",
            null,
            "folder0011223344",
            now,
            this._publicKeyPem,
            out var saved);
        Assert.That(savedOk && saved.IsValid, Is.True, saved.Reason);

        var status = HostAccountLinkStore.ReadStatusWithTestKey(DeveloperHub.StateFile!, "0123456789abcdef", null, "folder0011223344", now.AddHours(1), this._publicKeyPem);
        Assert.Multiple(() =>
        {
            Assert.That(status.IsLinked, Is.True, status.Reason);
            Assert.That(status.MaskedEmail, Is.EqualTo("pe***@gmail.com"));
            Assert.That(status.AccountId, Is.EqualTo("acc_persist"));
            Assert.That(status.AuthMethods, Is.EqualTo(new[] { "google" }));
            Assert.That(status.LinkedAtUtc, Is.EqualTo(now));
        });

        var serializedStatus = JsonSerializer.Serialize(status);
        Assert.That(serializedStatus, Does.Not.Contain("secret-account-token-never-shown"));

        var state = DeveloperHub.ReadState();
        Assert.That(state.HostName, Is.EqualTo("My Server"));
        Assert.That(state.FolderLimits?.Enforce, Is.True);
        Assert.That(state.HostAccountLink?.ClockHighWaterUtc, Is.EqualTo(now));
        Assert.That(state.HostAccountLink?.ExpiresAtUtc, Is.EqualTo(now.AddDays(30)));
        Assert.That(state.HostAccountLink?.PinnedPublicKeyPem, Is.Null);
        Assert.That(state.HostAccountToken, Is.EqualTo("secret-account-token-never-shown"));

        // A refusal is about the sign-in kept before: it stays while only the link is renewed, and goes with a new one or the link.
        // The licence, which waits a day after a refusal, is asked for at once after a new sign-in, but not after every renewal.
        var nextDay = now.UtcDateTime.AddDays(1);
        void Refuse() => DeveloperHub.ChangeState(s => (s.HostAccountRefusedUtc, s.GivenLicenceNextUtc) = (now.UtcDateTime, nextDay));
        bool Save(string? token) => HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            DeveloperHub.StateFile!, payload, sig, "kid-1", token, "0123456789abcdef", null, "folder0011223344", now, this._publicKeyPem, out _);
        Refuse();
        Assert.That(Save(null), Is.True);
        Assert.That((DeveloperHub.ReadState().HostAccountToken, DeveloperHub.ReadState().HostAccountRefusedUtc), Is.EqualTo(("secret-account-token-never-shown", (DateTime?)now.UtcDateTime)));
        Assert.That(DeveloperHub.ReadState().GivenLicenceNextUtc, Is.EqualTo(nextDay));
        Assert.That(Save("new-token"), Is.True);
        Assert.That(DeveloperHub.ReadState().GivenLicenceNextUtc, Is.Null);
        DeveloperHub.ChangeState(s => s.GivenLicenceNextUtc = nextDay);
        Assert.That(Save("new-token"), Is.True);
        Assert.That(DeveloperHub.ReadState().GivenLicenceNextUtc, Is.EqualTo(nextDay), "only renewed");
        Refuse();
        DeveloperHub.ChangeState(s => DeveloperHub.TakeSignIn(s, "new-token"));
        Assert.That((DeveloperHub.ReadState().GivenLicenceNextUtc, DeveloperHub.ReadState().HostAccountRefusedUtc), Is.EqualTo(((DateTime?)null, (DateTime?)null)), "signed in through the admin panel");
        DeveloperHub.ChangeState(s => s.GivenLicenceNextUtc = nextDay);
        Assert.That(Save("new-token"), Is.True);
        Assert.That((DeveloperHub.ReadState().HostAccountToken, DeveloperHub.ReadState().HostAccountRefusedUtc), Is.EqualTo(("new-token", (DateTime?)null)));
        Refuse();
        HostAccountLinkStore.ClearLink(DeveloperHub.StateFile);
        Assert.That(DeveloperHub.ReadState().HostAccountRefusedUtc, Is.Null);
        Assert.That(Save("new-token"), Is.True);
        Refuse();

        // ClearHostAccountLink removes only link + token without disturbing other state.
        DeveloperHub.ClearHostAccountLink();
        var afterClear = HostAccountLinkStore.ReadStatusWithTestKey(DeveloperHub.StateFile!, "0123456789abcdef", null, "folder0011223344", now.AddHours(2), this._publicKeyPem);
        Assert.That(afterClear.IsLinked, Is.False);
        var stateAfter = DeveloperHub.ReadState();
        Assert.That(stateAfter.HostAccountLink, Is.Null);
        Assert.That(stateAfter.HostAccountToken, Is.Null);
        Assert.That(stateAfter.HostAccountRefusedUtc, Is.Null);
        Assert.That(stateAfter.HostName, Is.EqualTo("My Server"));

        Refuse();
        HostAccountLinkStore.RecordRevokedRevisionAndClearLink(DeveloperHub.StateFile, 1);
        Assert.That(DeveloperHub.ReadState().HostAccountRefusedUtc, Is.Null);
    }

    /// <summary>
    /// Host link verification uses the dedicated Hub link key (<see cref="IntegrityVerifier.LoadEmbeddedHubLinkKeyPem"/>),
    /// never the licence or build integrity keys, and fails closed when no Hub link key is embedded.
    /// </summary>
    [Test]
    public void DedicatedHubLinkKeyIsSeparateFromLicenceKeyAndMissingKeyFailsClosed()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var (payload, sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_key_sep",
            ["maskedEmail"] = "k***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["folder"] = null,
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        // When signed with a non-embedded key (or against licence-pub.pem / integrity-pub.pem), verification must fail.
        if (IntegrityVerifier.LoadEmbeddedLicenceKeyPem() is { Length: > 0 } licenceKey)
        {
            Assert.That(
                HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: licenceKey).Status,
                Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
        }

        if (IntegrityVerifier.LoadEmbeddedPublicKeyPem() is { Length: > 0 } integrityKey)
        {
            Assert.That(
                HostLinkVerifier.VerifyWithTestKey(payload, sig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: integrityKey).Status,
                Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
        }

        // Without overridePublicKeyPem, uses LoadEmbeddedHubLinkKeyPem() (never falls back to licence/integrity key).
        var defaultResult = HostLinkVerifier.Verify(payload, sig, null, "0123456789abcdef", nowUtc: now, overridePublicKeyPem: null);
        Assert.That(defaultResult.IsValid, Is.False);
        Assert.That(defaultResult.Status, Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
        Assert.That(IntegrityVerifier.LoadEmbeddedHubLinkKeyPem(), Is.Not.Null);
        Assert.That(IntegrityVerifier.LoadEmbeddedHubLinkKeyPem()!.AsSpan().SequenceEqual(IntegrityVerifier.LoadEmbeddedLicenceKeyPem() ?? []), Is.False);

        // Forged PinnedPublicKeyPem + validly self-signed receipt written directly into save/developer-hub.json MUST be REJECTED.
        var pemText = Encoding.UTF8.GetString(this._publicKeyPem);
        var keyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(this._publicKeyPem)!;
        var refusedPinnedSave = HostAccountLinkStore.TrySaveVerifiedLink(
            DeveloperHub.StateFile!,
            payload,
            sig,
            keyId,
            "tok_p",
            "0123456789abcdef",
            null,
            null,
            now,
            overridePublicKeyPem: null,
            out var saveRes,
            pinnedPublicKeyPem: pemText);
        Assert.That(refusedPinnedSave, Is.False);
        Assert.That(saveRes.Status, Is.EqualTo(HostLinkValidationStatus.InvalidSignature));

        // Even if an attacker injects a forged PinnedPublicKeyPem and valid self-signed receipt directly into developer-hub.json, offline verification fails closed.
        var forgedLink = new HostAccountLinkState
        {
            Payload = payload,
            Signature = sig,
            KeyId = keyId,
            PinnedPublicKeyPem = pemText,
            AccountId = "acc_forged",
            MaskedEmail = "f***@gmail.com",
            AuthMethods = ["google"],
            Machine = "0123456789abcdef",
            Revision = 1,
            IssuedAtUtc = now,
            ExpiresAtUtc = now.AddDays(30),
            LinkedAtUtc = now,
            ClockHighWaterUtc = now,
        };
        DeveloperHub.ChangeState(s => s.HostAccountLink = forgedLink);
        var offlineForgedStatus = HostAccountLinkStore.EvaluateOfflineStatus(
            forgedLink,
            minRevision: 0,
            clockHighWaterUtc: null,
            machineId: "0123456789abcdef",
            legacyMachineId: null,
            folderCode: null,
            nowUtc: now.AddMinutes(10),
            overridePublicKeyPem: null);
        Assert.That(offlineForgedStatus.IsLinked, Is.False);
        Assert.That(DeveloperHub.IsHostLinkedToHub("0123456789abcdef", null, now.AddMinutes(10)).IsLinked, Is.False);
        Assert.That(HostAccountLinkStore.ReadStatus(DeveloperHub.StateFile, "0123456789abcdef", null, null, now.AddMinutes(10)).IsLinked, Is.False);

        Assert.That(
            HostLinkVerifier.TryValidateFetchedPublicKey(pemText, keyId, "hnmo-host-link", "Ed25519", out _, out _, out _),
            Is.True);

        // Enforce strict "one key, one purpose": HostLink MUST refuse admin-auth, empty, or other purpose keys.
        Assert.Multiple(() =>
        {
            Assert.That(HostLinkVerifier.TryValidateFetchedPublicKey(pemText, keyId, "admin", "Ed25519", out _, out _, out _), Is.False);
            Assert.That(HostLinkVerifier.TryValidateFetchedPublicKey(pemText, keyId, null, "Ed25519", out _, out _, out _), Is.False);
            Assert.That(HostLinkVerifier.TryValidateFetchedPublicKey(pemText, keyId, "licence", "Ed25519", out _, out _, out _), Is.False);
        });

        // Symmetrically, AdminAuth endpoint validation MUST accept "admin" ONLY and reject "hnmo-host-link" / empty / colliding keys.
        var adminKeyPemText = Encoding.UTF8.GetString(this._otherPublicKeyPem);
        var adminKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(this._otherPublicKeyPem)!;
        Assert.Multiple(() =>
        {
            Assert.That(HostLinkVerifier.TryValidateFetchedAdminAuthPublicKey(adminKeyPemText, adminKeyId, "admin", "Ed25519", out _, out _, out _), Is.True);
            Assert.That(HostLinkVerifier.TryValidateFetchedAdminAuthPublicKey(adminKeyPemText, adminKeyId, "hnmo-host-link", "Ed25519", out _, out _, out _), Is.False);
            Assert.That(HostLinkVerifier.TryValidateFetchedAdminAuthPublicKey(adminKeyPemText, adminKeyId, null, "Ed25519", out _, out _, out _), Is.False);
            Assert.That(IntegrityVerifier.IsAdminAuthKeyColliding(this._otherPublicKeyPem), Is.False);
        });

        if (IntegrityVerifier.LoadEmbeddedLicenceKeyPem() is { Length: > 0 } licKey)
        {
            Assert.That(
                HostLinkVerifier.TryValidateFetchedPublicKey(Encoding.UTF8.GetString(licKey), null, "hnmo-host-link", "Ed25519", out _, out _, out _),
                Is.False);
            Assert.That(
                HostLinkVerifier.TryValidateFetchedAdminAuthPublicKey(Encoding.UTF8.GetString(licKey), null, "admin", "Ed25519", out _, out _, out _),
                Is.False);
        }
    }

    /// <summary>
    /// Verifies required <c>issuedAtUtc</c>, future issuance tolerance (&gt; +5m), required <c>expiresAtUtc</c>,
    /// 35-day lifetime ceiling, expiration enforcement, PKCE nonce matching, and Release public override refusal.
    /// </summary>
    [Test]
    public void ExpirationFutureIssuedAtNonceAndReleaseOverrideGuardsFailClosed()
    {
        var now = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);

        // Missing issuedAtUtc -> rejected.
        var (noIssuedPayload, noIssuedSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(noIssuedPayload, noIssuedSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        // Future issuedAtUtc (> +5 min) -> rejected.
        var (futureIssuedPayload, futureIssuedSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.AddMinutes(6).ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(futureIssuedPayload, futureIssuedSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        // Missing expiresAtUtc -> rejected.
        var (noExpPayload, noExpSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(noExpPayload, noExpSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        // Excess lifetime (> 35d) -> rejected.
        var (tooLongPayload, tooLongSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(36).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(tooLongPayload, tooLongSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        // Valid receipt with nonce, authMethod, purpose, and expiry -> accepted for both "admin" and "account", rejected for invalid purpose/authMethod or expired/wrong nonce.
        var (expPayload, expSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["authMethod"] = "google-relay",
            ["purpose"] = "admin",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["nonce"] = "nonce-expected-001",
            ["unlimitedSeasons"] = true,
        });
        var adminValid = HostLinkVerifier.VerifyWithTestKey(expPayload, expSig, null, "m1", nowUtc: now.AddDays(29), expectedNonce: "nonce-expected-001", overridePublicKeyPem: this._publicKeyPem);
        Assert.That(adminValid.IsValid, Is.True);
        Assert.That(adminValid.Claims?.Purpose, Is.EqualTo("admin"));
        Assert.That(adminValid.Claims?.AuthMethod, Is.EqualTo("google-relay"));
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(expPayload, expSig, null, "m1", nowUtc: now.AddDays(30), expectedNonce: "nonce-expected-001", overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.Expired));
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(expPayload, expSig, null, "m1", nowUtc: now, expectedNonce: "wrong-nonce", overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        var (badPurposePayload, badPurposeSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["authMethod"] = "google-relay",
            ["purpose"] = "player",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(badPurposePayload, badPurposeSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        var (badAuthMethodPayload, badAuthMethodSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["authMethod"] = "unknown-method",
            ["purpose"] = "account",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostLinkVerifier.VerifyWithTestKey(badAuthMethodPayload, badAuthMethodSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
            Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

#if !DEBUG
        // In Release builds, all public entry points MUST refuse runtime key overrides.
        Assert.Multiple(() =>
        {
            Assert.That(
                HostLinkVerifier.Verify(expPayload, expSig, null, "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
                Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
            Assert.That(
                DeveloperHub.TrySaveHostAccountLink(expPayload, expSig, null, "tok", "m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).Status,
                Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
            Assert.That(
                DeveloperHub.IsHostLinkedToHub("m1", nowUtc: now, overridePublicKeyPem: this._publicKeyPem).IsLinked,
                Is.False);
            Assert.That(
                HostAccountLinkStore.ReadStatus(DeveloperHub.StateFile, "m1", null, null, now, this._publicKeyPem).IsLinked,
                Is.False);
        });
#endif
    }

    private static AsymmetricCipherKeyPair GenerateKeyPair()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return generator.GenerateKeyPair();
    }

    private static byte[] ExportPublicKeyPem(AsymmetricKeyParameter publicKey)
    {
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(publicKey);
        return Encoding.UTF8.GetBytes(writer.ToString());
    }

    /// <summary>
    /// A linked server without internet for months can't renew its receipt. It stays linked and is told that the renewal is
    /// overdue; a receipt of another computer, or one the hub withdrew, doesn't count because of that.
    /// </summary>
    [Test]
    public void AReceiptWhichCouldNotBeRenewedKeepsTheServerLinked()
    {
        var issued = DateTimeOffset.UtcNow.AddDays(-200);
        var (payload, signature) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_t",
            ["machine"] = "m1",
            ["rev"] = 4,
            ["issuedAtUtc"] = issued.ToString("O"),
            ["expiresAtUtc"] = issued.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HostHubLinkStatus Status(string machine, long minRevision, double days) => HostAccountLinkStore.EvaluateOfflineStatusWithTestKey(
            new HostAccountLinkState { Payload = payload, Signature = signature },
            minRevision,
            null,
            machine,
            null,
            null,
            issued.AddDays(days),
            this._publicKeyPem);

        Assert.Multiple(() =>
        {
            Assert.That(Status("m1", 0, 29), Has.Property(nameof(HostHubLinkStatus.IsLinked)).True.And.Property(nameof(HostHubLinkStatus.IsRenewalOverdue)).False);
            Assert.That(Status("m1", 0, 200), Has.Property(nameof(HostHubLinkStatus.IsLinked)).True.And.Property(nameof(HostHubLinkStatus.IsRenewalOverdue)).True);
            Assert.That(Status("m1", 0, 200).AccountId, Is.EqualTo("acc_t"));
            Assert.That(Status("m2", 0, 200).IsLinked, Is.False, "another computer");
            Assert.That(Status("m1", 5, 200).IsLinked, Is.False, "withdrawn by the hub");
        });
    }

    private (string Payload, string Signature) SignReceipt(JsonObject claims, string domainPrefix = "HNMO-HOST-LINK-V1\n")
    {
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var prefixBytes = Encoding.UTF8.GetBytes(domainPrefix);
        var signedMessage = new byte[prefixBytes.Length + payloadBytes.Length];
        prefixBytes.CopyTo(signedMessage, 0);
        payloadBytes.CopyTo(signedMessage, prefixBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(signedMessage, 0, signedMessage.Length);
        return (Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signer.GenerateSignature()));
    }
}
