// <copyright file="HostVsPlayerAuthGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Proves that game login (<see cref="LoginAction"/>, <see cref="WebLoginTicketStore"/>) and
/// <see cref="HostVsPlayerAuthGuard"/> strictly refuse Hub admin relay assertions (<c>purpose: "admin"</c>),
/// Hub host-link receipts, and Hub host account tokens while permitting normal player credentials.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostVsPlayerAuthGuardTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousStateFile;
    private string _previousMachine = string.Empty;
    private string _previousLegacyMachine = string.Empty;
    private string _previousFolder = string.Empty;
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private readonly List<GameServerContext> _contexts = [];

    /// <summary>Sets up an isolated save directory and host link token.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-host-player-sep-");
        this._previousStateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "0123456789abcdef";
        this._previousLegacyMachine = DeveloperHub.LegacyMachineId;
        DeveloperHub.LegacyMachineId = string.Empty;
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder0011223344";
        DeveloperHub.ResetMemoryState();

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = gen.GenerateKeyPair();
        using var w = new StringWriter();
        new PemWriter(w).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(w.ToString());
    }

    /// <summary>Cleans up temp folder and restores state.</summary>
    /// <returns>Async cleanup task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var ctx in this._contexts)
        {
            await ctx.DisposeAsync().ConfigureAwait(false);
        }

        this._contexts.Clear();
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.LegacyMachineId = this._previousLegacyMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// <see cref="HostVsPlayerAuthGuard"/> refuses admin relay assertions (<c>purpose: "admin"</c>),
    /// signed host-link receipts, and Hub account tokens, while allowing standard player Google ID tokens and passwords.
    /// </summary>
    [Test]
    public void GuardRefusesAdminRelayAssertionsReceiptsAndHubTokensButAllowsPlayerTokens()
    {
        var claimPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["accountId"] = "acc_1",
            ["authMethods"] = new JsonArray("google"),
        }.ToJsonString())).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var accountToken = $"{claimPayload}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}";
        var relayAssertionJwt = CreateBase64UrlJwt(new JsonObject
        {
            ["typ"] = "hnmo-admin-oidc-v1",
            ["purpose"] = "admin",
            ["iss"] = "https://hub.example",
            ["sub"] = "google-sub-1",
            ["email"] = "owner@gmail.com",
            ["emailVerified"] = true,
        });
        var relayAssertionJson = new JsonObject
        {
            ["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject
            {
                ["typ"] = "hnmo-admin-oidc-v1",
                ["purpose"] = "admin",
                ["sub"] = "google-sub-1",
            }.ToJsonString())),
            ["signature"] = "sig==",
        }.ToJsonString();

        var receiptPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_1",
            ["machine"] = "0123456789abcdef",
            ["rev"] = 1,
            ["unlimitedSeasons"] = true,
        }.ToJsonString()));

        Assert.Multiple(() =>
        {
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(relayAssertionJwt, DeveloperHub.StateFile, out _), Is.True);
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(relayAssertionJson, DeveloperHub.StateFile, out _), Is.True);
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(receiptPayload, DeveloperHub.StateFile, out _), Is.True);
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(accountToken, DeveloperHub.StateFile, out _), Is.True);
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin("Bearer " + accountToken, DeveloperHub.StateFile, out _), Is.True);
        });

        // Persisted opaque HostAccountToken (even without JSON structure inside) must also be refused.
        var opaqueHubToken = $"hub-opaque-{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}";
        var (validPayload, validSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_1",
            ["maskedEmail"] = "o***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        Assert.That(
            HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(DeveloperHub.StateFile!, validPayload, validSig, null, opaqueHubToken, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId, DeveloperHub.FolderCode, DateTimeOffset.UtcNow, this._publicKeyPem, out _),
            Is.True);
        Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(opaqueHubToken, DeveloperHub.StateFile, out _), Is.True);

        // Normal player password and normal player Google OIDC JWT must NOT be blocked.
        var playerGoogleJwt = CreateBase64UrlJwt(new JsonObject
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = "player-google-client-id.apps.googleusercontent.com",
            ["sub"] = "player-sub-99",
            ["email"] = "player@gmail.com",
            ["email_verified"] = true,
        });
        Assert.Multiple(() =>
        {
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin("PlayerPass#123", DeveloperHub.StateFile, out _), Is.False);
            Assert.That(HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(playerGoogleJwt, DeveloperHub.StateFile, out _), Is.False);
        });
    }

    /// <summary>
    /// <see cref="LoginAction.LoginAsync"/>, <see cref="LoginAction.LoginWithTicketAsync"/>, and
    /// <see cref="WebLoginTicketStore"/> cleanly refuse Hub relay assertions (<c>purpose: "admin"</c>) and Hub account tokens
    /// before touching account persistence or ticket redemption.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task GameLoginAndTicketStoreRefuseHubRelayAssertionsAndHubTokensAsync()
    {
        var persistedHubToken = $"hub-session-{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}";
        var (validPayload, validSig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_g",
            ["maskedEmail"] = "g***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = "0123456789abcdef",
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(DeveloperHub.StateFile!, validPayload, validSig, null, persistedHubToken, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId, DeveloperHub.FolderCode, DateTimeOffset.UtcNow, this._publicKeyPem, out _);

        var relayJwt = CreateBase64UrlJwt(new JsonObject
        {
            ["typ"] = "hnmo-admin-oidc-v1",
            ["purpose"] = "admin",
            ["sub"] = "admin-google",
            ["email"] = "admin@gmail.com",
        });

        var loginServer = new LoginServer.LoginServer();
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext
            .Setup(c => c.GetAccountByLoginNameAsync("player1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Persistence.BasicModel.Account { LoginName = "player1", State = AccountState.Normal });
        var gameContext = this.CreateGameServerContext(playerContext.Object, loginServer);
        var loginAction = new LoginAction();
        var ticketStore = new WebLoginTicketStore();

        var p1 = await CreatePlayerAtLoginScreenAsync(gameContext).ConfigureAwait(false);
        await loginAction.LoginAsync(p1, "player1", relayJwt).ConfigureAwait(false);
        Mock.Get(p1.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Once);
        playerContext.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        var p2 = await CreatePlayerAtLoginScreenAsync(gameContext).ConfigureAwait(false);
        await loginAction.LoginWithTicketAsync(p2, "player1", persistedHubToken, ticketStore).ConfigureAwait(false);
        Mock.Get(p2.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Once);

        var p3 = await CreatePlayerAtLoginScreenAsync(gameContext).ConfigureAwait(false);
        await loginAction.LoginWithTicketAsync(p3, "player1", relayJwt, ticketStore).ConfigureAwait(false);
        Mock.Get(p3.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Once);

        Assert.That(ticketStore.TryRedeem("player1", relayJwt), Is.False);
        Assert.That(ticketStore.TryRedeem("player1", persistedHubToken), Is.False);
        Assert.That(ticketStore.TryRedeemScoped("player1", relayJwt, "srv-1", "s6").Ok, Is.False);
    }

    private static string CreateBase64UrlJwt(JsonObject payload)
    {
        static string B64Url(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"{B64Url("{\"alg\":\"EdDSA\",\"typ\":\"JWT\"}")}.{B64Url(payload.ToJsonString())}.fakesig";
    }

    private static async ValueTask<Player> CreatePlayerAtLoginScreenAsync(GameServerContext gameContext)
    {
        var player = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private GameServerContext CreateGameServerContext(IPlayerContext playerContext, ILoginServer loginServer)
    {
        var gameConfiguration = new Persistence.BasicModel.GameConfiguration();
        gameConfiguration.Maps.Add(new Persistence.BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
        var mapInitializer = new MapInitializer(gameConfiguration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var context = new GameServerContext(
            new Persistence.BasicModel.GameServerDefinition
            {
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 10 },
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            loginServer,
            new Mock<IFriendServer>().Object,
            LoginTestSetup.CreatePersistence(playerContext),
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        this._contexts.Add(context);
        return context;
    }

    private (string Payload, string Signature) SignReceipt(JsonObject claims)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var prefixBytes = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n");
        var signedMessage = new byte[prefixBytes.Length + payloadBytes.Length];
        prefixBytes.CopyTo(signedMessage, 0);
        payloadBytes.CopyTo(signedMessage, prefixBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(signedMessage, 0, signedMessage.Length);
        return (Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signer.GenerateSignature()));
    }
}
