// <copyright file="PairedDeviceStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="PairedDeviceStore"/> (i262 Slice 2): pairing codes, single-use,
/// expiry, rate limiting, selective revocation, secret hiding, and backup exclusion.
/// </summary>
[TestFixture]
public sealed class PairedDeviceStoreTests
{
    /// <summary>Verifies <c>paired-devices.json</c> is excluded from backups and restores.</summary>
    [Test]
    public void PairedDevicesFile_IsExcludedFromBackups()
    {
        Assert.That(ControlOperations.IsLeftOutOfBackup(ControlOperations.PairedDevicesFileName), Is.True);
        Assert.That(ControlOperations.IsLeftOutOfBackup("paired-devices.json"), Is.True);
    }

    /// <summary>A token still works while its time of use can't be saved.</summary>
    [Test]
    public void Authenticate_WorksWhileTheFileCannotBeWritten()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-paired-ro-");
        try
        {
            var path = Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName);
            var store = new PairedDeviceStore(path);
            var token = store.RedeemPairing(store.StartPairing("Viewer").Code, "Phone", "100.64.0.2").Device!.Token;

            // The name is so long that the temporary file next to it can't be made: writing fails for every user, root too.
            var unwritable = Path.Combine(dir.FullName, new string('d', 250));
            File.Move(path, unwritable);
            Assert.That(new PairedDeviceStore(unwritable).Authenticate(token)?.ParsedRole, Is.EqualTo(ControlDeviceRole.Viewer));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies start/redeem, single-use, secret-hash hiding, and selective revocation.</summary>
    [Test]
    public void PairingRedeemSingleUseListAndSelectiveRevoke()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-paired-");
        try
        {
            var path = Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName);
            var store = new PairedDeviceStore(path);

            var pairA = store.StartPairing("Operator");
            var pairB = store.StartPairing("Viewer");

            var redeemedA = store.RedeemPairing(pairA.Code.ToLowerInvariant().Replace("-", string.Empty, StringComparison.Ordinal), "Owner Phone", "100.64.0.2");
            Assert.That(redeemedA.Status, Is.EqualTo(PairingRedeemStatus.Ok));
            Assert.That(redeemedA.Device!.Role, Is.EqualTo("Operator"));
            Assert.That(redeemedA.Device.Token, Does.StartWith("hnmop_"));

            // Reusing the same pairing code must fail.
            var replayA = store.RedeemPairing(pairA.Code, "Replay", "100.64.0.2");
            Assert.That(replayA.Status, Is.EqualTo(PairingRedeemStatus.InvalidCode));

            var redeemedB = store.RedeemPairing(pairB.Code, "office VPS", "100.64.0.3");
            Assert.That(redeemedB.Status, Is.EqualTo(PairingRedeemStatus.Ok));
            Assert.That(redeemedB.Device!.Role, Is.EqualTo("Viewer"));

            // On disk: raw tokens are NEVER stored.
            var disk = File.ReadAllText(path);
            Assert.That(disk, Does.Not.Contain(redeemedA.Device.Token));
            Assert.That(disk, Does.Not.Contain(redeemedB.Device.Token));

            // ListDevices never exposes TokenHash.
            var list = store.ListDevices();
            Assert.That(list, Has.Count.EqualTo(2));
            var propNames = typeof(PairedDeviceView).GetProperties().Select(p => p.Name).ToArray();
            Assert.That(propNames, Does.Not.Contain("TokenHash"));
            Assert.That(propNames, Does.Not.Contain("Token"));

            // Authenticate both before revoke.
            Assert.That(store.Authenticate(redeemedA.Device.Token)?.ParsedRole, Is.EqualTo(ControlDeviceRole.Operator));
            Assert.That(store.Authenticate(redeemedB.Device.Token)?.ParsedRole, Is.EqualTo(ControlDeviceRole.Viewer));

