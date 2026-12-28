// <copyright file="Coverage196To210Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 197, 199, and 200 in <see cref="HNMO.Tests"/>.
/// </summary>
[TestFixture]
public sealed class Coverage196To210Tests
{
    /// <summary>Row 197: <see cref="InMemoryAuctionStore"/> clones stored auctions so caller mutations do not leak into the store.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InMemoryAuctionStoreClonesAuctionOnCreateAndReadAsync()
    {
        var store = new InMemoryAuctionStore();
        var now = DateTime.UtcNow;
        var auction = new AuctionRecord
        {
            Id = "auc-clone-1",
            SellerLogin = "alice",
            SellerCharacter = "AliceChar",
            Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
            Currency = AuctionCurrency.Zen,
            StartPrice = 500,
            CreatedAtUtc = now,
            EndsAtUtc = now.AddHours(1),
            Status = AuctionStatus.Active,
        };

        var status = await store.CreateAuctionAsync(auction, maxPerAccount: 5).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(AuctionCreateStatus.Success));

        auction.SellerCharacter = "MutatedChar";
        auction.StartPrice = 999999;

        var stored = await store.GetAuctionAsync("auc-clone-1").ConfigureAwait(false);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.SellerCharacter, Is.EqualTo("AliceChar"));
        Assert.That(stored.StartPrice, Is.EqualTo(500));
    }

    /// <summary>Row 199: <see cref="PentagramMixes.RankUpTo"/> respects disabled materials, missing rank, and custom zen/rate overrides.</summary>
    [Test]
    public void PentagramMixesRankUpToAppliesDisabledMissingRankAndCustomOverrides()
    {
        var disabled = new SeasonNineSystemsConfiguration { PentagramMaterialsEnabled = false };
        Assert.That(PentagramMixes.RankUpTo(disabled, 2), Is.Null);

        var enabled = new SeasonNineSystemsConfiguration
        {
            PentagramMaterialsEnabled = true,
            ErrtelRankUpZen = 2_500_000,
            ErrtelRankUpRatePct = 65,
        };
        Assert.That(PentagramMixes.RankUpTo(enabled, 99), Is.Null);

        var rank2 = PentagramMixes.RankUpTo(enabled, 2);
        Assert.That(rank2, Is.Not.Null);
        Assert.That(rank2!.Rank, Is.EqualTo(2));
        Assert.That(rank2.Zen, Is.EqualTo(2_500_000));
        Assert.That(rank2.SuccessRatePct, Is.EqualTo(65));
    }

    /// <summary>Row 200: <see cref="FolderLicenceFiles.KeepLicenceOf"/> preserves local licence fields across backup restores.</summary>
    [Test]
    public void FolderLicenceFilesKeepLicenceOfPreservesLocalLicenceAndFallsBackOnInvalidJson()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo_lic_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var stateFile = Path.Combine(dir, "developer-hub.json");
            var restoredRaw = Encoding.UTF8.GetBytes("{\"Licence\":\"OLD_BACKUP\",\"Other\":\"keep\"}");

            // No local licence yet -> returns restored bytes unchanged.
            Assert.That(FolderLicenceFiles.KeepLicenceOf(stateFile, restoredRaw), Is.SameAs(restoredRaw));

            // Write local state file with current licence & taken hash.
            File.WriteAllText(stateFile, "{\"Licence\":\"LOCAL_ACTIVE\",\"TakenLicenceFile\":\"HASH123\"}");

            var merged = FolderLicenceFiles.KeepLicenceOf(stateFile, restoredRaw);
            var parsed = JsonNode.Parse(Encoding.UTF8.GetString(merged))!.AsObject();
            Assert.That(parsed["Licence"]?.GetValue<string>(), Is.EqualTo("LOCAL_ACTIVE"));
            Assert.That(parsed["TakenLicenceFile"]?.GetValue<string>(), Is.EqualTo("HASH123"));
            Assert.That(parsed["Other"]?.GetValue<string>(), Is.EqualTo("keep"));

            // Invalid JSON returns restored bytes unchanged.
            var badJson = Encoding.UTF8.GetBytes("{not-json");
            Assert.That(FolderLicenceFiles.KeepLicenceOf(stateFile, badJson), Is.SameAs(badJson));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
