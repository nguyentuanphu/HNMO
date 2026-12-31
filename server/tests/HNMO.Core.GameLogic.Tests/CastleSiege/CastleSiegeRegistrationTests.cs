// <copyright file="CastleSiegeRegistrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the registration for the castle siege.</summary>
[TestFixture]
internal class CastleSiegeRegistrationTests : CastleSiegeTestBase
{
    /// <summary>Who can't register.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase("no guild", "siege register NoGuild")]
    [TestCase("member", "siege register InvalidGuild")]
    [TestCase("allied guild", "siege register InvalidGuild")]
    [TestCase("too late", "siege register NotRegistrationPeriod")]
    [TestCase("owner", "siege register IsDefender Lions")]
    [TestCase("low level", "siege register LevelInsufficient Lions")]
    [TestCase("too small", "siege register NotEnoughMembers Lions")]
    public async Task RefusedAsync(string reason, string expected)
    {
        var alliance = reason == "allied guild" ? await this.AddGuildAsync("Leaders").ConfigureAwait(false) : null;
        var guild = await this.AddGuildAsync("Lions", reason == "too small" ? 19 : 20, alliance: alliance).ConfigureAwait(false);
        if (reason == "owner")
        {
            await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, guild.Id)).ConfigureAwait(false);
        }

        await this.GoToAsync(reason == "too late" ? DayOfWeek.Tuesday : DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (player, views) = await this.ComeAsync(
            "Tester",
            reason == "no guild" ? 0u : alliance is null ? 1u : 2u,
            reason == "member" ? GuildPosition.AssistantMaster : GuildPosition.GuildMaster,
            level: reason == "low level" ? 199 : 200).ConfigureAwait(false);
        await TalkAsync(player, Guardsman).ConfigureAwait(false);
        await this.Siege.RegisterAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog().Select(x => x.Trim()), Is.EqualTo(new[] { expected }));
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Two guilds register, one gives up and comes back at the end of the list.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RegisterAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.AddGuildAsync("Bears").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (lion, lionViews) = await this.ComeAsync("Lion", 1).ConfigureAwait(false);
        var (bear, bearViews) = await this.ComeAsync("Bear", 2).ConfigureAwait(false);
        await TalkAsync(lion, Guardsman).ConfigureAwait(false);
        await TalkAsync(bear, Guardsman).ConfigureAwait(false);
        lionViews.TakeLog();
        bearViews.TakeLog();
        await this.Siege.ShowRegistrationAsync(lion).ConfigureAwait(false);
        await this.Siege.UnregisterAsync(lion, true).ConfigureAwait(false);
        await this.Siege.RegisterAsync(lion).ConfigureAwait(false);
        await this.Siege.RegisterAsync(lion).ConfigureAwait(false);
        await this.Siege.RegisterAsync(bear).ConfigureAwait(false);
        await this.Siege.ShowRegistrationAsync(bear).ConfigureAwait(false);
        await this.Siege.UnregisterAsync(lion, false).ConfigureAwait(false);
        await this.Siege.UnregisterAsync(lion, true).ConfigureAwait(false);
        await this.Siege.RegisterAsync(lion).ConfigureAwait(false);
        Assert.That(lionViews.TakeLog(), Is.EqualTo(new[]
        {
            "siege registration NotRegistered Lions 0 0", "siege unregister NotRegistered True Lions", "siege register Success Lions", "siege register AlreadyRegistered Lions",
            "siege unregister Success False Lions", "siege unregister NotRegistered True Lions", "siege register Success Lions",
        }));
        Assert.That(bearViews.TakeLog(), Is.EqualTo(new[] { "siege register Success Bears", "siege registration Registered Bears 0 2" }));
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Select(x => (x.GuildName, x.RegistrationOrder)), Is.EqualTo(new[] { ("Bears", 2), ("Lions", 3) }));
        await this.GoToAsync(DayOfWeek.Tuesday, "08:00").ConfigureAwait(false);
        await this.Siege.UnregisterAsync(lion, true).ConfigureAwait(false);
        Assert.That(lionViews.TakeLog().Select(x => x.Trim()), Is.EqualTo(new[] { "siege unregister WrongState True" }));
    }

    /// <summary>The master of the registered guild can hand in marks, one after the other. Other items and other times don't count.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarksAsync()
    {
        var lions = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.AddGuildAsync("Cubs", alliance: lions).ConfigureAwait(false);
        await this.AddGuildAsync("Bears").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Lion", 1).ConfigureAwait(false);
        await TalkAsync(master, Guardsman).ConfigureAwait(false);
        await this.Siege.RegisterAsync(master).ConfigureAwait(false);
        await AddMarkAsync(master, 12, 3, 3).ConfigureAwait(false);
        await AddMarkAsync(master, 13, 2, 1).ConfigureAwait(false);
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "siege mark Failed Lions 0" }));

        await this.GoToAsync(DayOfWeek.Wednesday, "15:00").ConfigureAwait(false);
        foreach (byte slot in new byte[] { 12, 13, 14, 12, 12, 12 })
        {
            await this.Siege.RegisterMarkAsync(master, slot).ConfigureAwait(false);
        }

        Assert.That(views.TakeLog().Where(x => x.StartsWith("siege", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "siege mark Success Lions 1", "siege mark IncorrectItem Lions 1", "siege mark IncorrectItem Lions 1", "siege mark Success Lions 2", "siege mark Success Lions 3", "siege mark IncorrectItem Lions 3",
        }));
        Assert.That(master.Inventory!.Items.Select(x => x.ItemSlot), Is.EqualTo(new byte[] { 13 }));
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.EqualTo(3));

        foreach (var (name, guild, position) in new[] { ("Lions", 1u, GuildPosition.AssistantMaster), ("Cubs", 2u, GuildPosition.GuildMaster), ("Bears", 3u, GuildPosition.GuildMaster) })
        {
            var (other, otherViews) = await this.ComeAsync("A" + name, guild, position).ConfigureAwait(false);
            await TalkAsync(other, Guardsman).ConfigureAwait(false);
            await AddMarkAsync(other, 12, 3, 1).ConfigureAwait(false);
            await this.Siege.RegisterMarkAsync(other, 12).ConfigureAwait(false);
            Assert.That(otherViews.TakeLog(), Is.EqualTo(new[] { $"siege mark GuildNotRegistered {name} 0" }));
            Assert.That(other.Inventory!.Items, Has.Exactly(1).Items);
        }
    }

    /// <summary>Alliances can change even during the battle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlliancesAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.AddGuildAsync("Bears").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        var (lion, views) = await this.ComeAsync("Lion", 1).ConfigureAwait(false);
        var (bear, _) = await this.ComeAsync("Bear", 2).ConfigureAwait(false);
        this.World.Servers.TakeLog();
        await new GuildRelationshipChangeAction().RequestLeaveAllianceAsync(lion).ConfigureAwait(false);
        await new GuildRelationshipChangeAction().RequestAsync(lion, bear.Id, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.Contains("FailedDuringCastleSiege"));
        Assert.That(this.World.Servers.TakeLog(), Has.One.StartsWith("RemoveAlliance"));
    }

    /// <summary>Registering a Sign of Lord is refused while a trade or crafting backup is open.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RegisterMarkRefusedWhileBackupInventoryOpenAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Lion", 1).ConfigureAwait(false);
        await TalkAsync(master, Guardsman).ConfigureAwait(false);
        await this.Siege.RegisterAsync(master).ConfigureAwait(false);
        await AddMarkAsync(master, 12, 3, 1).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Wednesday, "15:00").ConfigureAwait(false);
        _ = views.TakeLog();

        master.BackupInventory = new BackupItemStorage(master.Inventory!);
        try
        {
            await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        }
        finally
        {
            master.BackupInventory = null;
        }

        Assert.That(views.TakeLog().Where(x => x.StartsWith("siege", StringComparison.Ordinal)), Is.EqualTo(new[] { "siege mark Failed Lions 0" }));
        Assert.That(master.Inventory!.GetItem(12), Is.Not.Null);
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.Zero);
    }

    /// <summary>The guild which owns the castle can't end.</summary>
    /// <param name="isOwner">Whether the guild owns it.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DisbandAsync(bool isOwner)
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, isOwner ? guild.Id : Guid.NewGuid())).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (lion, _) = await this.ComeAsync("Lion", 1).ConfigureAwait(false);
        lion.Account!.SecurityCode = "1234";
        this.World.Servers.TakeLog();
        await new GuildKickPlayerAction().KickPlayerAsync(lion, "Lion", "1234").ConfigureAwait(false);
        Assert.That(this.World.Servers.TakeLog().Any(x => x.StartsWith("KickMember", StringComparison.Ordinal)), Is.EqualTo(!isOwner));
    }

    private static async Task AddMarkAsync(Player player, byte slot, byte level, int durability)
    {
        var item = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 21, Width = 1, Height = 1, Durability = 1 });
        (item.Level, item.Durability) = (level, durability);
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        ((PlayerViews)player.ViewPlugIns).TakeLog();
    }
}
