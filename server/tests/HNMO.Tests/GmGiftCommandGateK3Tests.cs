// <copyright file="GmGiftCommandGateK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;

/// <summary>
/// K3: GM chat commands that give zen, points or stats only change anything when the gift check allows them, and every
/// use and refused use lands in the GM command log.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GmGiftCommandGateK3Tests
{
    private string _settingsFile = string.Empty;

    /// <summary>Starts every test with an empty log, no admin panel and a temporary host settings file.</summary>
    [SetUp]
    public void SetUp()
    {
        GmCommandLogRegistry.ResetForTests();
        GmGiftCommandGate.Authority = null;
        this._settingsFile = Path.Combine(Path.GetTempPath(), $"hnmo-k3-gm-{Guid.NewGuid():N}.json");
        // K3 review #9: the host's game accounts are named explicitly; the admin login is never compared to a game login.
        HostSettingsStore.Save(this._settingsFile, new HostSettings { HostLoginName = "owner-admin", HostGameAccounts = ["owner"] });
        GmGiftCommandGate.HostSettingsPathOverride = this._settingsFile;
    }

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void TearDown()
    {
        GmGiftCommandGate.Authority = null;
        GmGiftCommandGate.HostSettingsPathOverride = null;
        GmCommandLogRegistry.ResetForTests();
        File.Delete(this._settingsFile);
    }

    /// <summary>An allowed command changes the character and is logged as allowed, with what it asked for.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AnAllowedCommandIsAppliedAndLoggedAsync()
    {
        var authority = new FakeAuthority(null);
        GmGiftCommandGate.Authority = authority;
        var gm = await CreateGmAsync("owner").ConfigureAwait(false);

        await new SetLevelUpPointsChatCommandPlugIn().HandleCommandAsync(gm, "/setleveluppoints 123").ConfigureAwait(false);

        Assert.That(gm.SelectedCharacter!.LevelUpPoints, Is.EqualTo(123));
        Assert.That(authority.Calls.Single(), Is.EqualTo(("owner", "/setleveluppoints", true)));
        var row = GmCommandLogRegistry.Store.ReadPage(0, 10).Items.Single();
        Assert.That(row.Outcome, Is.EqualTo(GmGiftCommandGate.Allowed));
        Assert.That(row.AccountLogin, Is.EqualTo("owner"));
        Assert.That(row.Command, Is.EqualTo("/setleveluppoints"));
        Assert.That(row.Values, Is.EqualTo("levelUpPoints=123"));
        Assert.That(row.Target, Is.EqualTo(gm.SelectedCharacter.Name));
    }

    /// <summary>A refused command changes nothing and is logged as refused, with the reason it was refused.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ARefusedCommandChangesNothingAndIsLoggedAsync()
    {
        GmGiftCommandGate.Authority = new FakeAuthority("Only the host account may use this command.");
        var gm = await CreateGmAsync("plaingm").ConfigureAwait(false);
        gm.SelectedCharacter!.LevelUpPoints = 7;

        await new SetLevelUpPointsChatCommandPlugIn().HandleCommandAsync(gm, "/setleveluppoints 50000").ConfigureAwait(false);

        Assert.That(gm.SelectedCharacter.LevelUpPoints, Is.EqualTo(7));
        var row = GmCommandLogRegistry.Store.ReadPage(0, 10).Items.Single();
        Assert.That(row.Outcome, Is.EqualTo(GmGiftCommandGate.Refused));
        Assert.That(row.RefusalReason, Does.Contain("host"));
    }

    /// <summary>When the check itself fails, the command is refused (fail closed) and logged.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AFailingCheckRefusesAsync()
    {
        GmGiftCommandGate.Authority = new ThrowingAuthority();
        var gm = await CreateGmAsync("owner").ConfigureAwait(false);
        gm.SelectedCharacter!.LevelUpPoints = 7;

        await new SetLevelUpPointsChatCommandPlugIn().HandleCommandAsync(gm, "/setleveluppoints 50000").ConfigureAwait(false);

        Assert.That(gm.SelectedCharacter.LevelUpPoints, Is.EqualTo(7));
        Assert.That(GmCommandLogRegistry.Store.ReadPage(0, 10).Items.Single().Outcome, Is.EqualTo(GmGiftCommandGate.Refused));
    }

    /// <summary>
    /// Without the admin panel only the saved host may use the commands; a plain GM, and an account named "admin",
    /// are refused.
    /// </summary>
    /// <param name="login">The GM's account login.</param>
    /// <param name="allowed">Whether the command should go through.</param>
    /// <returns>The test task.</returns>
    [TestCase("owner", true)]
    [TestCase("plaingm", false)]
    [TestCase("admin", false)]
    [TestCase("owner-admin", false)]
    public async Task WithoutThePanelOnlyTheHostMayAsync(string login, bool allowed)
    {
        var gm = await CreateGmAsync(login).ConfigureAwait(false);
        gm.SelectedCharacter!.LevelUpPoints = 7;

        await new SetLevelUpPointsChatCommandPlugIn().HandleCommandAsync(gm, "/setleveluppoints 99").ConfigureAwait(false);

        Assert.That(gm.SelectedCharacter.LevelUpPoints, Is.EqualTo(allowed ? 99 : 7));
        Assert.That(GmCommandLogRegistry.Store.ReadPage(0, 10).Items.Single().Outcome, Is.EqualTo(allowed ? GmGiftCommandGate.Allowed : GmGiftCommandGate.Refused));
    }

    /// <summary>
    /// K3 review #8: <c>/item</c> puts the item into the GM's own bag with a gift tag (never onto the ground); a GM
    /// that is not a host game account gets nothing.
    /// </summary>
    /// <param name="login">The GM's account login.</param>
    /// <param name="allowed">Whether the command should go through.</param>
    /// <returns>The test task.</returns>
    [TestCase("owner", true)]
    [TestCase("owner-admin", false)]
    public async Task ItemGoesIntoTheGmsBagAsync(string login, bool allowed)
    {
        HostSettingsStore.Save(this._settingsFile, new HostSettings { HostLoginName = "owner-admin", HostGameAccounts = ["owner"], GmItemChatCommandEnabled = true, GiftBoundByDefault = true });
        var previous = ItemChatCommandPlugIn.HostSettingsPathOverride;
        ItemChatCommandPlugIn.HostSettingsPathOverride = this._settingsFile;
        GiftItemRegistry.ResetForTests();
        try
        {
            var context = GameContextTestHelper.CreateGameContext([]);
            var gm = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            gm.Account!.LoginName = login;
            gm.SelectedCharacter!.CharacterStatus = HNMO.DataModel.Entities.CharacterStatus.GameMaster;
            var bless = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 };
            context.Configuration.Items.Add(bless);
            var before = gm.Inventory!.Items.Count();

            await new ItemChatCommandPlugIn().HandleCommandAsync(gm, "/item 14 13").ConfigureAwait(false);

            var given = gm.Inventory.Items.Where(i => i.Definition == bless).ToList();
            Assert.That(given, Has.Count.EqualTo(allowed ? 1 : 0));
            Assert.That(gm.Inventory.Items.Count(), Is.EqualTo(before + (allowed ? 1 : 0)));
            if (allowed)
            {
                var tag = GiftItemRegistry.GetTag(given.Single().Serial);
                Assert.That(tag, Is.Not.Null);
                Assert.That(tag!.IsBound, Is.True);
                Assert.That(tag.GrantedBy, Is.EqualTo("owner"));
            }
        }
        finally
        {
            ItemChatCommandPlugIn.HostSettingsPathOverride = previous;
            GiftItemRegistry.ResetForTests();
        }
    }

    private static async Task<Player> CreateGmAsync(string login)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LoginName = login;
        return player;
    }

    private sealed class FakeAuthority(string? refusal) : IGmGiftAuthority
    {
        public List<(string Login, string Command, bool HostOnly)> Calls { get; } = [];

        public ValueTask<string?> CheckAsync(string accountLogin, string command, string target, string values, string? reason, long itemCount, long coinCount, bool hostOnly, CancellationToken cancellationToken = default)
        {
            this.Calls.Add((accountLogin, command, hostOnly));
            return ValueTask.FromResult(refusal);
        }
    }

    private sealed class ThrowingAuthority : IGmGiftAuthority
    {
        public ValueTask<string?> CheckAsync(string accountLogin, string command, string target, string values, string? reason, long itemCount, long coinCount, bool hostOnly, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("audit database is down");
    }
}
