// <copyright file="GmGiftCommandGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Administration;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.ChatCommands;

/// <summary>Tests for <see cref="GmGiftCommandGate"/>, <see cref="GmPermissionStore"/>, <see cref="GmCommandPermissionCatalog"/>, and <see cref="GiftItemRegistry"/>.</summary>
[TestFixture]
internal sealed class GmGiftCommandGateTests : ChatCommandTestBase
{
    /// <summary>Catalog resolves OQ-01 short aliases and defaults unknown commands to EditCharacter.</summary>
    [Test]
    public void CatalogResolvesAliasesAndFallback()
    {
        Assert.That(GmCommandPermissionCatalog.Resolve("/killall"), Is.EqualTo(GmPermission.SpawnMonsterBoss));
        Assert.That(GmCommandPermissionCatalog.Resolve("/showids"), Is.EqualTo(GmPermission.SpawnMonsterBoss));
        Assert.That(GmCommandPermissionCatalog.Resolve("/skipwait"), Is.EqualTo(GmPermission.StartEvent));
        Assert.That(GmCommandPermissionCatalog.Resolve("/get"), Is.EqualTo(GmPermission.InspectInventory));
        Assert.That(GmCommandPermissionCatalog.Resolve("/set"), Is.EqualTo(GmPermission.EditCharacter));
        Assert.That(GmCommandPermissionCatalog.Resolve("/clearinv"), Is.EqualTo(GmPermission.EditCharacter));
        Assert.That(GmCommandPermissionCatalog.Resolve("/move"), Is.EqualTo(GmPermission.MoveSummonGoto));
        Assert.That(GmCommandPermissionCatalog.Resolve("/unknown_cmd"), Is.EqualTo(GmPermission.EditCharacter));
    }

    /// <summary>K3 gate blocks /set* for delegated GMs and allows full Host Admins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostOnlyCommandsRefusedForDelegatedGmAsync()
    {
        var store = new GmPermissionStore();
        store.AddHostAdmin("hostadmin");
        store.SetDelegatedPermissions("delegated", GmPermission.EditCharacter, GmPermission.MoveSummonGoto);
        var gate = new GmGiftCommandGate(store, new GiftItemRegistry());

        var setMoney = new SetMoneyChatCommandPlugIn();
        this.Admin.Account!.LoginName = "delegated";
        Assert.That(await gate.MayUseAsync(this.Admin, setMoney, "/setmoney 1000").ConfigureAwait(false), Is.False);
        Assert.That(await gate.MayUseAsync(this.Admin, new MoveChatCommandPlugIn(), "/move Bob 0 125 125").ConfigureAwait(false), Is.True);

        this.Admin.Account.LoginName = "hostadmin";
        Assert.That(await gate.MayUseAsync(this.Admin, setMoney, "/setmoney 1000").ConfigureAwait(false), Is.True);
        Assert.That(store.GetAuditSnapshot(), Is.Not.Empty);
    }

    /// <summary>Delegated GM /item requires a reason, enforces daily quota, and binds created items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DelegatedItemCreationRequiresReasonQuotaAndBindsAsync()
    {
        var store = new GmPermissionStore { DailyItemCreationLimit = 1 };
        store.AddHostAdmin("hostadmin");
        store.SetDelegatedPermissions("delegated", GmPermission.EditCharacter);
        var registry = new GiftItemRegistry();
        var gate = new GmGiftCommandGate(store, registry);

        var item = new Item { Serial = Guid.NewGuid() };
        this.Admin.Account!.LoginName = "delegated";

        Assert.That(await gate.MayCreateItemAsync(this.Admin, "   ").ConfigureAwait(false), Is.False);
        Assert.That(await gate.MayCreateItemAsync(this.Admin, "Event prize").ConfigureAwait(false), Is.True);
        await gate.NoteCreatedItemAsync(this.Admin, item, "Event prize").ConfigureAwait(false);

        Assert.That(registry.IsBound(item), Is.True);
        Assert.That(await gate.MayCreateItemAsync(this.Admin, "Second item").ConfigureAwait(false), Is.False);

        // Host admin is exempt from reason/quota and does not bind items.
        var hostItem = new Item { Serial = Guid.NewGuid() };
        this.Admin.Account.LoginName = "hostadmin";
        Assert.That(await gate.MayCreateItemAsync(this.Admin, null).ConfigureAwait(false), Is.True);
        await gate.NoteCreatedItemAsync(this.Admin, hostItem, null).ConfigureAwait(false);
        Assert.That(registry.IsBound(hostItem), Is.False);

        // PlayerRestrictions.Instance.IsBound delegates to GiftItemRegistry.Instance.
        var boundViaRestrictions = new Item { Serial = Guid.NewGuid() };
        Assert.That(PlayerRestrictions.Instance.IsBound(boundViaRestrictions), Is.False);
        PlayerRestrictions.Instance.Bind(boundViaRestrictions);
        Assert.That(PlayerRestrictions.Instance.IsBound(boundViaRestrictions), Is.True);
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
    }
}
