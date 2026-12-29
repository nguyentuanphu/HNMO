// <copyright file="Chunk4AccountSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.ChatCommands;

/// <summary>Tests multi-ban storage, unban state recalculation, and deleted-name checks.</summary>
[TestFixture]
internal sealed class Chunk4AccountSafetyTests : ChatCommandTestBase
{
    /// <summary>Stores an account whose player is offline.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task StoreAccountAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = "target";
        account.State = AccountState.Banned;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Multi-ban storage tracks multiple records, prefers permanent then longest active, and updates HasOnlyEnded accurately.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiBanStorageTracksAndRecalculatesLongestActiveAsync()
    {
        var blocks = new AccountBlocks();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var ended = new AccountBlock("Old", "Cũ", "gm", now.AddMinutes(-5)) { Kind = BlockKind.Account };
        var shortBan = new AccountBlock("Short", "Ngắn", "gm", now.AddHours(1)) { Kind = BlockKind.Account };
        var longBan = new AccountBlock("Long", "Dài", "gm", now.AddHours(24)) { Kind = BlockKind.Account };
        var permBan = new AccountBlock("Perm", "Vĩnh viễn", "gm", null) { Kind = BlockKind.Account };

        await blocks.AddRecordAsync("target", ended, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("target", shortBan, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("target", longBan, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("target", permBan, now).ConfigureAwait(false);

        Assert.That(await blocks.GetActiveBlocksAsync(BlockKind.Account, "TARGET", now).ConfigureAwait(false), Has.Count.EqualTo(3));
        Assert.That(await blocks.GetLongestActiveBlockAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.EqualTo(permBan));
        Assert.That(await blocks.HasOnlyEndedAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.False);
        Assert.That(AccountBlocks.RecalculateAccountState(permBan), Is.EqualTo(AccountState.Banned));

        await blocks.RemoveAsync(BlockKind.Account, "target", permBan).ConfigureAwait(false);
        Assert.That(await blocks.GetLongestActiveBlockAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.EqualTo(longBan));
        Assert.That(AccountBlocks.RecalculateAccountState(longBan), Is.EqualTo(AccountState.TemporarilyBanned));

        await blocks.RemoveAsync(BlockKind.Account, "target", shortBan).ConfigureAwait(false);
        Assert.That(await blocks.GetLongestActiveBlockAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.EqualTo(longBan));

        await blocks.RemoveAsync(BlockKind.Account, "target", longBan).ConfigureAwait(false);
        Assert.That(await blocks.GetLongestActiveBlockAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.Null);
        Assert.That(await blocks.HasOnlyEndedAsync(BlockKind.Account, "target", now).ConfigureAwait(false), Is.True);
        Assert.That(AccountBlocks.RecalculateAccountState(null), Is.EqualTo(AccountState.Normal));
    }

    /// <summary>Lifting one ban via /unbanacc recalculates AccountState from the longest remaining active ban until all active bans are gone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnbanCommandRecalculatesAccountStateFromRemainingBansAsync()
    {
        this.Add<UnBanAccChatCommandPlugIn>();
        var blocks = new AccountBlocks();
        this.World.AccountBlocks = blocks;

        var now = this.World.Clock.UtcNow;
        var timedBan = new AccountBlock("Timed", "Có thời hạn", "gm", now.AddHours(6)) { Kind = BlockKind.Account };
        var permBan = new AccountBlock("Perm", "Vĩnh viễn", "gm", null) { Kind = BlockKind.Account };

        await blocks.AddRecordAsync("target", timedBan, now).ConfigureAwait(false);
        await blocks.AddRecordAsync("target", permBan, now).ConfigureAwait(false);

        // With permanent ban still active, account stays Banned.
        var msg1 = await this.WriteAsync(this.Admin, "/unbanacc target").ConfigureAwait(false);
        Assert.That(msg1, Does.Contain("remains Banned"));
        Assert.That((await this.ReadTargetAsync().ConfigureAwait(false)).State, Is.EqualTo(AccountState.Banned));

        // Lift permanent ban; timed ban remains, so account recalculates to TemporarilyBanned.
        await blocks.RemoveAsync(BlockKind.Account, "target", permBan).ConfigureAwait(false);
        var msg2 = await this.WriteAsync(this.Admin, "/unbanacc target").ConfigureAwait(false);
        Assert.That(msg2, Does.Contain("remains TemporarilyBanned"));
        Assert.That((await this.ReadTargetAsync().ConfigureAwait(false)).State, Is.EqualTo(AccountState.TemporarilyBanned));

        // Lift last active ban; account returns to Normal.
        await blocks.RemoveAsync(BlockKind.Account, "target", timedBan).ConfigureAwait(false);
        var msg3 = await this.WriteAsync(this.Admin, "/unbanacc target").ConfigureAwait(false);
        Assert.That(msg3, Is.EqualTo("BlueNormal: /unbanacc: The account target is no longer banned."));
        Assert.That((await this.ReadTargetAsync().ConfigureAwait(false)).State, Is.EqualTo(AccountState.Normal));
    }

    /// <summary>MarkDeleted and MarkDeletedAsync cause IsDeletedAsync to return true (case-insensitively) and block /unbanacc.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarkDeletedBlocksUnbanAndReportsDeletedAsync()
    {
        this.Add<UnBanAccChatCommandPlugIn>();
        var blocks = new AccountBlocks();
        this.World.AccountBlocks = blocks;

        Assert.That(await blocks.IsDeletedAsync("target").ConfigureAwait(false), Is.False);
        await blocks.MarkDeletedAsync("TARGET").ConfigureAwait(false);
        Assert.That(await blocks.IsDeletedAsync("target").ConfigureAwait(false), Is.True);

        var msg = await this.WriteAsync(this.Admin, "/unbanacc target").ConfigureAwait(false);
        Assert.That(msg, Is.EqualTo("BlueNormal: This account was deleted. It can only be restored in the admin panel."));
        Assert.That((await this.ReadTargetAsync().ConfigureAwait(false)).State, Is.EqualTo(AccountState.Banned));
    }

    private async Task<Account> ReadTargetAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        return (await context.GetAccountByLoginNameAsync("target").ConfigureAwait(false))!;
    }
}