            // Revoking A must NOT invalidate B.
            Assert.That(store.RevokeDevice(redeemedA.Device.DeviceId), Is.True);
            Assert.That(store.Authenticate(redeemedA.Device.Token), Is.Null);
            Assert.That(store.Authenticate(redeemedB.Device.Token), Is.Not.Null);
            Assert.That(store.RevokeDevice("dev-missing"), Is.False);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies expired pairing codes are refused and redemption attempts are rate-limited.</summary>
    [Test]
    public void PairingExpiryAndRateLimiting_AreEnforced()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-paired-exp-");
        try
        {
            var clock = new FakeClock(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
            var store = new PairedDeviceStore(Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName), clock);

            var pair = store.StartPairing("Administrator", TimeSpan.FromMinutes(5));
            clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
            var expired = store.RedeemPairing(pair.Code, "Late Device", "100.64.0.9");
            Assert.That(expired.Status, Is.EqualTo(PairingRedeemStatus.Expired));

            for (var i = 0; i < PairedDeviceStore.MaxRedeemAttemptsPerWindow - 1; i++)
            {
                Assert.That(store.RedeemPairing("BAD0-CODE", "Probe", "100.64.0.9").Status, Is.EqualTo(PairingRedeemStatus.InvalidCode));
            }

            Assert.That(store.RedeemPairing("BAD0-CODE", "Probe", "100.64.0.9").Status, Is.EqualTo(PairingRedeemStatus.RateLimited));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies corrupt JSON throws on listing/mutating calls and fails closed on Authenticate without overwriting.</summary>
    [Test]
    public void ReadRecordsLocked_DoesNotSilentlyWipeOnCorruptJson()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-paired-corrupt-");
        try
        {
            const string Corrupted = "{not-valid-json";
            var path = Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName);
            var clock = new FakeClock(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
            var store = new PairedDeviceStore(path, clock);
            var pair = store.StartPairing("Viewer");
            var existing = store.RedeemPairing(pair.Code, "Existing", "100.64.0.2").Device!;
            Assert.That(store.Authenticate(existing.Token), Is.Not.Null);

            // Corrupt JSON must surface on mutating/listing calls and fail closed on Authenticate without overwriting.
            File.WriteAllText(path, Corrupted);
            var retryPair = store.StartPairing("Operator");
            Assert.Throws<System.Text.Json.JsonException>(() => store.ListDevices());
            Assert.Throws<System.Text.Json.JsonException>(() => store.RevokeDevice(existing.DeviceId));
            Assert.Throws<System.Text.Json.JsonException>(() => store.RedeemPairing(retryPair.Code, "NewDev", "100.64.0.3"));
            Assert.That(store.Authenticate(existing.Token), Is.Null);
            Assert.That(File.ReadAllText(path), Is.EqualTo(Corrupted));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies transient IO locking throws instead of silently wiping existing records.</summary>
    [Test]
    public void ReadRecordsLocked_ThrowsOnIoExceptionWithoutLosingRecords()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Pass("Exclusive FileShare.None locking test targets Windows.");
        }

        var dir = Directory.CreateTempSubdirectory("hnmo-paired-io-");
        try
        {
            var path = Path.Combine(dir.FullName, ControlOperations.PairedDevicesFileName);
            var store = new PairedDeviceStore(path);
            var existing = store.RedeemPairing(store.StartPairing("Operator").Code, "KeptDevice", "100.64.0.2").Device!;
            var nextPair = store.StartPairing("Viewer");

            using (var lockStream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => store.ListDevices());
                Assert.Throws<IOException>(() => store.RevokeDevice(existing.DeviceId));
                Assert.Throws<IOException>(() => store.RedeemPairing(nextPair.Code, "Blocked", "100.64.0.3"));
                Assert.That(store.Authenticate(existing.Token), Is.Null);
            }

            // Original record must still be intact once the lock clears.
            Assert.That(store.ListDevices().Select(d => d.DeviceId), Is.EqualTo(new[] { existing.DeviceId }));
            Assert.That(store.Authenticate(existing.Token), Is.Not.Null);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }
}
