// <copyright file="Batch58StaffPermissionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests per-character staff command permissions, default-refuse unlisted staff, unknown command escalation, 200-entry paged audit trail, validation, and real chat-command enforcement.</summary>
[TestFixture]
internal sealed class Batch58StaffPermissionsTests : GameContextTestBase
{
    /// <summary>Per-character entries, metadata, account binding, FullAccess, and unlisted-staff policy persist across restarts.</summary>
    [Test]
    public void StaffEntriesAndUnlistedPolicyPersistAcrossRestart()
    {
        var stateStore = new JsonStateStore();
        const string fileName = "staff-perms.json";
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        var store1 = GmPermissionStore.CreatePersistent(fileName, stateStore);
        Assert.That(store1.RefuseUnlistedStaff, Is.True, "Unlisted staff must be refused by default.");

        var added = store1.SetStaffPermissions(
            "EventMod",
            "modacc",
            [GmPermission.NoticeBroadcast, GmPermission.StartEvent],
            fullAccess: false,
            updatedBy: "Owner",
            updatedAtUtc: now,
            note: "Weekend events");

        Assert.Multiple(() =>
        {
            Assert.That(added.CharacterName, Is.EqualTo("EventMod"));
            Assert.That(added.Account, Is.EqualTo("modacc"));
            Assert.That(added.UpdatedBy, Is.EqualTo("Owner"));
            Assert.That(added.UpdatedAtUtc, Is.EqualTo(now));
            Assert.That(added.Note, Is.EqualTo("Weekend events"));
        });

        _ = store1.SetStaffPermissions(
            "HeadGm",
            "headacc",
            [],
            fullAccess: true,
            updatedBy: "Owner",
            updatedAtUtc: now,
            note: "All groups");

        // Reload on fresh store instance (simulated restart).
        var store2 = GmPermissionStore.CreatePersistent(fileName, stateStore);
        Assert.Multiple(() =>
        {
            // Granted groups allowed; ungranted group refused; unknown command requires highest group (EditCharacter).
            Assert.That(store2.CheckCommand("EventMod", "modacc", "/notice"), Is.EqualTo(new StaffPermissionCheckResult(true, GmPermission.NoticeBroadcast, "groupGranted")));
            Assert.That(store2.CheckCommand("EventMod", "modacc", "/startroyale"), Is.EqualTo(new StaffPermissionCheckResult(true, GmPermission.StartEvent, "groupGranted")));
            Assert.That(store2.CheckCommand("EventMod", "modacc", "/kick"), Is.EqualTo(new StaffPermissionCheckResult(false, GmPermission.KickMuteBan, "missingGroup")));
            Assert.That(store2.CheckCommand("EventMod", "modacc", "/mysterycmd"), Is.EqualTo(new StaffPermissionCheckResult(false, GmPermission.EditCharacter, "missingGroup")));

            // Account mismatch refused even if character name matches.
            Assert.That(store2.CheckCommand("EventMod", "otheracc", "/notice"), Is.EqualTo(new StaffPermissionCheckResult(false, GmPermission.NoticeBroadcast, "accountMismatch")));

            // Full access allows every group including unknown commands.
            Assert.That(store2.CheckCommand("HeadGm", "headacc", "/mysterycmd"), Is.EqualTo(new StaffPermissionCheckResult(true, GmPermission.EditCharacter, "fullAccess")));

            // Unlisted staff refused by default.
            Assert.That(store2.CheckCommand("RandomGm", "randacc", "/notice"), Is.EqualTo(new StaffPermissionCheckResult(false, GmPermission.NoticeBroadcast, "unlistedStaff")));
        });

        // Toggling RefuseUnlistedStaff to false persists and allows unlisted staff.
        store2.RefuseUnlistedStaff = false;
        var store3 = GmPermissionStore.CreatePersistent(fileName, stateStore);
        Assert.Multiple(() =>
        {
            Assert.That(store3.RefuseUnlistedStaff, Is.False);
            Assert.That(store3.CheckCommand("RandomGm", "randacc", "/notice"), Is.EqualTo(new StaffPermissionCheckResult(true, GmPermission.NoticeBroadcast, "unlistedAllowed")));
        });
    }

