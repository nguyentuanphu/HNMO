// <copyright file="Batch58ModerationRecordsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using Microsoft.Extensions.Logging;

/// <summary>
/// Regression tests for Batch #58 Piece B (Moderation Records):
/// all 6 kinds, host-keyed HMAC-SHA256 digests for IP/device, EN/VI + host-timezone + UTC notices,
/// audit-preserving early lift requiring actor+reason, immediate read-time expiry, cross-season account bans,
/// and live session-kick hooks.
/// </summary>
[TestFixture]
internal sealed class Batch58ModerationRecordsTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-b58-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the isolated temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Address and device bans are persisted ONLY as host-keyed HMAC-SHA256 digests; raw values never touch disk.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SensitiveTargetsStoredOnlyAsHostKeyedHmacDigestsAsync()
    {
        const string rawIp = "203.0.113.42";
        const string mappedIpv6 = "::ffff:203.0.113.42";
        const string rawDevice = "HWID-SECRET-99";

        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var keyPath = Path.Combine(this._tempDir, "moderation-hmac.key");
        var store = new HnmoStateStore();
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var first = new AccountBlocks(store, statePath, hmacKeyPath: keyPath);
        var ipBlock = new AccountBlock("IP abuse", "Lạm dụng IP", "admin1", now.AddHours(2)) { Kind = BlockKind.Address, IssuedAtUtc = now };
        var devBlock = new AccountBlock("Device abuse", "Lạm dụng thiết bị", "admin1", null) { Kind = BlockKind.Device, IssuedAtUtc = now };

        await first.AddRecordAsync(rawIp, ipBlock, now).ConfigureAwait(false);
        await first.AddRecordAsync(rawDevice, devBlock, now).ConfigureAwait(false);

        var json = await File.ReadAllTextAsync(statePath).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("hmac256:"));
            Assert.That(json, Does.Not.Contain(rawIp));
            Assert.That(json, Does.Not.Contain(rawDevice).IgnoreCase);
        });

        // Reload with same host key: matches IPv4, IPv4-mapped IPv6, and device ID case-insensitively.
        var restarted = new AccountBlocks(store, statePath, hmacKeyPath: keyPath);
        Assert.Multiple(async () =>
        {
            Assert.That(await restarted.GetLoginBlockAsync("other", rawIp, null, now).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await restarted.GetLoginBlockAsync("other", mappedIpv6, null, now).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await restarted.GetLoginBlockAsync("other", null, rawDevice.ToLowerInvariant(), now).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await restarted.GetLoginBlockAsync("other", "198.51.100.7", "OTHER-PC", now).ConfigureAwait(false), Is.Null);
        });

        // Different host key yields a different digest (cannot correlate/match without host key).
        var otherKeyPath = Path.Combine(this._tempDir, "other-hmac.key");
        var otherHost = new AccountBlocks(store, statePath, hmacKeyPath: otherKeyPath);
        Assert.That(await otherHost.GetLoginBlockAsync("other", rawIp, rawDevice, now).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Legacy raw IP/device entries loaded from disk are immediately hashed and rewritten without raw text.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyRawAddressAndDeviceEntriesAreMigratedToHmacOnLoadAsync()
    {
        const string legacyIp = "198.51.100.25";
        const string legacyDevice = "LEGACY-DEVICE-01";
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var keyPath = Path.Combine(this._tempDir, "moderation-hmac.key");
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var legacyJson = $$"""
            {
              "accountBlocks": {
                "blocks": [
                  { "kind": 4, "name": "{{legacyIp}}", "reason": "Legacy IP", "vietnameseReason": "IP cũ", "issuer": "gm", "endUtc": null },
                  { "kind": 5, "name": "{{legacyDevice}}", "reason": "Legacy dev", "vietnameseReason": "TB cũ", "issuer": "gm", "endUtc": null }
                ],
                "deletedNames": []
              }
            }
            """;
        await File.WriteAllTextAsync(statePath, legacyJson).ConfigureAwait(false);

        var migrated = new AccountBlocks(new HnmoStateStore(), statePath, hmacKeyPath: keyPath);
        var rewritten = await File.ReadAllTextAsync(statePath).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(rewritten, Does.Contain("hmac256:"));
            Assert.That(rewritten, Does.Not.Contain(legacyIp));
            Assert.That(rewritten, Does.Not.Contain(legacyDevice).IgnoreCase);
        });
        Assert.Multiple(async () =>
        {
            Assert.That(await migrated.GetLoginBlockAsync("u", legacyIp, null, now).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await migrated.GetLoginBlockAsync("u", null, legacyDevice, now).ConfigureAwait(false), Is.Not.Null);
        });
    }

    /// <summary>Early lift refuses blank actor or reason, preserves audit history, and stops blocking immediately.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EarlyLiftRequiresActorAndReasonAndPreservesAuditTrailAsync()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new HnmoStateStore();
        var now = new DateTime(2027, 1, 1, 5, 0, 0, DateTimeKind.Utc);
        var blocks = new AccountBlocks(store, statePath);
        var record = new AccountBlock("Macro", "Dùng macro", "modA", now.AddDays(3))
        {
            Kind = BlockKind.Account,
            IssuedAtUtc = now,
        };

        await blocks.AddRecordAsync("alice", record, now).ConfigureAwait(false);

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await blocks.LiftAsync(BlockKind.Account, "alice", record, "  ", "Appeal approved", now.AddHours(1)).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await blocks.LiftAsync(BlockKind.Account, "alice", record, "adminB", "", now.AddHours(1)).ConfigureAwait(false));
        Assert.That(await blocks.GetLoginBlockAsync("alice", null, null, now.AddHours(1)).ConfigureAwait(false), Is.Not.Null);

        var liftedAt = now.AddHours(2);
        var lifted = await blocks.LiftAsync(BlockKind.Account, "ALICE", record, "adminB", "Appeal approved", liftedAt).ConfigureAwait(false);
        Assert.Multiple(async () =>
        {
            Assert.That(lifted, Is.True);
            Assert.That(await blocks.GetLoginBlockAsync("alice", null, null, liftedAt).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.HasOnlyEndedAsync(BlockKind.Account, "alice", liftedAt).ConfigureAwait(false), Is.True);
        });

        var restarted = new AccountBlocks(store, statePath);
        var history = await restarted.GetAllRecordsAsync(BlockKind.Account, "alice").ConfigureAwait(false);
        Assert.That(history, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(history[0].IsLifted, Is.True);
            Assert.That(history[0].LiftedBy, Is.EqualTo("adminB"));
            Assert.That(history[0].LiftReason, Is.EqualTo("Appeal approved"));
            Assert.That(history[0].LiftedAtUtc, Is.EqualTo(liftedAt));
            Assert.That(history[0].Issuer, Is.EqualTo("modA"));
            Assert.That(history[0].IssuedAtUtc, Is.EqualTo(now));
        });
    }

    /// <summary>Notices contain kind, EN/VI reasons, host-timezone end time, and exact UTC timestamp for all 6 kinds.</summary>
    [TestCase(BlockKind.Account, "Account login ban", "Khóa đăng nhập tài khoản")]
    [TestCase(BlockKind.Character, "Character entry ban", "Khóa vào nhân vật")]
    [TestCase(BlockKind.AccountMute, "Account chat mute", "Cấm chat tài khoản")]
    [TestCase(BlockKind.CharacterMute, "Character chat mute", "Cấm chat nhân vật")]
    [TestCase(BlockKind.Address, "Network address ban", "Khóa địa chỉ mạng")]
    [TestCase(BlockKind.Device, "Device ban", "Khóa thiết bị")]
    public void NoticeIncludesKindLanguagesHostTimeZoneAndExactUtc(BlockKind kind, string expectedEn, string expectedVi)
    {
        var issuedAt = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var endsAt = new DateTime(2027, 1, 1, 1, 30, 0, DateTimeKind.Utc);
        var blocks = new AccountBlocks { HostTimeZoneId = "Australia/Sydney" };
        var block = new AccountBlock("Rule violation", "Vi phạm quy định", "adminX", endsAt)
        {
            Kind = kind,
            IssuedAtUtc = issuedAt,
        };

        var notice = blocks.CreateNotice(block);
        using var doc = JsonDocument.Parse(notice.Json);
        var root = doc.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo(kind.ToString()));
            Assert.That(root.GetProperty("reasonEn").GetString(), Is.EqualTo("Rule violation"));
            Assert.That(root.GetProperty("reasonVi").GetString(), Is.EqualTo("Vi phạm quy định"));
            Assert.That(root.GetProperty("endUtc").GetString(), Is.EqualTo("2027-01-01T01:30:00Z"));
            Assert.That(root.GetProperty("endHost").GetString(), Does.Contain("2027-01-01 12:30:00 +11:00"));
            Assert.That(root.GetProperty("issuedBy").GetString(), Is.EqualTo("adminX"));
            Assert.That(notice.Text, Does.Contain(expectedEn).And.Contain("Rule violation").And.Contain("2027-01-01T01:30:00Z").And.Contain("12:30:00"));
            Assert.That(notice.VietnameseText, Does.Contain(expectedVi).And.Contain("Vi phạm quy định").And.Contain("2027-01-01T01:30:00Z").And.Contain("12:30:00"));
        });
    }

    /// <summary>Expired records stop blocking immediately at read time across all 6 kinds without any cleanup job.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExpiredRecordsStopImmediatelyAtReadTimeWithoutCleanupJobAsync()
    {
        var blocks = new AccountBlocks();
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddMinutes(10);

        foreach (var kind in Enum.GetValues<BlockKind>())
        {
            var key = kind switch
            {
                BlockKind.Address => "10.0.0.5",
                BlockKind.Device => "DEV-X",
                BlockKind.Character or BlockKind.CharacterMute => "HeroX",
                _ => "acctX",
            };
            await blocks.AddRecordAsync(key, new AccountBlock("Temp", "Tạm thời", "mod", end) { Kind = kind, IssuedAtUtc = start }, start).ConfigureAwait(false);
        }

        var justBefore = end.AddTicks(-1);
        Assert.Multiple(async () =>
        {
            Assert.That(await blocks.GetLoginBlockAsync("acctX", null, null, justBefore).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await blocks.GetLoginBlockAsync("other", "10.0.0.5", null, justBefore).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await blocks.GetLoginBlockAsync("other", null, "DEV-X", justBefore).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await blocks.GetCharacterBlockAsync("HeroX", justBefore).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await blocks.GetMuteAsync("acctX", null, justBefore).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await blocks.GetMuteAsync("other", "HeroX", justBefore).ConfigureAwait(false), Is.Not.Null);
        });

        Assert.Multiple(async () =>
        {
            Assert.That(await blocks.GetLoginBlockAsync("acctX", null, null, end).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.GetLoginBlockAsync("other", "10.0.0.5", null, end).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.GetLoginBlockAsync("other", null, "DEV-X", end).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.GetCharacterBlockAsync("HeroX", end).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.GetMuteAsync("acctX", null, end).ConfigureAwait(false), Is.Null);
            Assert.That(await blocks.GetMuteAsync("other", "HeroX", end).ConfigureAwait(false), Is.Null);
        });
    }

    /// <summary>An account login ban issued in one season holds across all four seasons (s6, s9, arena, classic) and merges without clobbering.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrossSeasonAccountBanHoldsAcrossAllFourSeasonsAsync()
    {
        var sharedFile = Path.Combine(this._tempDir, AccountBlocks.DefaultSharedAccountBansFileName);
        var keyPath = Path.Combine(this._tempDir, AccountBlocks.DefaultHmacKeyFileName);
        var sharedStore = new HnmoStateStore(season: null);
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        AccountBlocks CreateSeason(string season)
            => new(new HnmoStateStore(season), Path.Combine(this._tempDir, season, "hnmo-state.json"), sharedStore, sharedFile, keyPath);

        var s6 = CreateSeason("s6");
        var s9 = CreateSeason("s9");
        var arena = CreateSeason("arena");
        var classic = CreateSeason("classic");

        var banAlice = new AccountBlock("Shared ban", "Khóa liên máy chủ", "gm", now.AddHours(12)) { Kind = BlockKind.Account, IssuedAtUtc = now };
        var banBob = new AccountBlock("Second ban", "Khóa thứ hai", "gm", null) { Kind = BlockKind.Account, IssuedAtUtc = now };

        await s6.AddRecordAsync("alice", banAlice, now).ConfigureAwait(false);
        await s9.AddRecordAsync("bob", banBob, now).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(await s6.GetLoginBlockAsync("alice", null, null, now).ConfigureAwait(false), Is.EqualTo(banAlice));
            Assert.That(await s9.GetLoginBlockAsync("alice", null, null, now).ConfigureAwait(false), Is.EqualTo(banAlice));
            Assert.That(await arena.GetLoginBlockAsync("alice", null, null, now).ConfigureAwait(false), Is.EqualTo(banAlice));
            Assert.That(await classic.GetLoginBlockAsync("alice", null, null, now).ConfigureAwait(false), Is.EqualTo(banAlice));
            Assert.That(await classic.GetLoginBlockAsync("bob", null, null, now).ConfigureAwait(false), Is.EqualTo(banBob));
        });

        Assert.That(await arena.LiftAsync(BlockKind.Account, "alice", banAlice, "admin", "Unbanned", now.AddMinutes(5)).ConfigureAwait(false), Is.True);
        Assert.Multiple(async () =>
        {
            Assert.That(await s6.GetLoginBlockAsync("alice", null, null, now.AddMinutes(5)).ConfigureAwait(false), Is.Null);
            Assert.That(await s9.GetLoginBlockAsync("alice", null, null, now.AddMinutes(5)).ConfigureAwait(false), Is.Null);
            Assert.That(await classic.GetLoginBlockAsync("alice", null, null, now.AddMinutes(5)).ConfigureAwait(false), Is.Null);
            Assert.That(await s6.GetLoginBlockAsync("bob", null, null, now.AddMinutes(5)).ConfigureAwait(false), Is.EqualTo(banBob));
        });
    }

    /// <summary>Session kicker fires for active Account, Character, Address, and Device bans (matching IP/device by HMAC) and ignores mutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SessionKickerFiresForActiveBansAndIgnoresMutesAsync()
    {
        var blocks = new AccountBlocks();
        var fired = new List<ModerationBanIssued>();
        blocks.RegisterSessionKicker(issued =>
        {
            fired.Add(issued);
            return default;
        });

        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await blocks.AddRecordAsync("acct1", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.Account, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("Hero1", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.Character, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("203.0.113.9", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.Address, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("DEV-9", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.Device, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("acct1", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.AccountMute, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("Hero1", new("r", "l", "gm", now.AddMinutes(5)) { Kind = BlockKind.CharacterMute, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("old", new("r", "l", "gm", now.AddMinutes(-1)) { Kind = BlockKind.Account, IssuedAtUtc = now.AddMinutes(-5) }, now).ConfigureAwait(false);

        Assert.That(fired.Select(x => x.Kind), Is.EqualTo(new[] { BlockKind.Account, BlockKind.Character, BlockKind.Address, BlockKind.Device }));
        Assert.Multiple(() =>
        {
            Assert.That(fired[0].MatchesValue("ACCT1"), Is.True);
            Assert.That(fired[1].MatchesValue("hero1"), Is.True);
            Assert.That(fired[2].MatchesValue("::ffff:203.0.113.9"), Is.True);
            Assert.That(fired[2].MatchesValue("203.0.113.10"), Is.False);
            Assert.That(fired[3].MatchesValue("dev-9"), Is.True);
            Assert.That(fired[3].MatchesValue("dev-8"), Is.False);
        });
    }

    /// <summary>Live login, character entry, and chat enforcement paths all consult the moderation records and refuse active blocks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealLoginCharacterAndChatPathsEnforceAllKindsAsync()
    {
        var world = new PlayerWorld();
        var blocks = new AccountBlocks();
        world.AccountBlocks = blocks;
        world.Servers.Answers[nameof(HNMO.Interfaces.ILoginServer.TryLoginAsync)] = _ => true;
        var now = world.Clock.UtcNow;

        using (var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = "moduser";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw");
            var character = world.Character();
            character.Name = "ModHero";
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        // Character mute blocks chat.
        var (chatPlayer, chatViews) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var _ = chatPlayer.ConfigureAwait(false);
        chatPlayer.Account = new Account { LoginName = "moduser" };
        chatPlayer.SelectedCharacter!.Name = "ModHero";
        await blocks.AddRecordAsync("ModHero", new("No spam", "Không spam", "gm", now.AddMinutes(5)) { Kind = BlockKind.CharacterMute, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await new ChatMessageAction().ChatMessageAsync(chatPlayer, "ModHero", "hello", false).ConfigureAwait(false);
        Assert.That(chatViews.TakeLog().Any(l => l.Contains("Character chat mute", StringComparison.Ordinal)), Is.True);

        // Character entry ban refuses SelectCharacterAction.
        await blocks.AddRecordAsync("ModHero", new("Cheating", "Gian lận", "gm", now.AddMinutes(5)) { Kind = BlockKind.Character, IssuedAtUtc = now }, now).ConfigureAwait(false);
        var (selPlayer, selViews) = await world.LogInAsync().ConfigureAwait(false);
        await using var __ = selPlayer.ConfigureAwait(false);
        using (var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            selPlayer.Account = await ctx.GetAccountByLoginNameAsync("moduser").ConfigureAwait(false);
        }

        await new SelectCharacterAction().SelectCharacterAsync(selPlayer, "ModHero").ConfigureAwait(false);
        Assert.That(selViews.TakeLog().Any(l => l.Contains("Character entry ban", StringComparison.Ordinal)), Is.True);

        // Account login ban refuses LoginAction.
        await blocks.AddRecordAsync("moduser", new("RMT", "Giao dịch cấm", "gm", null) { Kind = BlockKind.Account, IssuedAtUtc = now }, now).ConfigureAwait(false);
        var loginViews = new PlayerViews();
        var loginPlayer = new Player(world, loginViews);
        await using var ___ = loginPlayer.ConfigureAwait(false);
        loginViews.Player = loginPlayer;
        await loginPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(loginPlayer, "moduser", "pw").ConfigureAwait(false);
        Assert.That(loginViews.TakeLog().Last(), Is.EqualTo($"login {LoginResult.AccountBlocked}"));
    }

    /// <summary>Deleting or replacing the host HMAC key leaves active account bans working, stops old address/device digests from matching, flags both in EN/VI operator lines, and logs a startup warning.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LostOrReplacedHostKeyFlagsUnverifiableEntriesAndLogsWarningAsync()
    {
        const string rawIp = "203.0.113.77";
        const string rawDevice = "HWID-KEYID-77";
        const string bannedAccount = "staybanned";

        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var keyPath = Path.Combine(this._tempDir, "moderation-hmac.key");
        var store = new HnmoStateStore();
        var now = DateTime.UtcNow;

        var original = new AccountBlocks(store, statePath, hmacKeyPath: keyPath);
        await original.AddRecordAsync(rawIp, new AccountBlock("IP abuse", "Lạm dụng IP", "admin1", now.AddHours(2)) { Kind = BlockKind.Address, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await original.AddRecordAsync(rawDevice, new AccountBlock("Device abuse", "Lạm dụng thiết bị", "admin1", null) { Kind = BlockKind.Device, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await original.AddRecordAsync(bannedAccount, new AccountBlock("Account ban", "Khóa tài khoản", "admin1", null) { Kind = BlockKind.Account, IssuedAtUtc = now }, now).ConfigureAwait(false);

        var persistedJson = await File.ReadAllTextAsync(statePath).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(original.KeyId, Has.Length.EqualTo(8));
            Assert.That(persistedJson, Does.Contain(original.KeyId));
            Assert.That(persistedJson, Does.Not.Contain(rawIp));
            Assert.That(persistedJson, Does.Not.Contain(rawDevice));
        });

        // Simulate a new computer or restored backup where the host key file is gone.
        File.Delete(keyPath);
        var logger = new RecordingLogger();
        var reloaded = new AccountBlocks(store, statePath, hmacKeyPath: keyPath, logger: logger);

        Assert.Multiple(async () =>
        {
            Assert.That(reloaded.KeyId, Is.Not.EqualTo(original.KeyId));
            Assert.That(await reloaded.GetLoginBlockAsync("other", rawIp, null, now).ConfigureAwait(false), Is.Null);
            Assert.That(await reloaded.GetLoginBlockAsync("other", null, rawDevice, now).ConfigureAwait(false), Is.Null);
            Assert.That(await reloaded.GetLoginBlockAsync(bannedAccount, null, null, now).ConfigureAwait(false), Is.Not.Null);
        });

        var enLines = reloaded.GetOperatorSummaryLines(vietnamese: false, now);
        var viLines = reloaded.GetOperatorSummaryLines(vietnamese: true, now);
        var enFlagged = enLines.Where(l => l.Contains("[UNVERIFIABLE — host key changed or lost; this entry can no longer match]", StringComparison.Ordinal)).ToList();
        var viFlagged = viLines.Where(l => l.Contains("[KHÔNG THỂ KIỂM TRA — khóa máy chủ đã đổi hoặc bị mất; mục này không còn khớp nữa]", StringComparison.Ordinal)).ToList();
        var accountLineEn = enLines.Single(l => l.Contains("Account ban", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(enFlagged, Has.Count.EqualTo(2));
            Assert.That(viFlagged, Has.Count.EqualTo(2));
            Assert.That(accountLineEn, Does.Not.Contain("UNVERIFIABLE"));
            Assert.That(logger.Warnings.Count, Is.EqualTo(1));
            Assert.That(logger.Warnings[0], Does.Contain("2").And.Contain(reloaded.KeyId));
        });
    }

    /// <summary>A wrong-length / corrupt host key file is never overwritten, logs an error, refuses new hashed writes, and flags active address/device records unverifiable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CorruptKeyFileIsNotOverwrittenAndFlagsEntriesUnverifiableAsync()
    {
        const string rawIp = "203.0.113.88";
        const string rawDevice = "HWID-CORRUPT-01";
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var keyPath = Path.Combine(this._tempDir, "moderation-hmac.key");
        var store = new HnmoStateStore();
        var now = DateTime.UtcNow;

        var original = new AccountBlocks(store, statePath, hmacKeyPath: keyPath);
        await original.AddRecordAsync(rawIp, new AccountBlock("IP ban", "Khóa IP", "admin1", now.AddHours(2)) { Kind = BlockKind.Address, IssuedAtUtc = now }, now).ConfigureAwait(false);
        await original.AddRecordAsync(rawDevice, new AccountBlock("Device ban", "Khóa thiết bị", "admin1", null) { Kind = BlockKind.Device, IssuedAtUtc = now }, now).ConfigureAwait(false);

        byte[] corruptBytes = [0x01, 0x02, 0x03, 0x04, 0x05];
        await File.WriteAllBytesAsync(keyPath, corruptBytes).ConfigureAwait(false);

        var logger = new RecordingLogger();
        var reloaded = new AccountBlocks(store, statePath, hmacKeyPath: keyPath, logger: logger);
        var bytesAfterLoad = await File.ReadAllBytesAsync(keyPath).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(bytesAfterLoad, Is.EqualTo(corruptBytes), "Corrupt/wrong-length key file must never be overwritten.");
            Assert.That(reloaded.IsHostKeyInvalid, Is.True);
            Assert.That(reloaded.KeyId, Is.Null);
            Assert.That(logger.Errors, Has.Count.EqualTo(1));
            Assert.That(logger.Errors[0], Does.Contain("kept untouched"));
        });

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await reloaded.AddRecordAsync("198.51.100.99", new AccountBlock("New IP", "IP mới", "admin1", null) { Kind = BlockKind.Address, IssuedAtUtc = now }, now).ConfigureAwait(false));

        Assert.Multiple(async () =>
        {
            Assert.That(await reloaded.GetLoginBlockAsync("other", rawIp, null, now).ConfigureAwait(false), Is.Null);
            Assert.That(await reloaded.GetLoginBlockAsync("other", null, rawDevice, now).ConfigureAwait(false), Is.Null);
        });

        var enLines = reloaded.GetOperatorSummaryLines(vietnamese: false, now);
        var viLines = reloaded.GetOperatorSummaryLines(vietnamese: true, now);
        Assert.Multiple(() =>
        {
            Assert.That(enLines.Count(l => l.Contains("can't verify: host key file is invalid/corrupt; kept untouched", StringComparison.Ordinal)), Is.EqualTo(2));
            Assert.That(viLines.Count(l => l.Contains("tệp khóa máy chủ không hợp lệ/bị hỏng; được giữ nguyên", StringComparison.Ordinal)), Is.EqualTo(2));
        });
    }

    /// <summary>When process 1 issues a shared Account ban, process 2's 15s periodic GameContext check detects it and kicks the online account immediately.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrossSeasonPeriodicCheckKicksOnlineAccountInOtherProcessAsync()
    {
        var sharedFile = Path.Combine(this._tempDir, AccountBlocks.DefaultSharedAccountBansFileName);
        var keyPath = Path.Combine(this._tempDir, AccountBlocks.DefaultHmacKeyFileName);
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var process1 = new AccountBlocks(new HnmoStateStore("s6"), Path.Combine(this._tempDir, "s6", "hnmo-state.json"), new HnmoStateStore(null), sharedFile, keyPath);
        var process2 = new AccountBlocks(new HnmoStateStore("s9"), Path.Combine(this._tempDir, "s9", "hnmo-state.json"), new HnmoStateStore(null), sharedFile, keyPath);

        var kicked = new List<ModerationBanIssued>();
        process2.RegisterSessionKicker(issued =>
        {
            kicked.Add(issued);
            return default;
        });

        var clock = new ManualClock { Shift = now - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        var plugInManager = new HNMO.Core.PlugIns.PlugInManager(null, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, new EmptyServiceProvider(), null);
        await using var game2 = new GameContext(
            new HNMO.Persistence.BasicModel.GameConfiguration(),
            new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider(),
            plugInManager,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            realm: RealmKind.SeasonNine,
            clock: clock)
        {
            AccountBlocks = process2,
        };

        game2.ResumePeriodicTasks();
        try
        {
            // Process 1 issues a shared Account ban while alice is online on Process 2.
            var ban = new AccountBlock("Cross-season ban", "Khóa liên mùa", "admin", null) { Kind = BlockKind.Account, IssuedAtUtc = now };
            await process1.AddRecordAsync("alice", ban, now).ConfigureAwait(false);
            Assert.That(kicked, Is.Empty, "Before the 15s tick, process 2 has not checked the shared file yet.");

            // Advance Process 2's clock by the shared-ban check interval (15s).
            clock.Advance(AccountBlocks.SharedAccountBanCheckInterval.TotalMilliseconds);
            Assert.That(() => kicked.Count, Is.EqualTo(1).After(2000, 10));
            Assert.Multiple(() =>
            {
                Assert.That(kicked[0].Kind, Is.EqualTo(BlockKind.Account));
                Assert.That(kicked[0].MatchesValue("ALICE"), Is.True);
            });
        }
        finally
        {
            await game2.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(clock.RunningDelays, Is.Zero);
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
            else if (logLevel >= LogLevel.Error)
            {
                this.Errors.Add(formatter(state, exception));
            }
        }
    }
}
