// <copyright file="DiscordChatCommandPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.GameLogic;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.Discord;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Tests for the <see cref="DiscordChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
public class DiscordChatCommandPlugInTest
{
    /// <summary>
    /// Tests that <c>/discord link</c> creates a pending link with the selected character,
    /// and that <c>/discord unlink</c> removes it.
    /// </summary>
    [Test]
    public async Task LinkCreatesCodeAndUnlinkRemovesItAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        var plugIn = new DiscordChatCommandPlugIn();

        await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
        var pendingLink = await this.GetLinkAsync(player).ConfigureAwait(false);
        await plugIn.HandleCommandAsync(player, "/discord unlink").ConfigureAwait(false);

        Assert.That(pendingLink, Is.Not.Null);
        Assert.That(pendingLink!.CodeHash, Is.Not.Null);
        Assert.That(pendingLink.ExternalUserId, Is.Null);
        Assert.That(pendingLink.CharacterName, Is.EqualTo("Hero"));
        Assert.That(await this.GetLinkAsync(player).ConfigureAwait(false), Is.Null);
    }

    /// <summary>
    /// Tests that <c>/discord notify</c> toggles the direct messages of a linked account.
    /// </summary>
    [Test]
    public async Task NotifyTogglesDirectMessagesAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new DiscordChatCommandPlugIn();
        var service = new AccountLinkService(() => player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration));
        var code = await service.CreateCodeAsync(player.Account!.GetId(), AccountLinkService.DiscordProvider, null).ConfigureAwait(false);
        await service.LinkAsync(AccountLinkService.DiscordProvider, code, "42", "hero").ConfigureAwait(false);

        await plugIn.HandleCommandAsync(player, "/discord notify letter").ConfigureAwait(false);
        await plugIn.HandleCommandAsync(player, "/discord notify friend").ConfigureAwait(false);
        await plugIn.HandleCommandAsync(player, "/discord notify letter").ConfigureAwait(false);

        Assert.That((await this.GetLinkAsync(player).ConfigureAwait(false))?.Notifications, Is.EqualTo(DataModel.Entities.AccountNotificationTypes.FriendOnline));
    }

    /// <summary>
    /// Tests that <c>/discord link</c> enforces the 30-second cooldown with localized EN and VI replies.
    /// </summary>
    /// <param name="cultureName">The player's UI culture.</param>
    /// <param name="expectedFragment">Expected localized cooldown text fragment.</param>
    [TestCase("en", "wait 30 seconds")]
    [TestCase("vi", "chờ 30 giây")]
    public async Task LinkIsRateLimitedAndLocalizedAsync(string cultureName, string expectedFragment)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        player.Account!.LanguageIsoCode = cultureName;
        player.Culture = CultureInfo.GetCultureInfo(cultureName);
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<Interfaces.MessageType>()))
            .Callback<string, Interfaces.MessageType>((message, _) => messages.Add(message))
            .Returns(ValueTask.CompletedTask);

        var time = new ManualTimeProvider();
        var action = new DiscordIntegrationAction(time);
        var plugIn = new DiscordChatCommandPlugIn(action);

        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
            var firstHash = (await this.GetLinkAsync(player).ConfigureAwait(false))!.CodeHash;

            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
            var secondHash = (await this.GetLinkAsync(player).ConfigureAwait(false))!.CodeHash;

            Assert.That(secondHash, Is.EqualTo(firstHash));
            Assert.That(messages[^1], Does.Contain(expectedFragment));

            time.Advance(DiscordIntegrationAction.LinkCodeCooldown);
            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
            var afterCooldownHash = (await this.GetLinkAsync(player).ConfigureAwait(false))!.CodeHash;
            Assert.That(afterCooldownHash, Is.Not.EqualTo(firstHash));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    /// <summary>
    /// Tests that the packet handler path and <c>/discord link</c> share the exact same cooldown state.
    /// </summary>
    [Test]
    public async Task LinkSharesCooldownWithPacketHandlerPathAsync()
    {
        var player1 = await CreatePlayerWithDiscordFeatureAsync().ConfigureAwait(false);
        await new DiscordIntegrationAction().RequestLinkCodeAsync(player1).ConfigureAwait(false);
        var hashAfterPacket = (await this.GetLinkAsync(player1).ConfigureAwait(false))!.CodeHash;

        await new DiscordChatCommandPlugIn().HandleCommandAsync(player1, "/discord link").ConfigureAwait(false);
        var hashAfterCommand = (await this.GetLinkAsync(player1).ConfigureAwait(false))!.CodeHash;
        Assert.That(hashAfterCommand, Is.EqualTo(hashAfterPacket));

        var player2 = await CreatePlayerWithDiscordFeatureAsync().ConfigureAwait(false);
        var results = new List<DiscordLinkCodeResult>();
        Mock.Get(player2.ViewPlugIns.GetPlugIn<IDiscordIntegrationViewPlugIn>()!)
            .Setup(v => v.ShowDiscordLinkCodeAsync(It.IsAny<DiscordLinkCodeResult>(), It.IsAny<string?>(), It.IsAny<TimeSpan>()))
            .Callback<DiscordLinkCodeResult, string?, TimeSpan>((result, _, _) => results.Add(result))
            .Returns(ValueTask.CompletedTask);

        await new DiscordChatCommandPlugIn().HandleCommandAsync(player2, "/discord link").ConfigureAwait(false);
        await new DiscordIntegrationAction().RequestLinkCodeAsync(player2).ConfigureAwait(false);

        Assert.That(results, Is.EqualTo(new[] { DiscordLinkCodeResult.TooSoon }));
    }

    /// <summary>
    /// Tests that link-code cooldown persists across reconnects for the same account ID
    /// and that passing <see cref="TimeProvider.System"/> shares state with the default constructor.
    /// </summary>
    [Test]
    public async Task LinkCooldownPersistsAcrossReconnectAndSharesSystemTimeProviderAsync()
    {
        var sharedAccountId = Guid.NewGuid();
        var player1 = await CreatePlayerWithDiscordFeatureAsync().ConfigureAwait(false);
        var account1 = new Mock<DataModel.Entities.Account>();
        account1.As<HNMO.Persistence.IIdentifiable>().SetupGet(a => a.Id).Returns(sharedAccountId);
        player1.Account = account1.Object;
        var reconnected = await CreatePlayerWithDiscordFeatureAsync().ConfigureAwait(false);
        var reconnectedAccount = new Mock<DataModel.Entities.Account>();
        reconnectedAccount.As<HNMO.Persistence.IIdentifiable>().SetupGet(a => a.Id).Returns(sharedAccountId);
        reconnected.Account = reconnectedAccount.Object;

        Assert.That(new DiscordIntegrationAction().TryStartLinkCode(player1), Is.True);
        Assert.That(new DiscordIntegrationAction(TimeProvider.System).TryStartLinkCode(reconnected), Is.False);
    }

    /// <summary>
    /// Tests that link-code cooldown uses monotonic time and reports remaining seconds even if wall-clock jumps backward.
    /// </summary>
    [Test]
    public async Task LinkCooldownUsesMonotonicTimeAndReportsRemainingSecondsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        player.Account!.LanguageIsoCode = "en";
        player.Culture = CultureInfo.GetCultureInfo("en");
        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<Interfaces.MessageType>()))
            .Callback<string, Interfaces.MessageType>((message, _) => messages.Add(message))
            .Returns(ValueTask.CompletedTask);

        var time = new ManualTimeProvider();
        var action = new DiscordIntegrationAction(time);
        var plugIn = new DiscordChatCommandPlugIn(action);

        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);

            // Simulate wall-clock jump backward while monotonic clock advances by 12 seconds.
            time.JumpWallClockBackward(TimeSpan.FromHours(1));
            time.AdvanceMonotonic(TimeSpan.FromSeconds(12));
            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("wait 18 seconds"));

            time.AdvanceMonotonic(TimeSpan.FromSeconds(18));
            await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
            Assert.That(messages[^1], Does.Contain("code to link Discord"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    /// <summary>
    /// Tests that a failed code creation releases the cooldown reservation so the player can retry immediately.
    /// </summary>
    [Test]
    public async Task LinkCooldownIsReleasedWhenCreateCodeThrowsAsync()
    {
        var shouldThrow = false;
        var createCodeAttempts = 0;
        var innerProvider = new Persistence.InMemory.InMemoryPersistenceContextProvider();
        var failingProvider = new Mock<IPersistenceContextProvider>();
        failingProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<DataModel.Configuration.GameConfiguration>()))
            .Returns((DataModel.Configuration.GameConfiguration config) =>
            {
                if (shouldThrow)
                {
                    createCodeAttempts++;
                    throw new InvalidOperationException("transient failure");
                }

                return innerProvider.CreateNewPlayerContext(config);
            });
        failingProvider.Setup(p => p.CreateNewContext(It.IsAny<DataModel.Configuration.GameConfiguration>()))
            .Returns((DataModel.Configuration.GameConfiguration config) => innerProvider.CreateNewContext(config));
        failingProvider.Setup(p => p.CreateNewConfigurationContext())
            .Returns(() => innerProvider.CreateNewConfigurationContext());
        failingProvider.Setup(p => p.CreateNewGuildContext())
            .Returns(() => innerProvider.CreateNewGuildContext());
        failingProvider.Setup(p => p.CreateNewFriendServerContext())
            .Returns(() => innerProvider.CreateNewFriendServerContext());
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfiguration, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var failingContext = new GameContext(
            gameConfiguration,
            failingProvider.Object,
            mapInitializer,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            new PlugIns.PlugInManager(null, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = failingContext.PlugInManager;
        mapInitializer.PathFinderPool = failingContext.PathFinderPool;
        var player = await PlayerTestHelper.CreatePlayerAsync(failingContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";

        var time = new ManualTimeProvider();
        var action = new DiscordIntegrationAction(time);
        var plugIn = new DiscordChatCommandPlugIn(action);

        shouldThrow = true;
        await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
        Assert.That(createCodeAttempts, Is.EqualTo(1));

        // Cooldown must not be consumed after failure, so a retry succeeds immediately.
        shouldThrow = false;
        await plugIn.HandleCommandAsync(player, "/discord link").ConfigureAwait(false);
        Assert.That(await this.GetLinkAsync(player).ConfigureAwait(false), Is.Not.Null);
    }

    private static async Task<Player> CreatePlayerWithDiscordFeatureAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Hero";
        player.GameContext.FeaturePlugIns.AddPlugIn(
            new DiscordIntegrationFeaturePlugIn { Configuration = new DiscordIntegrationConfiguration() },
            true);
        return player;
    }

    private async Task<DataModel.Entities.AccountExternalLink?> GetLinkAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return await context.GetAccountExternalLinkAsync(player.Account!.GetId(), AccountLinkService.DiscordProvider).ConfigureAwait(false);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 21, 6, 0, 0, TimeSpan.Zero);
        private long _timestamp = 1_000_000_000;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => this._now;

        public override long GetTimestamp() => this._timestamp;

        public void Advance(TimeSpan duration)
        {
            this._now += duration;
            this._timestamp += duration.Ticks;
        }

        public void AdvanceMonotonic(TimeSpan duration) => this._timestamp += duration.Ticks;

        public void JumpWallClockBackward(TimeSpan duration) => this._now -= duration;
    }
}