    /// <summary>Blank character names are rejected and removing a missing or blank staff entry returns false.</summary>
    [Test]
    public void ValidationRejectsBlankNamesAndMissingRemovalsReturnFalse()
    {
        var store = new GmPermissionStore();
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() => store.SetStaffPermissions("   ", "acc", [GmPermission.NoticeBroadcast], false, "Owner", DateTime.UtcNow));
            Assert.That(store.TrySetStaffPermissions(string.Empty, "acc", [GmPermission.NoticeBroadcast], false, "Owner", DateTime.UtcNow, null, out var entry, out var error), Is.False);
            Assert.That(entry, Is.Null);
            Assert.That(error, Is.EqualTo("blankCharacterName"));
            Assert.That(store.RemoveStaff(null), Is.False);
            Assert.That(store.RemoveStaff("  "), Is.False);
            Assert.That(store.RemoveStaff("DoesNotExist"), Is.False);
        });

        store.SetStaffPermissions("TempGm", "tempacc", [GmPermission.InspectInventory], false, "Owner", DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(store.RemoveStaff("tempgm"), Is.True);
            Assert.That(store.RemoveStaff("TempGm"), Is.False);
            Assert.That(store.GetStaffEntry("TempGm"), Is.Null);
        });
    }

    /// <summary>Audit trail stores newest first, bounds ShortenedText, retains the last 200 entries, and pages 1..200 (default 100).</summary>
    [Test]
    public void AuditTrailIsNewestFirstRetains200EntriesAndPagesCorrectly()
    {
        var stateStore = new JsonStateStore();
        const string fileName = "staff-audit.json";
        var store = GmPermissionStore.CreatePersistent(fileName, stateStore);
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var longText = "/notice " + new string('A', 200) + "\r\nline2";

        for (var i = 1; i <= 235; i++)
        {
            store.RecordStructuredAudit(start.AddSeconds(i), $"GM{i}", $"acc{i}", "/notice", i == 235 ? longText : $"/notice msg {i}", GmPermission.NoticeBroadcast, i % 2 == 0, i % 2 == 0 ? "groupGranted" : "missingGroup");
        }

        Assert.That(store.AuditEntryCount, Is.EqualTo(200), "Only the last 200 entries may be retained.");

        // Default page size = 100, newest first.
        var page1 = store.GetAuditPage();
        var page2 = store.GetAuditPage(page: 2);
        var page3 = store.GetAuditPage(page: 3);
        var clampedLow = store.GetAuditPage(page: 0, pageSize: 0);
        var clampedHigh = store.GetAuditPage(page: 1, pageSize: 500);

        Assert.Multiple(() =>
        {
            Assert.That(page1, Has.Count.EqualTo(100));
            Assert.That(page1[0].Character, Is.EqualTo("GM235"));
            Assert.That(page1[0].ShortenedText.Length, Is.LessThanOrEqualTo(GmPermissionStore.MaxShortenedTextLength));
            Assert.That(page1[0].ShortenedText, Does.Not.Contain('\r').And.Not.Contain('\n'));
            Assert.That(page1[0].ShortenedText, Does.EndWith("..."));
            Assert.That(page2, Has.Count.EqualTo(100));
            Assert.That(page2[0].Character, Is.EqualTo("GM135"));
            Assert.That(page2[^1].Character, Is.EqualTo("GM36"));
            Assert.That(page3, Is.Empty);
            Assert.That(clampedLow, Has.Count.EqualTo(1));
            Assert.That(clampedHigh, Has.Count.EqualTo(200));
        });

        // Persisted across restart in newest-first order.
        var reloaded = GmPermissionStore.CreatePersistent(fileName, stateStore);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.AuditEntryCount, Is.EqualTo(200));
            Assert.That(reloaded.GetAuditPage(1, 1)[0].Character, Is.EqualTo("GM235"));
        });
    }

    /// <summary>ChatMessageCommandProcessor enforces staff permissions and writes structured audit entries across all 4 realms.</summary>
    /// <param name="realm">The realm kind to verify.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    [TestCase(RealmKind.Arena)]
    [TestCase(RealmKind.Classic)]
    public async Task ChatCommandProcessorEnforcesPermissionsAndAuditsAcrossAllRealmsAsync(RealmKind realm)
    {
        var context = this.Create(realm: realm);
        var stateStore = new JsonStateStore();
        var permStore = GmPermissionStore.CreatePersistent($"staff-{realm}.json", stateStore);
        context.GmGiftGate = new GmGiftCommandGate(permStore);

        var noticeCmd = new FakeNoticeCommand();
        var kickCmd = new FakeKickCommand();
        var setLevelCmd = new FakeSetLevelCommand();
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(noticeCmd);
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(kickCmd);
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(setLevelCmd);

        var views = new PlayerViews();
        var player = new Player(context, views);
        await this.EnterAsync(player, "StaffHero").ConfigureAwait(false);
        player.Account!.LoginName = "staffacc";
        player.Account.LanguageIsoCode = "en";
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;

        var processor = new ChatMessageCommandProcessor();

        // 1) Unlisted GM is refused by default with EN message and audit entry.
        await processor.ProcessMessageAsync(player, ("/notice hello", string.Empty)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(noticeCmd.CallCount, Is.Zero);
            Assert.That(views.TakeLog().Any(m => m.Contains("not listed", StringComparison.OrdinalIgnoreCase)), Is.True);
            Assert.That(permStore.GetAuditPage(1, 1)[0].Allowed, Is.False);
            Assert.That(permStore.GetAuditPage(1, 1)[0].Reason, Is.EqualTo("unlistedStaff"));
            Assert.That(permStore.GetAuditPage(1, 1)[0].Group, Is.EqualTo(GmPermission.NoticeBroadcast));
        });

        // 2) Grant NoticeBroadcast only -> /notice succeeds, /kick refused, /setlevel refused (host-only).
        permStore.SetStaffPermissions("StaffHero", "staffacc", [GmPermission.NoticeBroadcast], false, "Owner", context.Clock.UtcNow);
        await processor.ProcessMessageAsync(player, ("/notice welcome", string.Empty)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(player, ("/kick badguy", string.Empty)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(player, ("/setlevel p 400", string.Empty)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(noticeCmd.CallCount, Is.EqualTo(1));
            Assert.That(kickCmd.CallCount, Is.Zero);
            Assert.That(setLevelCmd.CallCount, Is.Zero);
            var recent = permStore.GetAuditPage(1, 3);
            Assert.That(recent[0].Command, Is.EqualTo("/setlevel"));
            Assert.That(recent[0].Reason, Is.EqualTo("hostOnly"));
            Assert.That(recent[1].Command, Is.EqualTo("/kick"));
            Assert.That(recent[1].Reason, Is.EqualTo("missingGroup"));
            Assert.That(recent[2].Command, Is.EqualTo("/notice"));
            Assert.That(recent[2].Allowed, Is.True);
        });

        // 3) Regular player attempting GM command is refused and audited as insufficientStatus.
        player.SelectedCharacter.CharacterStatus = CharacterStatus.Normal;
        await processor.ProcessMessageAsync(player, ("/notice nope", string.Empty)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(noticeCmd.CallCount, Is.EqualTo(1));
            Assert.That(permStore.GetAuditPage(1, 1)[0].Reason, Is.EqualTo("insufficientStatus"));
        });
    }

    private abstract class FakeGmCommand(string key) : IChatCommandPlugIn
    {
        public string Key { get; } = key;

        public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

        public int CallCount { get; private set; }

        public ValueTask HandleCommandAsync(Player player, string command)
        {
            this.CallCount++;
            return default;
        }
    }

    [System.Runtime.InteropServices.Guid("58A00001-0000-4000-8000-000000000001")]
    private sealed class FakeNoticeCommand() : FakeGmCommand("/notice");

    [System.Runtime.InteropServices.Guid("58A00001-0000-4000-8000-000000000002")]
    private sealed class FakeKickCommand() : FakeGmCommand("/kick");

    [System.Runtime.InteropServices.Guid("58A00001-0000-4000-8000-000000000003")]
    private sealed class FakeSetLevelCommand() : FakeGmCommand("/setlevel");

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = mutator(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }
}
