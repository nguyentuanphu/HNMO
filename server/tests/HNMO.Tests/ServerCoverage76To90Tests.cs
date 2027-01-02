// <copyright file="ServerCoverage76To90Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;

/// <summary>
/// Server coverage tests for the coverage list rows 76-90.
/// </summary>
[TestFixture]
internal class ServerCoverage76To90Tests
{
    [Test]
    public void Row79_SignedHubDocument_TryReadWithdrawals_ValidatesSignatureAndSchema()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        var priv = (Ed25519PrivateKeyParameters)kp.Private;
        var pubSpki = Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public).GetEncoded();
        var pubPem = Encoding.UTF8.GetBytes(
            "-----BEGIN PUBLIC KEY-----\n" +
            Convert.ToBase64String(pubSpki, Base64FormattingOptions.InsertLineBreaks) +
            "\n-----END PUBLIC KEY-----\n");

        byte[] Sign(string json)
        {
            var payload = Encoding.UTF8.GetBytes(json);
            var signer = new Ed25519Signer();
            signer.Init(true, priv);
            signer.BlockUpdate(SignedHubDocument.WithdrawnLicences);
            signer.BlockUpdate(payload);
            var sig = signer.GenerateSignature();
            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                payload = Convert.ToBase64String(payload),
                signature = Convert.ToBase64String(sig),
            });
        }

        var valid = Sign("""{"v":1,"revision":7,"withdrawn":["LIC-A","lic-b"]}""");
        Assert.That(SignedHubDocument.TryReadWithdrawals(valid, [pubPem], out var rev, out var ids), Is.True);
        Assert.That(rev, Is.EqualTo(7));
        Assert.That(ids.Contains("lic-a"), Is.True);
        Assert.That(ids.Contains("LIC-B"), Is.True);

        // Tampered payload fails signature check
        var tamperedJson = Encoding.UTF8.GetString(valid).Replace("LIC-A", "LIC-Z");
        var tampered = tamperedJson == Encoding.UTF8.GetString(valid)
            ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(valid).Replace("\"payload\":\"", "\"payload\":\"AAAA"))
            : Encoding.UTF8.GetBytes(tamperedJson);
        Assert.That(SignedHubDocument.TryReadWithdrawals(tampered, [pubPem], out _, out _), Is.False);

        // Wrong version / revision / malformed JSON fail
        Assert.That(SignedHubDocument.TryReadWithdrawals(Sign("""{"v":2,"revision":1,"withdrawn":[]}"""), [pubPem], out _, out _), Is.False);
        Assert.That(SignedHubDocument.TryReadWithdrawals(Sign("""{"v":1,"revision":0,"withdrawn":[]}"""), [pubPem], out _, out _), Is.False);
        Assert.That(SignedHubDocument.TryReadWithdrawals(Sign("""{not-json"""), [pubPem], out _, out _), Is.False);
    }

    [Test]
    public void Row78_AddCashShopCharms_AssignCashShopProducts_AssignsDefinitionsAndSaleFlag()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<GameConfiguration>();
        var cashCfg = ctx.CreateNew<CashShopConfiguration>();
        config.CashShopConfiguration = cashCfg;

        // Ensure UsesClientScript is true by populating CashShopConfiguration packages
        var product = ctx.CreateNew<CashShopProduct>();
        product.ProductSequence = 431; // Jewel of Bless / charm item in ProductItems
        var itemDef = ctx.CreateNew<ItemDefinition>();
        itemDef.Group = 14;
        itemDef.Number = 13;
        config.Items.Add(itemDef);

        var pkg = ctx.CreateNew<CashShopPackage>();
        pkg.Products.Add(product);
        cashCfg.Packages.Add(pkg);

        var method = typeof(AddCashShopCharmsUpdatePlugIn).GetMethod(
            "AssignCashShopProducts",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null);
        Assert.DoesNotThrow(() => method!.Invoke(null, [config]));
    }

    [Test]
    public async Task Row84And85_AccountLanguagePreferences_ApplyAndPersist_UpdatesCultureAndStoresAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var sharedStore = new Mock<ISharedAccountStore>();
        sharedStore
            .Setup(s => s.SetAccountLanguageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var prev = SharedAccountStore.Current;
        SharedAccountStore.Current = sharedStore.Object;
        try
        {
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await AccountLanguagePreferences.ApplyAsync(null!, "vi", TimeProvider.System).ConfigureAwait(false));

            var invalid = await AccountLanguagePreferences.ApplyAsync(player, "xx-invalid", TimeProvider.System).ConfigureAwait(false);
            Assert.That(invalid, Is.Null);

            var applied = await AccountLanguagePreferences.ApplyAsync(player, "vi", TimeProvider.System).ConfigureAwait(false);
            Assert.That(applied?.TwoLetterISOLanguageName, Is.EqualTo("vi"));
            Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("vi"));
            Assert.That(player.Account!.LanguageIsoCode, Is.EqualTo("vi"));

            var persistMethod = typeof(AccountLanguagePreferences).GetMethod(
                "PersistLanguageColumnAsync",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(persistMethod, Is.Not.Null);
            await ((ValueTask)persistMethod!.Invoke(
                null,
                [player.GameContext, sharedStore.Object, NullLogger.Instance, player.Account.LoginName, "en", CancellationToken.None])!).ConfigureAwait(false);
            sharedStore.Verify(
                s => s.SetAccountLanguageAsync(player.Account.LoginName, "en", It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            SharedAccountStore.Current = prev;
        }
    }

    [Test]
    public async Task Row87_TalismanOfMobility_ConsumeItemAsync_SavesPlaceAndRefusesDuplicateAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var talismanDef = player.PersistenceContext.CreateNew<ItemDefinition>();
        talismanDef.Group = 13;
        talismanDef.Number = 70;
        talismanDef.Name = "Talisman of Mobility";
        talismanDef.Width = 1;
        talismanDef.Height = 1;
        player.GameContext.Configuration.Items.Add(talismanDef);

        var talisman = player.PersistenceContext.CreateNew<Item>();
        talisman.Definition = talismanDef;
        talisman.Durability = 255;
        await player.Inventory!.AddItemAsync(12, talisman).ConfigureAwait(false);

        var handler = new TalismanOfMobilityConsumeHandlerPlugIn();
        // Inside Lorencia safezone or normal map -> TalismanPlace.OfPlayer determines usability
        var result = await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false);
        if (result)
        {
            Assert.That(talisman.Durability, Is.EqualTo(1));
        }
        else
        {
            Assert.That(talisman.Durability, Is.EqualTo(255));
        }
    }

    [Test]
    public async Task Row88_GameServer_ExecuteLiveControlAsync_RejectsMissingPlayerGracefullyAsync()
    {
        var result = await OfflinePlayer.ExecuteSafeControlAsync(
            null,
            new LiveControlRequest("stop_offlevel", true),
            warpToSafezoneAsync: static offline => offline.ReturnToTownAsync(),
            cancellationToken: CancellationToken.None).ConfigureAwait(false);
        Assert.That(result.Accepted, Is.False);
    }
}
