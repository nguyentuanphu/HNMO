// <copyright file="Batch64ActivityLogAdminTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for Batch #64 Point 6: administrator-only activity log viewer, filters, host time zone, settings, archived cleanup safety, and safe EN/VI error handling.</summary>
[TestFixture]
internal sealed class Batch64ActivityLogAdminTests
{
    /// <summary>Anonymous callers (401) and non-admin players (403) are rejected across every admin operation in both EN and VI.</summary>
    [Test]
    public void AnonymousAndPlayerCallersAreRejectedInEnAndVi()
    {
        var service = new ActivityLogService();
        var admin = new ActivityLogAdminService(service);
        var state = new ActivityLogArchiveCleanupState();

        var anonEn = ActivityLogAdminCaller.Anonymous(vietnamese: false);
        var anonVi = ActivityLogAdminCaller.Anonymous(vietnamese: true);
        var playerEn = ActivityLogAdminCaller.Player("hero", vietnamese: false);
        var playerVi = ActivityLogAdminCaller.Player("hero", vietnamese: true);

        Assert.Multiple(() =>
        {
            Assert.That(admin.GetSettings(anonEn).Status, Is.EqualTo(401));
            Assert.That(admin.GetSettings(anonVi).Message, Does.Contain("đăng nhập"));
            Assert.That(admin.UpdateSettings(playerEn, new ActivityLogAdminSettingsUpdate()).Status, Is.EqualTo(403));
            Assert.That(admin.UpdateSettings(playerVi, new ActivityLogAdminSettingsUpdate()).Message, Does.Contain("quản trị viên"));
            Assert.That(admin.QueryEntries(anonEn, new ActivityLogAdminFilter()).Status, Is.EqualTo(401));
            Assert.That(admin.QueryEntries(playerEn, new ActivityLogAdminFilter()).Status, Is.EqualTo(403));
            Assert.That(admin.SetCleanupThresholdDays(anonEn, 60, state).Status, Is.EqualTo(401));
            Assert.That(admin.PreviewArchivedCleanup(playerEn, 60, state).Status, Is.EqualTo(403));
            Assert.That(admin.ExecuteArchivedCleanup(playerVi, "XOA", state).Status, Is.EqualTo(403));
        });
    }

    /// <summary>Host settings default to ON/ON/7/30 with Local timezone, clamp bounds (1–15, 1–3,650), and reject invalid time zones.</summary>
    [Test]
    public void SettingsDefaultsBoundsAndInvalidTimeZoneWork()
    {
        var service = new ActivityLogService();
        var savedCount = 0;
        var admin = new ActivityLogAdminService(service, saveSettings: _ => savedCount++);
        var caller = ActivityLogAdminCaller.Admin("root", vietnamese: false);

        var initial = admin.GetSettings(caller);
        Assert.Multiple(() =>
        {
            Assert.That(initial.Ok, Is.True);
            Assert.That(initial.Settings!.Enabled, Is.True);
            Assert.That(initial.Settings.OnlyValuableFloorDropsAndPickups, Is.True);
            Assert.That(initial.Settings.MinValuableUpgradeLevel, Is.EqualTo(7));
            Assert.That(initial.Settings.ActiveRetentionDays, Is.EqualTo(30));
            Assert.That(initial.Settings.ResolveHostTimeZone().Id, Is.EqualTo(TimeZoneInfo.Local.Id));
        });

        var invalidTz = admin.UpdateSettings(caller, new ActivityLogAdminSettingsUpdate { TimeZoneId = "No/Such_Zone" });
        Assert.Multiple(() =>
        {
            Assert.That(invalidTz.Ok, Is.False);
            Assert.That(invalidTz.Status, Is.EqualTo(400));
            Assert.That(invalidTz.ErrorCode, Is.EqualTo("invalidTimeZone"));
        });

        var clamped = admin.UpdateSettings(caller, new ActivityLogAdminSettingsUpdate
        {
            Enabled = false,
            OnlyValuableFloorDropsAndPickups = false,
            MinValuableUpgradeLevel = 99,
            ActiveRetentionDays = 0,
            TimeZoneId = "UTC",
        });
        Assert.Multiple(() =>
        {
            Assert.That(clamped.Ok, Is.True);
            Assert.That(clamped.Settings!.Enabled, Is.False);
            Assert.That(clamped.Settings.OnlyValuableFloorDropsAndPickups, Is.False);
            Assert.That(clamped.Settings.MinValuableUpgradeLevel, Is.EqualTo(15));
            Assert.That(clamped.Settings.ActiveRetentionDays, Is.EqualTo(1));
            Assert.That(clamped.Settings.ResolveHostTimeZone().Id, Is.EqualTo("UTC"));
            Assert.That(savedCount, Is.EqualTo(1));
        });
    }

