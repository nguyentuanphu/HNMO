// <copyright file="ClassicChatServerClientUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Buffers;
using System.IO.Pipelines;
using HNMO.DataModel.Configuration;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that Classic 0.97d selects and migrates its chat server endpoint to the open-source client
/// definition (106.3 English) so decryption uses <see cref="DefaultKeys.Xor32Key"/>.
/// </summary>
[TestFixture]
internal class ClassicChatServerClientUpdateTest
{
    /// <summary>Fresh Classic 0.97d initialization assigns (106, 3, English) to the chat server endpoint.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshClassicChatServerEndpointUsesOpenSourceClientAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var endpoint = (await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false))
            .SelectMany(s => s.Endpoints)
            .Single();

        Assert.That(endpoint.Client, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(endpoint.Client!.Season, Is.EqualTo(106));
            Assert.That(endpoint.Client.Episode, Is.EqualTo(3));
            Assert.That(endpoint.Client.Language, Is.EqualTo(ClientLanguage.English));
        });
    }

    /// <summary>Fresh Season 6 initialization keeps (6, 3, English) on the chat server endpoint.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshSeason6ChatServerEndpointKeepsSeason6ClientAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var endpoint = (await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false))
            .SelectMany(s => s.Endpoints)
            .Single();

        Assert.That(endpoint.Client, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(endpoint.Client!.Season, Is.EqualTo(6));
            Assert.That(endpoint.Client.Episode, Is.EqualTo(3));
            Assert.That(endpoint.Client.Language, Is.EqualTo(ClientLanguage.English));
        });
    }

    /// <summary>
    /// The mandatory Classic update re-points existing (0, 97, English) and null endpoints to (106, 3, English),
    /// is idempotent on repeated execution, and leaves endpoints untouched when the target client is missing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MandatoryUpdateRepointsLegacyAndNullEndpointsAndIsIdempotentAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();

        var classicClient = context.CreateNew<GameClientDefinition>();
        classicClient.Season = 0;
        classicClient.Episode = 97;
        classicClient.Language = ClientLanguage.English;

        var openSourceClient = context.CreateNew<GameClientDefinition>();
        openSourceClient.Season = 106;
        openSourceClient.Episode = 3;
        openSourceClient.Language = ClientLanguage.English;

        var legacyEndpoint = context.CreateNew<ChatServerEndpoint>();
        legacyEndpoint.Client = classicClient;
        legacyEndpoint.NetworkPort = 45980;

        var nullEndpoint = context.CreateNew<ChatServerEndpoint>();
        nullEndpoint.Client = null;
        nullEndpoint.NetworkPort = 45981;

        var alreadyFixedEndpoint = context.CreateNew<ChatServerEndpoint>();
        alreadyFixedEndpoint.Client = openSourceClient;
        alreadyFixedEndpoint.NetworkPort = 45982;
        await context.SaveChangesAsync().ConfigureAwait(false);

        var plugIn = new FixClassicChatServerClientUpdatePlugIn();
        Assert.Multiple(() =>
        {
            Assert.That(plugIn.IsMandatory, Is.True);
            Assert.That(plugIn.DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
        });

        await plugIn.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(legacyEndpoint.Client, Is.SameAs(openSourceClient));
            Assert.That(nullEndpoint.Client, Is.SameAs(openSourceClient));
            Assert.That(alreadyFixedEndpoint.Client, Is.SameAs(openSourceClient));
        });

        await plugIn.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(legacyEndpoint.Client, Is.SameAs(openSourceClient));
            Assert.That(nullEndpoint.Client, Is.SameAs(openSourceClient));
            Assert.That(alreadyFixedEndpoint.Client, Is.SameAs(openSourceClient));
        });
    }

    /// <summary>The mandatory Classic update is a no-op when the (106, 3, English) client definition is missing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MandatoryUpdateIsNoOpWhenOpenSourceClientMissingAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();

        var classicClient = context.CreateNew<GameClientDefinition>();
        classicClient.Season = 0;
        classicClient.Episode = 97;
        classicClient.Language = ClientLanguage.English;

        var endpoint = context.CreateNew<ChatServerEndpoint>();
        endpoint.Client = classicClient;
        endpoint.NetworkPort = 45980;
        await context.SaveChangesAsync().ConfigureAwait(false);

        await new FixClassicChatServerClientUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(endpoint.Client, Is.SameAs(classicClient));
    }

    /// <summary>
    /// A room-0 auth packet encrypted with <see cref="DefaultKeys.Xor32Key"/> decodes to room 0 with the
    /// (106, 3, English) encryption plugin, while the (0, 97, English) fallback decodes to room 37284.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Room0AuthPacketDecryptsCorrectlyForOpenSourceClientAndReproduces37284ForFallbackAsync()
    {
        // Ensures the network plugin assembly is loaded for PlugInManager discovery.
        _ = typeof(OpenSourceClientNetworkEncryptionFactoryPlugIn);
        var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<INetworkEncryptionFactoryPlugIn>();

        var openSourceFactory = plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(new ClientVersion(106, 3, ClientLanguage.English))
                                ?? plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);
        var classicFallbackFactory = plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(new ClientVersion(0, 97, ClientLanguage.English))
                                     ?? plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);

        Assert.That(openSourceFactory, Is.InstanceOf<OpenSourceClientNetworkEncryptionFactoryPlugIn>());
        Assert.That(classicFallbackFactory, Is.InstanceOf<PreSeason6NetworkEncryptionFactoryPlugIn>());

        var plainAuthPacket = new byte[16];
        plainAuthPacket[0] = 0xC1;
        plainAuthPacket[1] = 0x10;

        var encrypted = await EncryptWithDefaultXor32Async(plainAuthPacket).ConfigureAwait(false);
        var openSourceDecrypted = await DecryptWithFactoryAsync(openSourceFactory!, encrypted).ConfigureAwait(false);
        var fallbackDecrypted = await DecryptWithFactoryAsync(classicFallbackFactory!, encrypted).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(NumberConversionExtensions.MakeWord(openSourceDecrypted[4], openSourceDecrypted[5]), Is.EqualTo(0));
            Assert.That(NumberConversionExtensions.MakeWord(fallbackDecrypted[4], fallbackDecrypted[5]), Is.EqualTo(37284));
        });
    }

    private static async Task<byte[]> EncryptWithDefaultXor32Async(byte[] packet)
    {
        var wire = new Pipe();
        var encryptor = new PipelinedXor32Encryptor(wire.Writer);
        await encryptor.Writer.WriteAsync(packet).ConfigureAwait(false);
        await encryptor.Writer.CompleteAsync().ConfigureAwait(false);

        return await ReadSinglePacketAsync(wire.Reader, packet.Length).ConfigureAwait(false);
    }

    private static async Task<byte[]> DecryptWithFactoryAsync(INetworkEncryptionFactoryPlugIn factory, byte[] encryptedPacket)
    {
        var wire = new Pipe();
        var decryptor = factory.CreateDecryptor(wire.Reader, DataDirection.ClientToServer);
        Assert.That(decryptor, Is.Not.Null);

        await wire.Writer.WriteAsync(encryptedPacket).ConfigureAwait(false);
        await wire.Writer.CompleteAsync().ConfigureAwait(false);

        return await ReadSinglePacketAsync(decryptor!.Reader, encryptedPacket.Length).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadSinglePacketAsync(PipeReader reader, int expectedLength)
    {
        var output = new List<byte>(expectedLength);
        while (output.Count < expectedLength)
        {
            var result = await reader.ReadAsync().ConfigureAwait(false);
            foreach (var segment in result.Buffer)
            {
                output.AddRange(segment.ToArray());
            }

            reader.AdvanceTo(result.Buffer.End);
            if (result.IsCompleted)
            {
                break;
            }
        }

        return output.ToArray();
    }

    /// <summary>
    /// Fresh initialization assigns a deterministic <see cref="Guid"/> to the chat server endpoint via <c>SetGuid(0)</c>
    /// rather than leaving a random <see cref="Guid"/> when <see cref="ChatServerEndpoint"/> is created.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChatServerEndpointUsesDeterministicGuidAcrossInitializationsAsync()
    {
        var firstProvider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(firstProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var secondProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(secondProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var firstCtx = firstProvider.CreateNewContext();
        using var secondCtx = secondProvider.CreateNewContext();
        var firstEndpoint = (HNMO.Persistence.IIdentifiable)(await firstCtx.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).SelectMany(s => s.Endpoints).Single();
        var secondEndpoint = (HNMO.Persistence.IIdentifiable)(await secondCtx.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).SelectMany(s => s.Endpoints).Single();

        Assert.That(firstEndpoint.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(secondEndpoint.Id, Is.EqualTo(firstEndpoint.Id));
    }
}
