// <copyright file="DiscordCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using System.Text.RegularExpressions;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Views;
using HNMO.Persistence;

/// <summary>Tests for the command which links an account with a user of Discord, and for the codes.</summary>
[TestFixture]
internal sealed class DiscordCommandTests : ChatCommandTestBase
{
    private const string NotLinked = "BlueNormal: Your account isn't linked to Discord. Use /discord link to get a code for linking.";
    private const string Notifications = "BlueNormal: Direct messages in Discord about: {0}. Turn them on or off with /discord notify login, letter or friend.";

    private AccountLinkService Service => new(this.World);

    /// <summary>A player gets a code, which works once and in any case. Then it sees the link, and can remove it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LinkAsync()
    {
        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Is.EqualTo(NotLinked));
        var code = await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Is.EqualTo(NotLinked), "Nobody has entered the code yet.");
        Assert.That(await this.WriteAsync(this.Bob, "/discord notify login").ConfigureAwait(false), Is.EqualTo(NotLinked));
        Assert.That(await this.Service.CompleteLinkAsync("other", code, "77", "bobby").ConfigureAwait(false), Is.Null);
        var result = await this.Service.CompleteLinkAsync("discord", $" {code.ToLowerInvariant()} ", "77", "bobby").ConfigureAwait(false);
        Assert.That((result?.CharacterName, result?.PreviousUserId), Is.EqualTo(("Bob", (string?)null)));
        Assert.That(await this.Service.CompleteLinkAsync("discord", code, "78", "other").ConfigureAwait(false), Is.Null);

        Assert.That(
            await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false),
            Is.EqualTo("BlueNormal: Your account is linked to the Discord user bobby, who appears as Bob. Use /discord unlink to remove the link."));
        Assert.That(await this.WriteAsync(this.Bob, "/discord notify").ConfigureAwait(false), Is.EqualTo(string.Format(null, Notifications, "-")));
        Assert.That(await this.WriteAsync(this.Admin, "/discord").ConfigureAwait(false), Is.EqualTo(NotLinked));
        Assert.That(await this.WriteAsync(this.Admin, "/discord unlink").ConfigureAwait(false), Is.EqualTo(NotLinked));
        Assert.That(await this.WriteAsync(this.Bob, "/discord unlink").ConfigureAwait(false), Is.EqualTo("BlueNormal: Your account isn't linked to Discord anymore."));
        Assert.That(await this.WriteAsync(this.Bob, "/discord unlink").ConfigureAwait(false), Is.EqualTo(NotLinked));
        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Is.EqualTo(NotLinked));
    }

    /// <summary>A code can be entered for ten minutes, and only the last one counts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LifetimeAsync()
    {
        var first = await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
        this.World.Clock.Advance(30_000);
        var second = await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
        Assert.That(await this.Service.CompleteLinkAsync("discord", first, "77", "bobby").ConfigureAwait(false), Is.Null);
        this.World.Clock.Advance(600_001);
        Assert.That(await this.Service.CompleteLinkAsync("discord", second, "77", "bobby").ConfigureAwait(false), Is.Null);
        var third = await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
        this.World.Clock.Advance(599_000);
        Assert.That(await this.Service.CompleteLinkAsync("discord", third, "77", "bobby").ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>The next code takes half a minute, for each account by itself. If making it fails, the player doesn't wait.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CooldownAsync()
    {
        await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
        foreach (var (time, seconds) in new[] { (0, 30), (1_000, 29), (500, 29), (27_500, 1), (999, 1) })
        {
            this.World.Clock.Advance(time);
            Assert.That(await this.WriteAsync(this.Bob, "/discord link").ConfigureAwait(false), Is.EqualTo($"BlueNormal: Please wait {seconds} seconds before you ask for a new code."));
        }

        Assert.That(new DiscordIntegrationAction().TryStartLinkCode(this.Bob), Is.False, "The packet shares it.");
        await this.GetCodeAsync(this.Admin).ConfigureAwait(false);
        this.World.Clock.Advance(1);

        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        var real = this.World.PersistenceContextProvider;
        (provider.Root, provider.Inner, provider.IsFailing, provider.HasTypedContexts) = (provider, real, true, true);
        this.World.PersistenceContextProvider = proxy;
        Assert.That(await this.WriteAsync(this.Bob, "/discord link").ConfigureAwait(false), Is.Empty);
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        this.World.Logger.Errors.Clear();
        this.World.PersistenceContextProvider = real;
        await this.GetCodeAsync(this.Bob).ConfigureAwait(false);
    }

    /// <summary>Many players can get a code at the same time, but not without end. Those who waited long enough are forgotten.</summary>
    [Test]
    public void ManyPlayers()
    {
        var action = new DiscordIntegrationAction();
        this.World.Clock.Advance(3_600_000);
        var starts = (Dictionary<Guid, long>)typeof(DiscordIntegrationAction).GetField("Starts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var now = this.World.Clock.GetTimestamp();
        lock (starts)
        {
            starts.Clear();
            for (var i = 0; i < 8192; i++)
            {
                starts.Add(Guid.NewGuid(), i == 0 ? now - (31 * System.Diagnostics.Stopwatch.Frequency) : now);
            }
        }

        try
        {
            Assert.That(action.TryStartLinkCode(this.Bob), Is.True, "One has waited long enough.");
            Assert.That(action.TryStartLinkCode(this.Admin), Is.False);
            this.World.Clock.Advance(30_000);
            Assert.That(action.TryStartLinkCode(this.Admin), Is.True);
            Assert.That(starts, Has.Count.EqualTo(1));
        }
        finally
        {
            lock (starts)
            {
                starts.Clear();
            }
        }
    }

    /// <summary>With 256 players, those who waited long enough are forgotten already. One without an account has its own time.</summary>
    [Test]
    public void Forgetting()
    {
        var action = new DiscordIntegrationAction();
        this.World.Clock.Advance(3_600_000);
        var starts = (Dictionary<Guid, long>)typeof(DiscordIntegrationAction).GetField("Starts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        lock (starts)
        {
            starts.Clear();
            for (var i = 0; i < 256; i++)
            {
                starts.Add(Guid.NewGuid(), 0);
            }

            Assert.That(action.TryStartLinkCode(this.Bob), Is.True);
            Assert.That(starts, Has.Count.EqualTo(1));
            starts.Clear();
        }

        this.Bob.Account = null;
        Assert.That((action.TryStartLinkCode(this.Bob), action.TryStartLinkCode(this.Bob), starts.Count), Is.EqualTo((true, false, 0)));
        this.World.Clock.Advance(30_000);
        Assert.That(action.TryStartLinkCode(this.Bob), Is.True);
    }

    /// <summary>What changes about a link is stored at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoredAsync()
    {
        await this.Service.CompleteLinkAsync("discord", await this.GetCodeAsync(this.Bob).ConfigureAwait(false), "77", "bobby").ConfigureAwait(false);
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner, provider.HasTypedContexts) = (provider, this.World.PersistenceContextProvider, true);
        this.World.PersistenceContextProvider = proxy;
        foreach (var message in new[] { "/discord notify login", "/discord unlink" })
        {
            provider.Log.Clear();
            await this.WriteAsync(this.Bob, message).ConfigureAwait(false);
            Assert.That(provider.Log.Count(x => x == nameof(IContext.SaveChangesAsync)), Is.EqualTo(1), message);
        }
    }

    /// <summary>Each kind of notifications is switched by itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NotifyAsync()
    {
        await this.Service.CompleteLinkAsync("discord", await this.GetCodeAsync(this.Bob).ConfigureAwait(false), "77", "bobby").ConfigureAwait(false);
        foreach (var (kind, expected) in new[] { ("friend", "friend"), ("LOGIN", "login, friend"), ("letter", "login, letter, friend"), ("friend", "login, letter"), (string.Empty, "login, letter") })
        {
            Assert.That(await this.WriteAsync(this.Bob, $"/discord notify {kind}".TrimEnd()).ConfigureAwait(false), Is.EqualTo(string.Format(null, Notifications, expected)));
        }

        var link = await this.Service.FindAsync("discord", ((IIdentifiable)this.Bob.Account!).Id).ConfigureAwait(false);
        Assert.That(link!.Notifications, Is.EqualTo(AccountNotificationTypes.LoginAttempt | AccountNotificationTypes.LetterReceived));
    }

    /// <summary>A user has only one account. Who enters a code of another one changes to it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherAccountAsync()
    {
        await this.Service.CompleteLinkAsync("discord", await this.GetCodeAsync(this.Bob).ConfigureAwait(false), "77", "bobby").ConfigureAwait(false);
        await this.Service.CompleteLinkAsync("discord", await this.GetCodeAsync(this.Admin).ConfigureAwait(false), "77", "bobby").ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Is.EqualTo(NotLinked));
        Assert.That(await this.WriteAsync(this.Admin, "/discord").ConfigureAwait(false), Does.Contain("bobby, who appears as Admin."));
    }

    /// <summary>A user without a name is shown by the id, and a link without a character by a dash.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NamelessAsync()
    {
        await this.Service.CompleteLinkAsync("discord", await this.GetCodeAsync(this.Bob).ConfigureAwait(false), "77", null).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Does.Contain("Discord user 77, who appears as Bob."));
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(AccountExternalLink), false, this.World.Configuration))
        {
            (await context.GetAsync<AccountExternalLink>().ConfigureAwait(false)).Single().CharacterName = null;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await this.WriteAsync(this.Bob, "/discord").ConfigureAwait(false), Does.Contain("who appears as -."));
    }

    /// <summary>Who comes from the list of the characters is told which chats can be read in Discord, but not after a dialog.</summary>
    /// <param name="isGuild">Whether it's the chat of the guild.</param>
    /// <param name="isAlliance">Whether it's the chat of the alliance.</param>
    /// <returns>The task.</returns>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task NoticeAsync(bool isGuild, bool isAlliance)
    {
        this.World.DiscordSettings = new Mirrored(new() { IsGuildChatBridged = isGuild, IsAllianceChatBridged = isAlliance });
        var plugIn = new GuildChatBridgeNoticePlugIn();
        Log(this.Bob);
        await plugIn.PlayerStateChangedAsync(this.Bob, PlayerState.NpcDialogOpened, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(this.Bob, PlayerState.CharacterSelection, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(Log(this.Bob), Is.Empty);
        await plugIn.PlayerStateChangedAsync(this.Bob, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var expected = new[] { isGuild ? PlayerMessage.GuildChatMirrored : null, isAlliance ? PlayerMessage.AllianceChatMirrored : null }.OfType<string>();
        Assert.That(Log(this.Bob), Is.EqualTo(string.Join('|', expected.Select(x => $"BlueNormal: {x}"))));
    }

    /// <inheritdoc />
    protected override void Prepare() => this.Add<DiscordChatCommandPlugIn>();

    private async Task<string> GetCodeAsync(Player player)
    {
        var text = await this.WriteAsync(player, "/discord link").ConfigureAwait(false);
        var match = Regex.Match(text, "^BlueNormal: Your code to link Discord is ([A-HJ-NP-Z2-9]{8})\\. .* within 10 minutes\\.$");
        Assert.That(match.Success, Is.True, text);
        return match.Groups[1].Value;
    }

    private sealed class Mirrored(DiscordIntegrationInfo info) : IDiscordSettings
    {
        public ValueTask<DiscordIntegrationInfo> GetInfoAsync(Player player) => new(info);
    }
}