    /// <summary>Covers every query filter: primary/partner substring, pair ignored without primary, character, item text, exact origin serial excluding legacy text, kind, combat mode, host-TZ date conversion, bots, excluded accounts, require-account, and caps (200 / 250 / unlimited).</summary>
    [Test]
    public void QueryFiltersHostTimeZoneAndCapsWorkAccurately()
    {
        var hostTz = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Tokyo Standard Time" : "Asia/Tokyo"); // Fixed UTC+9 (no DST)
        var settings = new ActivityLogSettings { TimeZoneId = hostTz.Id, OnlyValuableFloorDropsAndPickups = false };
        var persistence = new InMemoryActivityPersistence();
        var service = new ActivityLogService(settings, persistence);
        var admin = new ActivityLogAdminService(service);
        var caller = ActivityLogAdminCaller.Admin("gm1", vietnamese: false);

        var serialA = Guid.NewGuid();
        var t0Utc = new DateTime(2027, 1, 10, 2, 0, 0, DateTimeKind.Utc); // 2027-01-10 11:00:00 in UTC+9

        var r1 = new ActivityLogEntry { RowId = 1, TimestampUtc = t0Utc, ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.Trade, Account = "alice_main", Character = "AliceDK", PartnerAccount = "bob_alt", PartnerCharacter = "BobDW", ItemSummary = "Dragon Sword +9", LegacyItemIds = "old-777", OriginSerials = [serialA], ServerId = 1, MapNumber = 0, ZenChange = 5000, Details = "trade" };
        var r2 = new ActivityLogEntry { RowId = 2, TimestampUtc = t0Utc.AddHours(1), ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.PlayerDefeat, Account = "bob_alt", Character = "BobDW", PartnerAccount = "alice_main", PartnerCharacter = "AliceDK", CombatMode = "arena", ItemSummary = string.Empty, ServerId = 2, MapNumber = 6 };
        var r3 = new ActivityLogEntry { RowId = 3, TimestampUtc = t0Utc.AddHours(2), ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.FloorPickup, Account = string.Empty, Character = "NoAcct", ItemSummary = serialA.ToString(), PickupQuantity = 3 };
        var r4 = new ActivityLogEntry { RowId = 4, TimestampUtc = t0Utc.AddHours(3), ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.Trade, Account = "bot_acc", Character = "BotChar", IsBot = true, ItemSummary = "Bot Sword" };
        var r5 = new ActivityLogEntry { RowId = 5, TimestampUtc = t0Utc.AddHours(4), ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.MerchantBuy, Account = "carol_one", Character = "CarolElf", ItemSummary = "LegacyRef", LegacyItemIds = "legacy-abc" };
        persistence.AppendRows(ActivityLogSettings.DefaultStorageKey, [r1, r2, r3, r4, r5]);

        Assert.Multiple(() =>
        {
            // Substring primary account (actor or partner).
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { Account = "alice" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 2, 1 }));

            // PartnerAccount strictly pairs with Account, unordered.
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { Account = "bob", PartnerAccount = "alice" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 2, 1 }));

            // PartnerAccount IGNORED without primary Account.
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { PartnerAccount = "alice" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5, 3, 2, 1 }));

            // Character substring.
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { Character = "carol" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5 }));

            // Item text matches summary AND LegacyItemIds.
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { ItemText = "legacy-abc" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5 }));

            // Exact OriginSerial EXCLUDES r3 where the GUID appears only as legacy text in ItemSummary!
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { OriginSerial = serialA }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 1 }));

            // Kind, AllowedKinds, CombatMode, ExcludeBots, ExcludedAccounts, RequireAccount.
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { Kind = ActivityEventKind.Trade }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 1 }));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { AllowedKinds = new HashSet<ActivityEventKind> { ActivityEventKind.MerchantBuy } }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5 }));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { CombatMode = "arena" }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 2 }));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { ExcludeBots = false, Kind = ActivityEventKind.Trade }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 4, 1 }));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { ExcludedAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "alice_main" } }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5, 3 }));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { RequireAccount = true }).Rows.Select(r => r.RowId), Is.EqualTo(new long[] { 5, 2, 1 }));

            // Host-TZ date range (UTC+9 11:30 .. 13:30 == UTC 02:30 .. 04:30 -> matches r2 and r3).
            var tzRows = admin.QueryEntries(caller, new ActivityLogAdminFilter
            {
                FromHostTime = new DateTime(2027, 1, 10, 11, 30, 0, DateTimeKind.Unspecified),
                ToHostTime = new DateTime(2027, 1, 10, 13, 30, 0, DateTimeKind.Unspecified),
            }).Rows;
            Assert.That(tzRows.Select(r => r.RowId), Is.EqualTo(new long[] { 3, 2 }));
            Assert.That(tzRows.Last().TimestampHost, Is.EqualTo(new DateTime(2027, 1, 10, 12, 0, 0)));
            Assert.That(tzRows.Last().HostTimeZoneId, Is.EqualTo(hostTz.Id));

            // CSV origin serials & legacy IDs projected cleanly.
            var row1 = admin.QueryEntries(caller, new ActivityLogAdminFilter { OriginSerial = serialA }).Rows.Single();
            Assert.That(row1.OriginSerialsCsv, Is.EqualTo(serialA.ToString()));
            Assert.That(row1.LegacyItemIds, Is.EqualTo("old-777"));
        });

        // Default caps: store 200, admin viewer 250, unlimited all rows.
        var bulk = Enumerable.Range(10, 300)
            .Select(i => new ActivityLogEntry { RowId = i, TimestampUtc = t0Utc.AddMinutes(i), ExpiresAtUtc = t0Utc.AddDays(30), Kind = ActivityEventKind.Loot, Account = "bulk" })
            .ToArray();
        persistence.AppendRows(ActivityLogSettings.DefaultStorageKey, bulk);
        Assert.Multiple(() =>
        {
            Assert.That(service.Query(new ActivityLogQuery()), Has.Count.EqualTo(200));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter()).Rows, Has.Count.EqualTo(250));
            Assert.That(admin.QueryEntries(caller, new ActivityLogAdminFilter { Unlimited = true }).Rows, Has.Count.EqualTo(304));
        });
    }

    /// <summary>Archived cleanup defaults to 90 days, requires preview + explicit EN/VI confirm word, and clears preview + confirm when threshold changes.</summary>
    [Test]
    public void ArchivedCleanupRequiresPreviewAndConfirmAndResetsOnThresholdChange()
    {
        var store = new InMemoryStateStore();
        var persistence = new HnmoStateStoreActivityLogPersistence(store, "cleanup.json");
        var now = new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var service = new ActivityLogService(new ActivityLogSettings { ActiveRetentionDays = 10 }, persistence);
        var admin = new ActivityLogAdminService(service);
        var callerEn = ActivityLogAdminCaller.Admin("root", vietnamese: false);
        var callerVi = ActivityLogAdminCaller.Admin("root", vietnamese: true);
        var state = new ActivityLogArchiveCleanupState();

        Assert.That(state.ThresholdDays, Is.EqualTo(90));

        // Seed archived rows: 120 days old (deleted at 90d), 50 days old (kept at 90d, deleted at 30d).
        var archiveKey = ActivityLogSettings.GetArchiveStorageKey(ActivityLogSettings.DefaultStorageKey);
        persistence.AppendRows(archiveKey, [
            new ActivityLogEntry { RowId = 1, TimestampUtc = now.AddDays(-120), ExpiresAtUtc = now.AddDays(-110), Kind = ActivityEventKind.Trade, Account = "old120" },
            new ActivityLogEntry { RowId = 2, TimestampUtc = now.AddDays(-50), ExpiresAtUtc = now.AddDays(-40), Kind = ActivityEventKind.Trade, Account = "mid50" },
        ]);

        // Cannot execute without preview.
        Assert.That(admin.ExecuteArchivedCleanup(callerEn, "DELETE", state, now).ErrorCode, Is.EqualTo("previewRequired"));

        // Preview at 90 days -> 1 row.
        var preview90 = admin.PreviewArchivedCleanup(callerEn, 90, state, now);
        Assert.Multiple(() =>
        {
            Assert.That(preview90.Ok, Is.True);
            Assert.That(preview90.AffectedCount, Is.EqualTo(1));
            Assert.That(state.HasPreview, Is.True);
        });

        // Wrong confirmation word rejected.
        state.ConfirmationText = "YES";
        Assert.That(admin.ExecuteArchivedCleanup(callerEn, state.ConfirmationText, state, now).ErrorCode, Is.EqualTo("confirmationRequired"));

        // Changing threshold clears previous preview AND confirmation!
        state.ConfirmationText = "DELETE";
        var changed = admin.SetCleanupThresholdDays(callerVi, 30, state);
        Assert.Multiple(() =>
        {
            Assert.That(changed.Ok, Is.True);
            Assert.That(state.HasPreview, Is.False);
            Assert.That(state.ConfirmationText, Is.Null);
            Assert.That(state.ThresholdDays, Is.EqualTo(30));
        });

        // Re-preview at 90 days and confirm with English "DELETE" -> deletes only old120.
        _ = admin.PreviewArchivedCleanup(callerEn, 90, state, now);
        var deletedEn = admin.ExecuteArchivedCleanup(callerEn, "DELETE", state, now);
        Assert.Multiple(() =>
        {
            Assert.That(deletedEn.Ok, Is.True);
            Assert.That(deletedEn.AffectedCount, Is.EqualTo(1));
            Assert.That(persistence.ReadRows(archiveKey, out _).Select(r => r.RowId), Is.EqualTo(new long[] { 2 }));
        });

        // Re-preview at 30 days and confirm with Vietnamese "XOA" -> deletes mid50.
        _ = admin.PreviewArchivedCleanup(callerVi, 30, state, now);
        var deletedVi = admin.ExecuteArchivedCleanup(callerVi, "XOA", state, now);
        Assert.Multiple(() =>
        {
            Assert.That(deletedVi.Ok, Is.True);
            Assert.That(deletedVi.AffectedCount, Is.EqualTo(1));
            Assert.That(persistence.ReadRows(archiveKey, out _), Is.Empty);
        });
    }

    /// <summary>Persistence and save failures return safe localized EN/VI errors (500) without throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersistenceAndSaveFailuresReturnSafeLocalizedErrorsWithoutThrowingAsync()
    {
        var failing = new FailingPersistence();
        var service = new ActivityLogService(persistence: failing);
        var admin = new ActivityLogAdminService(service, saveSettings: _ => throw new InvalidOperationException("disk full"));
        var callerEn = ActivityLogAdminCaller.Admin("root", vietnamese: false);
        var callerVi = ActivityLogAdminCaller.Admin("root", vietnamese: true);
        var state = new ActivityLogArchiveCleanupState();

        var saveFail = admin.UpdateSettings(callerVi, new ActivityLogAdminSettingsUpdate { MinValuableUpgradeLevel = 9 });
        var queryFail = admin.QueryEntries(callerEn, new ActivityLogAdminFilter());
        var previewFail = admin.PreviewArchivedCleanup(callerVi, 90, state);

        Assert.Multiple(() =>
        {
            Assert.That(saveFail.Status, Is.EqualTo(500));
            Assert.That(saveFail.Message, Does.Contain("Không thể lưu"));
            Assert.That(service.Settings.MinValuableUpgradeLevel, Is.EqualTo(7), "Failed save must roll back in-memory settings.");
            Assert.That(queryFail.Status, Is.EqualTo(500));
            Assert.That(queryFail.Message, Does.Contain("Could not load"));
            Assert.That(previewFail.Status, Is.EqualTo(500));
            Assert.That(previewFail.Message, Does.Contain("Không thể xem trước"));
        });

        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        Assert.That(context.ActivityLogAdmin, Is.Not.Null);
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class InMemoryActivityPersistence : IActivityLogPersistence
    {
        private readonly Dictionary<string, List<ActivityLogEntry>> _buckets = new(StringComparer.Ordinal);

        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
        {
            if (!this._buckets.TryGetValue(storageKey, out var list))
            {
                list = [];
                this._buckets[storageKey] = list;
            }

            list.AddRange(rows);
        }

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            return this._buckets.TryGetValue(storageKey, out var list) ? [.. list] : [];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc) => 0;
    }

    private sealed class FailingPersistence : IActivityLogPersistence
    {
        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows) => throw new InvalidOperationException("storage down");

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped) => throw new InvalidOperationException("storage down");

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc) => throw new InvalidOperationException("storage down");

        public int CountArchivedOlderThan(string archiveKey, DateTime cutoffUtc) => throw new InvalidOperationException("storage down");

        public int DeleteArchivedOlderThan(string archiveKey, DateTime cutoffUtc) => throw new InvalidOperationException("storage down");
    }
}
