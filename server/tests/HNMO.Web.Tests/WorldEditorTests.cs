// <copyright file="WorldEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.TerrainEditor;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AdminResources = HNMO.Web.AdminPanel.Properties.Resources;
using SharedResources = HNMO.Web.Shared.Properties.Resources;

/// <summary>
/// Verification tests for ROADMAP 14.24 3D World Editor routes, authorization, asset unwrapping, and dual Server+Web terrain sync.
/// </summary>
[TestFixture]
public class WorldEditorTests
{
    private string _tempRoot = string.Empty;

    /// <summary>Creates an isolated temp workspace before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-world-editor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempRoot);
    }

    /// <summary>Cleans up the temp workspace after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempRoot))
        {
            Directory.Delete(this._tempRoot, recursive: true);
        }
    }

    /// <summary>Verifies <see cref="WorldEditor"/> and <see cref="WorldEditorController"/> expose administrator-protected routes.</summary>
    [Test]
    public void ExposesAuthorizedRoutes()
    {
        var pageRoutes = typeof(WorldEditor)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(r => r.Template)
            .ToList();
        Assert.That(pageRoutes, Does.Contain("/world-editor"));
        Assert.That(pageRoutes, Does.Contain("/world-editor/{SelectedMapId:guid}"));

        var pageAuthPolicies = typeof(WorldEditor)
            .GetCustomAttributes(typeof(AuthorizeAttribute), false)
            .Cast<AuthorizeAttribute>()
            .Select(a => a.Policy)
            .ToList();
        Assert.That(pageAuthPolicies, Does.Contain(AdminPolicies.Administrator));

        var apiRoute = typeof(WorldEditorController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), false)
            .Cast<Microsoft.AspNetCore.Mvc.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(apiRoute?.Template, Is.EqualTo("api/world-editor"));
    }

    /// <summary>Verifies shared folder number resolution matches the web game's WorldN folder conventions.</summary>
    [Test]
    public void ResolvesSharedWorldFolderNumbers()
    {
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(0), Is.EqualTo(1));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(2), Is.EqualTo(3));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(9), Is.EqualTo(10));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(11), Is.EqualTo(12));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(18), Is.EqualTo(19));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(24), Is.EqualTo(25));
        Assert.That(WorldEditorDataService.GetWorldFolderNumber(45), Is.EqualTo(47));
    }

    /// <summary>Verifies <see cref="WorldEditorDataService.WriteClientAttributes"/> writes valid encrypted EncTerrainN.att files to both web and server directories.</summary>
    [Test]
    public void WriteClientAttributes_SyncsWebAndServerAttRoundTrip()
    {
        var serverDir = Path.Combine(this._tempRoot, "serverData");
        var webDir = Path.Combine(this._tempRoot, "webData");
        var service = new WorldEditorDataService(serverDir, webDir);

        var attrs = new byte[TerrainFileConverter.TileCount];
        attrs[100] = 0x01; // Safezone
        attrs[200] = 0x04; // Blocked
        attrs[300] = 0x10; // Water

        var written = service.WriteClientAttributes(0, attrs);
        Assert.That(written, Has.Count.EqualTo(3));

        var webAtt = Path.Combine(webDir, "World1", "EncTerrain1.att");
        var serverAtt = Path.Combine(serverDir, "World1", "EncTerrain1.att");
        Assert.That(File.Exists(webAtt), Is.True);
        Assert.That(File.Exists(serverAtt), Is.True);

        var ok = TerrainFileConverter.TryReadFile(File.ReadAllBytes(webAtt), out var decoded);
        Assert.That(ok, Is.True);
        Assert.That(decoded![100], Is.EqualTo(0x01));
        Assert.That(decoded[200], Is.EqualTo(0x04));
        Assert.That(decoded[300], Is.EqualTo(0x10));
    }

    /// <summary>Verifies asset reading unwraps OZJ/OZT images and rejects path traversal attempts.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task TryReadDataBytesAsync_UnwrapsOzjAndBlocksTraversalAsync()
    {
        var serverDir = Path.Combine(this._tempRoot, "serverData");
        var webDir = Path.Combine(this._tempRoot, "webData");
        Directory.CreateDirectory(Path.Combine(serverDir, "World1"));

        // 24-byte OZJ prefix followed by synthetic JPEG marker bytes
        var ozjBytes = new byte[28];
        ozjBytes[24] = 0xFF;
        ozjBytes[25] = 0xD8;
        ozjBytes[26] = 0xFF;
        ozjBytes[27] = 0xE0;
        await File.WriteAllBytesAsync(Path.Combine(serverDir, "World1", "TileGrass01.ozj"), ozjBytes);

        var service = new WorldEditorDataService(serverDir, webDir);
        var loaded = await service.TryReadDataBytesAsync("World1/TileGrass01.jpg", CancellationToken.None);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Value.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That(loaded.Value.Bytes, Is.EqualTo(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));

        var traversal = await service.TryReadDataBytesAsync("../secret.txt", CancellationToken.None);
        Assert.That(traversal, Is.Null);
    }

    /// <summary>Verifies <see cref="WorldEditorDataService.WriteClientObjects"/>, <see cref="WorldEditorDataService.WriteClientMinimap"/>, and <see cref="WorldEditorDataService.RebuildWorldPack"/> produce valid client binaries and HPK1 packs.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task PartB_ObjectsMinimapAndHpkRebuildRoundTripAsync()
    {
        var serverDir = Path.Combine(this._tempRoot, "serverData");
        var webDir = Path.Combine(this._tempRoot, "webData");
        var service = new WorldEditorDataService(serverDir, webDir);

        // 1. Write EncTerrain1.obj (header 4 bytes + 1 record 30 bytes = 34 bytes)
        var rawObj = new byte[34];
        rawObj[1] = 0; // map 0
        rawObj[2] = 1; // 1 object
        var objWritten = service.WriteClientObjects(0, rawObj);
        Assert.That(objWritten, Has.Count.EqualTo(3));
        Assert.That(File.Exists(Path.Combine(webDir, "World1", "EncTerrain1.obj")), Is.True);

        // 2. Write mini_map.tga + .ozt (4x4 RGBA -> 18 + 64 = 82-byte TGA)
        var rgba = Enumerable.Repeat((byte)0x80, 4 * 4 * 4).ToArray();
        var mapWritten = service.WriteClientMinimap(0, rgba, 4, 4);
        Assert.That(mapWritten, Has.Count.EqualTo(2));
        var tgaBytes = File.ReadAllBytes(Path.Combine(webDir, "World1", "mini_map.tga"));
        Assert.That(tgaBytes.Length, Is.EqualTo(18 + 64));
        Assert.That(tgaBytes[2], Is.EqualTo(2)); // uncompressed TGA
        Assert.That(tgaBytes[16], Is.EqualTo(32)); // 32-bit BGRA

        // 3. RebuildWorldPack always writes the update-safe per-season overlay (never mutates shared world1.hpk) and excludes editor leftovers.
        var (overlayPath, entryCount) = service.RebuildWorldPack(0);
        Assert.That(Directory.Exists(overlayPath), Is.True);
        Assert.That(entryCount, Is.GreaterThanOrEqualTo(2));
        Assert.That(File.Exists(Path.Combine(overlayPath, "world1", "encterrain1.obj")), Is.True);

        // Verify TryReadDataBytesAsync reads the edited entry back from the overlay even when loose dir is empty.
        using var overlayReader = new WorldEditorDataService(serverDir, Path.Combine(this._tempRoot, "emptyWeb"));
        var readFromOverlay = await overlayReader.TryReadDataBytesAsync("World1/EncTerrain1.obj", CancellationToken.None);
        Assert.That(readFromOverlay, Is.Not.Null);
        Assert.That(readFromOverlay!.Value.Bytes.Length, Is.EqualTo(34));
    }

    /// <summary>Verifies N88: when world1.hpk is held open with FileShare.Read (as the web bridge does on Windows), RebuildWorldPack cleans up .tmp files and writes an isolated per-season overlay instead of failing with Access denied.</summary>
    [Test]
    public void RebuildWorldPack_WhenPackHeldOpenByBridge_CleansTempAndWritesOverlay()
    {
        var serverDir = Path.Combine(this._tempRoot, "lockedSrv");
        var webDir = Path.Combine(this._tempRoot, "lockedWeb");
        var packsDir = Path.Combine(serverDir, "packs");
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(Path.Combine(webDir, "World1"));
        File.WriteAllBytes(Path.Combine(webDir, "World1", "TerrainHeight.OZB"), Enumerable.Repeat((byte)0x11, 128).ToArray());

        using var editor = new WorldEditorDataService(serverDir, webDir);
        var seedPackPath = Path.Combine(packsDir, "world1.hpk");
        WriteSingleEntryHpk2(seedPackPath, "World1/TerrainHeight.OZB", Enumerable.Repeat((byte)0x11, 128).ToArray());

        // Update loose file and hold world1.hpk open exactly like client/web/bridge/DataPack.cs (FileShare.Read).
        var updatedBytes = Enumerable.Repeat((byte)0x77, 128).ToArray();
        File.WriteAllBytes(Path.Combine(webDir, "World1", "TerrainHeight.OZB"), updatedBytes);

        using var heldOpen = new FileStream(seedPackPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var (resultPath, count) = editor.RebuildWorldPack(0);

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            Assert.That(resultPath, Does.Contain(Path.Combine("editor-overlay", "s6")));
            Assert.That(Directory.GetFiles(packsDir, "*.tmp"), Is.Empty, "No .tmp archive leftover allowed on locked pack.");
            // The overlay's names are in lower case; the web bridge looks for them so on Linux, too.
            var overlayFile = Path.Combine(resultPath, "world1", "terrainheight.ozb");
            Assert.That(File.Exists(overlayFile), Is.True);
            Assert.That(File.ReadAllBytes(overlayFile), Is.EqualTo(updatedBytes));
        });
    }

    /// <summary>Verifies <see cref="WorldEditorDataService"/> reads HPK2 packs (including Zstd and external CAS blobs), excludes editor junk, and invalidates cached handles cleanly across rebuilds.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task Hpk2AndLegacyHpk1RebuildAndCacheInvalidationRoundTripAsync()
    {
        var serverDir = Path.Combine(this._tempRoot, "srv");
        var webDir = Path.Combine(this._tempRoot, "web");
        var packsDir = Path.Combine(serverDir, "packs");
        var basePacksDir = Path.Combine(this._tempRoot, "Data", "packs");
        var s9ServerDir = Path.Combine(this._tempRoot, "Data_S9");
        var s9PacksDir = Path.Combine(s9ServerDir, "packs");
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(basePacksDir);
        Directory.CreateDirectory(s9PacksDir);

        // 1. Legacy HPK1 pack read compatibility.
        var hpk1Path = Path.Combine(packsDir, "legacy.hpk");
        var legacyBytes = "LEGACY_OBJ_BYTES"u8.ToArray();
        HNMO.Packaging.HpkCodec.WriteHpk1(
            hpk1Path,
            [new HNMO.Packaging.Hpk1WriteEntrySpec("world1/legacy.obj", "World1/legacy.obj", 0, legacyBytes)]);

        using var editor = new WorldEditorDataService(serverDir, webDir);
        var legacyRead = await editor.TryReadDataBytesAsync("World1/legacy.obj", CancellationToken.None);
        Assert.That(legacyRead, Is.Not.Null);
        Assert.That(legacyRead!.Value.Bytes, Is.EqualTo(legacyBytes));

        // 2. Editor junk in loose directory must be excluded during RebuildWorldPack, and cache invalidates cleanly.
        Directory.CreateDirectory(Path.Combine(webDir, "World1"));
        File.WriteAllBytes(Path.Combine(webDir, "World1", "edited.psd"), [9, 9, 9]);
        File.WriteAllBytes(Path.Combine(webDir, "World1", "EncTerrain1.attbak"), [8, 8, 8]);
        File.WriteAllBytes(Path.Combine(webDir, "World1", "TerrainHeight.OZB"), new byte[128]);
        var (world1Overlay, entryCount) = editor.RebuildWorldPack(0);
        Assert.That(entryCount, Is.EqualTo(1));
        Assert.That(Directory.Exists(world1Overlay), Is.True);
        using (var overlayOnly = new WorldEditorDataService(serverDir, Path.Combine(this._tempRoot, "emptyWeb")))
        {
            Assert.That(await overlayOnly.TryReadDataBytesAsync("World1/edited.psd", CancellationToken.None), Is.Null);
            Assert.That(await overlayOnly.TryReadDataBytesAsync("World1/EncTerrain1.attbak", CancellationToken.None), Is.Null);
            var packedTerrain = await overlayOnly.TryReadDataBytesAsync("World1/TerrainHeight.OZB", CancellationToken.None);
            Assert.That(packedTerrain, Is.Not.Null);
            Assert.That(packedTerrain!.Value.Bytes.Length, Is.EqualTo(128));
        }

        // Subsequent rebuild overwrites world1.hpk cleanly after cache read (no Windows file lock failure).
        File.Delete(Path.Combine(webDir, "World1", "edited.psd"));
        File.Delete(Path.Combine(webDir, "World1", "EncTerrain1.attbak"));
        var reloaded = await editor.TryReadDataBytesAsync("World1/TerrainHeight.OZB", CancellationToken.None);
        Assert.That(reloaded, Is.Not.Null);
        Assert.That(reloaded!.Value.Bytes.Length, Is.EqualTo(128));
        File.WriteAllBytes(Path.Combine(webDir, "World1", "TerrainHeight.OZB"), Enumerable.Repeat((byte)0x55, 256).ToArray());
        var (_, updatedCount) = editor.RebuildWorldPack(0);
        Assert.That(updatedCount, Is.EqualTo(1));
        File.Delete(Path.Combine(webDir, "World1", "TerrainHeight.OZB"));
        var afterRebuild = await editor.TryReadDataBytesAsync("World1/TerrainHeight.OZB", CancellationToken.None);
        Assert.That(afterRebuild!.Value.Bytes.Length, Is.EqualTo(256));

        // 3. External CAS blob stored in sibling Data/packs is resolved transparently for Data_S9.
        var sharedRaw = Enumerable.Repeat((byte)0x2A, 256).ToArray();
        var sharedHash = HNMO.Packaging.HpkSha256.Compute(sharedRaw);
        var (storedShared, comp) = HNMO.Packaging.HpkCodec.CompressPayload(sharedRaw, "World1/cas_tile.bmd", "application/octet-stream");
        HNMO.Packaging.HpkCodec.WriteHpk2(
            Path.Combine(basePacksDir, "cas.hpk"),
            [new HNMO.Packaging.HpkWriteBlobSpec(sharedHash, storedShared, sharedRaw.LongLength, comp, HNMO.Packaging.HpkBlobFlags.None)],
            []);
        HNMO.Packaging.HpkCodec.WriteHpk2(
            Path.Combine(s9PacksDir, "world1.hpk"),
            [new HNMO.Packaging.HpkWriteBlobSpec(sharedHash, [], sharedRaw.LongLength, HNMO.Packaging.HpkCompression.None, HNMO.Packaging.HpkBlobFlags.External)],
            [new HNMO.Packaging.HpkWriteEntrySpec("world1/cas_tile.bmd", "World1/cas_tile.bmd", 0, 0)]);

        using var s9Editor = new WorldEditorDataService(s9ServerDir, Path.Combine(this._tempRoot, "emptyWebS9"));
        var s9CasRead = await s9Editor.TryReadDataBytesAsync("World1/cas_tile.bmd", CancellationToken.None);
        Assert.That(s9CasRead, Is.Not.Null);
        Assert.That(s9CasRead!.Value.Bytes, Is.EqualTo(sharedRaw));

        // 4. Single-host layout: Data/packs/s9 resolves external CAS blobs from parent Data/packs.
        var singleHostS9PacksDir = Path.Combine(basePacksDir, "s9");
        Directory.CreateDirectory(singleHostS9PacksDir);
        File.Copy(Path.Combine(s9PacksDir, "world1.hpk"), Path.Combine(singleHostS9PacksDir, "world1.hpk"));
        using var singleHostEditor = new WorldEditorDataService(singleHostS9PacksDir, Path.Combine(this._tempRoot, "emptyWebSingleHostS9"));
        var singleHostCasRead = await singleHostEditor.TryReadDataBytesAsync("World1/cas_tile.bmd", CancellationToken.None);
        Assert.That(singleHostCasRead, Is.Not.Null);
        Assert.That(singleHostCasRead!.Value.Bytes, Is.EqualTo(sharedRaw));

        // 5. Data/s9 when Data/packs exists but Data/packs/s9 does not yet exist must target Data/packs/s9, never overwrite base Data/packs.
        var baseWorld1Bytes = "BASE_S6_WORLD1_PACK"u8.ToArray();
        var baseWorld1Pack = Path.Combine(basePacksDir, "world1.hpk");
        File.WriteAllBytes(baseWorld1Pack, baseWorld1Bytes);
        Directory.Delete(singleHostS9PacksDir, recursive: true);
        var s9LooseDir = Path.Combine(this._tempRoot, "Data", "s9");
        Directory.CreateDirectory(Path.Combine(s9LooseDir, "World1"));
        File.WriteAllBytes(Path.Combine(s9LooseDir, "World1", "TerrainHeight.OZB"), new byte[64]);
        using var s9LooseEditor = new WorldEditorDataService(s9LooseDir, Path.Combine(this._tempRoot, "emptyWebS9Loose"));
        var (rebuiltS9Overlay, rebuiltS9Count) = s9LooseEditor.RebuildWorldPack(0, HnmoSeasonInstance.SeasonNine);
        Assert.That(rebuiltS9Overlay, Does.Contain(Path.Combine("save", "editor-overlay", "s9")));
        Assert.That(rebuiltS9Count, Is.EqualTo(1));
        Assert.That(File.ReadAllBytes(baseWorld1Pack), Is.EqualTo(baseWorld1Bytes));
    }

    /// <summary>
    /// Verifies the DI constructor under <see cref="HnmoSeasonInstance.SeasonNine"/> reads <c>Data/s9</c> -&gt;
    /// <c>Data/packs/s9</c> -&gt; base <c>Data/packs</c>, reports packed worlds in <see cref="WorldEditorDataService.HasWorldAssets"/>,
    /// and writes/rebuilds Season 9 edits exclusively into <c>Data/s9</c> and <c>Data/packs/s9</c> without touching base <c>Data/packs</c>.
    /// </summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task DiConstructor_SeasonNine_ReadsOverlayAndNeverOverwritesBasePacksAsync()
    {
        var dataDir = Path.Combine(this._tempRoot, "Data");
        var basePacksDir = Path.Combine(dataDir, "packs");
        var s9PacksDir = Path.Combine(basePacksDir, "s9");
        var s9LooseDir = Path.Combine(dataDir, "s9");
        var webDir = Path.Combine(this._tempRoot, "web", "wwwroot", "data");
        Directory.CreateDirectory(basePacksDir);
        Directory.CreateDirectory(s9PacksDir);
        Directory.CreateDirectory(Path.Combine(webDir, "World1"));

        var baseWorld1Height = Enumerable.Repeat((byte)0x11, 64).ToArray();
        var baseWorld1PackPath = Path.Combine(basePacksDir, "world1.hpk");
        var baseWorld1Bytes = WriteSingleEntryHpk2(baseWorld1PackPath, "World1/TerrainHeight.OZB", baseWorld1Height);

        var s9World83Height = Enumerable.Repeat((byte)0x83, 96).ToArray();
        var s9World83PackPath = Path.Combine(s9PacksDir, "world83.hpk");
        WriteSingleEntryHpk2(s9World83PackPath, "World83/TerrainHeight.OZB", s9World83Height);

        var webWorld1Override = Enumerable.Repeat((byte)0xFE, 32).ToArray();
        await File.WriteAllBytesAsync(Path.Combine(webDir, "World1", "TerrainHeight.OZB"), webWorld1Override);

        var s9LooseGrass = new byte[] { 0xFF, 0xD8, 0xFF, 0xDB };
        Directory.CreateDirectory(Path.Combine(s9LooseDir, "World1"));
        await File.WriteAllBytesAsync(Path.Combine(s9LooseDir, "World1", "TileGrass01.jpg"), s9LooseGrass);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["HNMO:DataPath"] = dataDir,
                ["HNMO:WebDataPath"] = webDir,
            })
            .Build();

        var s9Services = new ServiceCollection();
        s9Services.AddSingleton<IConfiguration>(config);
        s9Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));
        s9Services.AddSingleton<WorldEditorDataService>();
        using var s9Provider = s9Services.BuildServiceProvider();
        var s9Editor = s9Provider.GetRequiredService<WorldEditorDataService>();

        // Packed S9-only map 82 (World83) and base map 0 (World1) are both detected by HasWorldAssets.
        Assert.That(s9Editor.HasWorldAssets(82), Is.True);
        Assert.That(s9Editor.HasWorldAssets(0), Is.True);

        var world83Read = await s9Editor.TryReadDataBytesAsync("World83/TerrainHeight.OZB", CancellationToken.None);
        Assert.That(world83Read, Is.Not.Null);
        Assert.That(world83Read!.Value.Bytes, Is.EqualTo(s9World83Height));

        // Reads fall back to base Data/packs (ignoring base web loose override) and prefer Data/s9 loose files.
        var world1Fallback = await s9Editor.TryReadDataBytesAsync("World1/TerrainHeight.OZB", CancellationToken.None);
        Assert.That(world1Fallback, Is.Not.Null);
        Assert.That(world1Fallback!.Value.Bytes, Is.EqualTo(baseWorld1Height));

        var grassRead = await s9Editor.TryReadDataBytesAsync("World1/TileGrass01.jpg", CancellationToken.None);
        Assert.That(grassRead, Is.Not.Null);
        Assert.That(grassRead!.Value.Bytes, Is.EqualTo(s9LooseGrass));

        // Writes and pack rebuilds target exclusively Data/s9 and Data/packs/s9, never base Data/packs or base webDir.
        var attrs = new byte[TerrainFileConverter.TileCount];
        attrs[42] = 0x05;
        var writtenAtt = s9Editor.WriteClientAttributes(0, attrs, HnmoSeasonInstance.SeasonNine);
        Assert.That(writtenAtt.Select(Path.GetFullPath), Does.Contain(Path.GetFullPath(Path.Combine(s9LooseDir, "World1", "EncTerrain1.att"))));
        Assert.That(File.Exists(Path.Combine(dataDir, "World1", "EncTerrain1.att")), Is.False);
        Assert.That(File.Exists(Path.Combine(webDir, "World1", "EncTerrain1.att")), Is.False);

        var rawObj = new byte[34];
        rawObj[2] = 1;
        var writtenObj = s9Editor.WriteClientObjects(82, rawObj, HnmoSeasonInstance.SeasonNine);
        Assert.That(writtenObj.Select(Path.GetFullPath), Does.Contain(Path.GetFullPath(Path.Combine(s9LooseDir, "World83", "EncTerrain83.obj"))));

        var writtenMinimap = s9Editor.WriteClientMinimap(82, Enumerable.Repeat((byte)0x40, 2 * 2 * 4).ToArray(), 2, 2);
        Assert.That(writtenMinimap, Has.Count.EqualTo(1));
        Assert.That(Path.GetFullPath(writtenMinimap[0]), Is.EqualTo(Path.GetFullPath(Path.Combine(s9LooseDir, "World83", "mini_map.ozt"))));

        var (rebuiltWorld1Overlay, world1Count) = s9Editor.RebuildWorldPack(0);
        Assert.That(rebuiltWorld1Overlay, Does.Contain(Path.Combine("save", "editor-overlay", "s9")));
        Assert.That(world1Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(File.ReadAllBytes(baseWorld1PackPath), Is.EqualTo(baseWorld1Bytes));

        var (rebuiltWorld83Overlay, world83Count) = s9Editor.RebuildWorldPack(82);
        Assert.That(rebuiltWorld83Overlay, Does.Contain(Path.Combine("save", "editor-overlay", "s9")));
        Assert.That(world83Count, Is.GreaterThanOrEqualTo(3));

        // Under SeasonSix, S9-only World83 must stay invisible.
        var s6Services = new ServiceCollection();
        s6Services.AddSingleton<IConfiguration>(config);
        s6Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
        s6Services.AddSingleton<WorldEditorDataService>();
        using var s6Provider = s6Services.BuildServiceProvider();
        var s6Editor = s6Provider.GetRequiredService<WorldEditorDataService>();
        Assert.That(s6Editor.HasWorldAssets(82), Is.False);
        Assert.That(await s6Editor.TryReadDataBytesAsync("World83/TerrainHeight.OZB", CancellationToken.None), Is.Null);
    }

    /// <summary>Verifies #we-map-select orders maps by Number then Discriminator, omits numeric prefixes, and labels inactive maps in EN and VI.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    [NonParallelizable]
    public async Task MapSelect_OrdersByNumberThenDiscriminator_OmitsNumbers_AndMarksDisabledMapsInEnAndViAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var devilSquare2 = CreateMap(context, 9, 2, "Devil Square 2||vi=Quảng Trường Quỷ 2", isActive: true);
        var devilSquare1 = CreateMap(context, 9, 1, "Devil Square 1||vi=Quảng Trường Quỷ 1", isActive: true);
        var lorencia = CreateMap(context, 0, 0, "Lorencia||vi=Lorencia", isActive: true);
        var aida = CreateMap(context, 33, 0, "Aida||vi=Aida", isActive: false);

        config.Maps.Add(devilSquare2);
        config.Maps.Add(aida);
        config.Maps.Add(lorencia);
        config.Maps.Add(devilSquare1);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var prevUi = CultureInfo.CurrentUICulture;
        var prevAdmin = AdminResources.Culture;
        var prevShared = SharedResources.Culture;
        try
        {
            var en = CultureInfo.GetCultureInfo("en");
            CultureInfo.CurrentUICulture = en;
            AdminResources.Culture = en;
            SharedResources.Culture = en;

            await using (var ui = this.CreateWorldEditorBunitContext(dataSource.Object))
            {
                var cut = ui.Render<WorldEditor>();
                cut.WaitForState(() => cut.FindAll("#we-map-select option").Count == 4, TimeSpan.FromSeconds(5));
                var enOptions = cut.FindAll("#we-map-select option").Select(o => o.TextContent).ToList();
                Assert.That(enOptions, Is.EqualTo(new[] { "Lorencia", "Devil Square 1", "Devil Square 2", "Aida (disabled)" }));
            }

            var vi = CultureInfo.GetCultureInfo("vi");
            CultureInfo.CurrentUICulture = vi;
            AdminResources.Culture = vi;
            SharedResources.Culture = vi;

            await using (var uiVi = this.CreateWorldEditorBunitContext(dataSource.Object))
            {
                var cutVi = uiVi.Render<WorldEditor>(p => p.Add(c => c.SelectedMapId, aida.GetId()));
                cutVi.WaitForState(() => cutVi.FindAll("#we-map-select option").Count == 4, TimeSpan.FromSeconds(5));
                var viOptions = cutVi.FindAll("#we-map-select option").Select(o => o.TextContent).ToList();
                Assert.That(viOptions, Is.EqualTo(new[] { "Lorencia", "Quảng Trường Quỷ 1", "Quảng Trường Quỷ 2", "Aida (đang tắt)" }));
                Assert.That(cutVi.Find("#world-editor-render-mode").ParentElement!.TextContent, Does.Contain("Đang tắt"));
            }
        }
        finally
        {
            AdminResources.Culture = prevAdmin;
            SharedResources.Culture = prevShared;
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    /// <summary>Verifies failed save reloads keep duplicate-Number selection (e.g., Devil Square 2) by Guid Id instead of jumping to Discriminator 1.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task SaveAllAsync_WhenSaveFails_PreservesSelectedDuplicateNumberMapByIdAsync()
    {
        var initialProvider = new InMemoryPersistenceContextProvider();
        using var initialCtx = initialProvider.CreateNewContext();
        var initialConfig = initialCtx.CreateNew<GameConfiguration>();
        var ds1 = CreateMap(initialCtx, 9, 1, "Devil Square 1", isActive: true);
        var ds2 = CreateMap(initialCtx, 9, 2, "Devil Square 2", isActive: true);
        initialConfig.Maps.Add(ds2);
        initialConfig.Maps.Add(ds1);

        var reloadedConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        var reloadedDs1 = CloneMapWithId(ds1);
        var reloadedDs2 = CloneMapWithId(ds2);
        reloadedConfig.Maps.Add(reloadedDs2);
        reloadedConfig.Maps.Add(reloadedDs1);

        var failContext = new Mock<IContext>();
        failContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var currentConfig = initialConfig;
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(failContext.Object);
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => currentConfig);
        dataSource.Setup(s => s.DiscardChangesAsync()).Callback(() => currentConfig = reloadedConfig).Returns(ValueTask.CompletedTask);

        await using var ui = this.CreateWorldEditorBunitContext(dataSource.Object);
        var cut = ui.Render<WorldEditor>();
        cut.WaitForState(() => cut.FindAll("#we-map-select option").Count == 2, TimeSpan.FromSeconds(5));

        cut.Find("#we-map-select").Change(ds2.GetId().ToString());
        Assert.That(cut.Find(".card-header strong").TextContent, Is.EqualTo("Devil Square 2"));

        cut.Find("#world-editor-save-btn").Click();
        cut.WaitForState(() => cut.FindAll("#world-editor-status").Count == 1, TimeSpan.FromSeconds(5));

        Assert.That(cut.Find(".card-header strong").TextContent, Is.EqualTo("Devil Square 2"));
        Assert.That(cut.Find("#we-map-select").GetAttribute("value"), Is.EqualTo(ds2.GetId().ToString()));
    }

    /// <summary>Verifies colliding map names and colliding exit gates are told apart with localized words (and never raw map numbers).</summary>
    [Test]
    public void LabelFormatters_TellCollidingMapsAndGatesApartWithWords()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var lorencia = CreateMap(context, 0, 0, "Lorencia||vi=Lorencia", isActive: true);
        var devias = CreateMap(context, 2, 0, "Devias||vi=Devias", isActive: true);

        // 1. Active vs disabled collision -> word cue ("disabled" / "đang tắt")
        var activeArena = CreateMap(context, 6, 0, "Arena||vi=Đấu Trường", isActive: true);
        var disabledArena = CreateMap(context, 6, 1, "Arena||vi=Đấu Trường", isActive: false);

        // 2. Active collision differing by SafezoneMap -> word cue ("safe town" vs "via Devias")
        var customViaTown = CreateMap(context, 30, 1, "Frontier||vi=Biên Ải", isActive: true);
        customViaTown.SafezoneMap = customViaTown;
        var customViaDevias = CreateMap(context, 30, 2, "Frontier||vi=Biên Ải", isActive: true);
        customViaDevias.SafezoneMap = devias;

        // 3. Identical-property collision -> alphabetical word cue ("variant A" / "variant B", zero digits)
        var dupA = CreateMap(context, 9, 1, "Devil Square||vi=Quảng Trường Quỷ", isActive: true);
        dupA.SafezoneMap = lorencia;
        var dupB = CreateMap(context, 9, 2, "Devil Square||vi=Quảng Trường Quỷ", isActive: true);
        dupB.SafezoneMap = lorencia;

        var maps = new List<GameMapDefinition> { lorencia, devias, activeArena, disabledArena, customViaTown, customViaDevias, dupA, dupB };

        var en = CultureInfo.GetCultureInfo("en");
        var enMapLabels = WorldEditor.BuildMapOptionLabels(maps, en);
        Assert.Multiple(() =>
        {
            Assert.That(enMapLabels[lorencia], Is.EqualTo("Lorencia"));
            Assert.That(enMapLabels[activeArena], Is.EqualTo("Arena"));
            Assert.That(enMapLabels[disabledArena], Is.EqualTo("Arena (disabled)"));
            Assert.That(enMapLabels[customViaTown], Is.EqualTo("Frontier (safe town)"));
            Assert.That(enMapLabels[customViaDevias], Is.EqualTo("Frontier (via Devias)"));
            Assert.That(enMapLabels[dupA], Is.EqualTo("Devil Square (variant A)"));
            Assert.That(enMapLabels[dupB], Is.EqualTo("Devil Square (variant B)"));
            Assert.That(enMapLabels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(maps.Count));
            Assert.That(enMapLabels[dupA].Any(char.IsDigit), Is.False);
            Assert.That(enMapLabels[dupB].Any(char.IsDigit), Is.False);
        });

        var vi = CultureInfo.GetCultureInfo("vi");
        var viMapLabels = WorldEditor.BuildMapOptionLabels(maps, vi);
        Assert.Multiple(() =>
        {
            Assert.That(viMapLabels[disabledArena], Is.EqualTo("Đấu Trường (đang tắt)"));
            Assert.That(viMapLabels[customViaTown], Is.EqualTo("Biên Ải (thành chính)"));
            Assert.That(viMapLabels[customViaDevias], Is.EqualTo("Biên Ải (qua Devias)"));
            Assert.That(viMapLabels[dupA], Is.EqualTo("Quảng Trường Quỷ (bản A)"));
            Assert.That(viMapLabels[dupB], Is.EqualTo("Quảng Trường Quỷ (bản B)"));
            Assert.That(viMapLabels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(maps.Count));
        });

        // 4. Exit gates with matching (Map, X1, Y1): area bounds, spawn role, and variant words
        var arenaAreaGate = CreateExitGate(context, activeArena, 101, 115, 103, 117, isSpawnGate: true);
        var arenaPointGate = CreateExitGate(context, activeArena, 101, 115, 101, 115, isSpawnGate: true);
        var spawnSameBounds = CreateExitGate(context, lorencia, 131, 92, 138, 94, isSpawnGate: true);
        var destSameBounds = CreateExitGate(context, lorencia, 131, 92, 138, 94, isSpawnGate: false);
        var dupGate1 = CreateExitGate(context, devias, 78, 93, 82, 95, isSpawnGate: false);
        var dupGate2 = CreateExitGate(context, devias, 78, 93, 82, 95, isSpawnGate: false);
        var gates = new List<ExitGate> { arenaAreaGate, arenaPointGate, spawnSameBounds, destSameBounds, dupGate1, dupGate2 };

        var enGateLabels = WorldEditor.BuildExitGateOptionLabels(gates, enMapLabels, en);
        var viGateLabels = WorldEditor.BuildExitGateOptionLabels(gates, viMapLabels, vi);
        Assert.Multiple(() =>
        {
            Assert.That(enGateLabels[arenaAreaGate], Is.EqualTo("Arena: (101,115)–(103,117)"));
            Assert.That(enGateLabels[arenaPointGate], Is.EqualTo("Arena: (101,115)"));
            Assert.That(enGateLabels[spawnSameBounds], Does.Contain("(spawn)"));
            Assert.That(enGateLabels[destSameBounds], Does.Contain("(destination)"));
            Assert.That(enGateLabels[dupGate1], Is.Not.EqualTo(enGateLabels[dupGate2]));
            Assert.That(enGateLabels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(gates.Count));

            Assert.That(viGateLabels[spawnSameBounds], Does.Contain("(hồi sinh)"));
            Assert.That(viGateLabels[destSameBounds], Does.Contain("(cổng đến)"));
            Assert.That(viGateLabels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(gates.Count));
        });
    }

    /// <summary>Verifies WriteClientAttributes mirrors Save All edits into each season's own overlay folder (s6, s9, arena, classic) with no cross-season leakage.</summary>
    [Test]
    public void WriteClientAttributes_MirrorsIntoExactPerSeasonOverlayFolder()
    {
        var serverDir = Path.Combine(this._tempRoot, "overlaySeasonServer", "data");
        var webDir = Path.Combine(this._tempRoot, "overlaySeasonWeb", "data");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        var service = new WorldEditorDataService(serverDir, webDir);
        var attrs = new byte[TerrainFileConverter.TileCount];
        attrs[10] = 0x01;

        var overlayBase = Path.Combine(this._tempRoot, "overlaySeasonServer", "save", "editor-overlay");
        foreach (var season in new[] { "s6", "s9", "arena", "classic" })
        {
            var written = service.WriteClientAttributes(0, attrs, season);
            var expectedOverlay = Path.GetFullPath(Path.Combine(overlayBase, season, "world1", "encterrain1.att"));
            Assert.That(written.Select(Path.GetFullPath), Does.Contain(expectedOverlay));
            Assert.That(File.Exists(expectedOverlay), Is.True, $"Expected overlay file for season '{season}' at {expectedOverlay}");
        }
    }

    /// <summary>Verifies TryReadDataBytesAsync reads the per-season overlay BEFORE loose files and packs so reopening a map preserves prior edits.</summary>
    /// <returns>Asynchronous task.</returns>
    [Test]
    public async Task TryReadDataBytesAsync_ReadsPerSeasonOverlayBeforeLooseFileAsync()
    {
        var serverDir = Path.Combine(this._tempRoot, "readOverlayServer", "data");
        var webDir = Path.Combine(this._tempRoot, "readOverlayWeb", "data");
        Directory.CreateDirectory(Path.Combine(serverDir, "World1"));
        Directory.CreateDirectory(Path.Combine(webDir, "World1"));

        var baseBytes = System.Text.Encoding.UTF8.GetBytes("BASE-DATA");
        var s6OverlayBytes = System.Text.Encoding.UTF8.GetBytes("S6-OVERLAY-EDIT");
        var arenaOverlayBytes = System.Text.Encoding.UTF8.GetBytes("ARENA-OVERLAY-EDIT");

        await File.WriteAllBytesAsync(Path.Combine(serverDir, "World1", "sample.txt"), baseBytes);
        await File.WriteAllBytesAsync(Path.Combine(webDir, "World1", "sample.txt"), baseBytes);

        var overlayBase = Path.Combine(this._tempRoot, "readOverlayServer", "save", "editor-overlay");
        Directory.CreateDirectory(Path.Combine(overlayBase, "s6", "world1"));
        Directory.CreateDirectory(Path.Combine(overlayBase, "arena", "world1"));
        await File.WriteAllBytesAsync(Path.Combine(overlayBase, "s6", "world1", "sample.txt"), s6OverlayBytes);
        await File.WriteAllBytesAsync(Path.Combine(overlayBase, "arena", "world1", "sample.txt"), arenaOverlayBytes);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["HNMO:DataPath"] = serverDir,
                ["HNMO:WebDataPath"] = webDir,
            })
            .Build();
        var s6Service = new WorldEditorDataService(null, config, null, new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
        var arenaService = new WorldEditorDataService(null, config, null, new AdminPanelSeason(HnmoSeasonInstance.Arena));
        var classicService = new WorldEditorDataService(null, config, null, new AdminPanelSeason(HnmoSeasonInstance.Classic));

        var s6Read = await s6Service.TryReadDataBytesAsync("World1/sample.txt", CancellationToken.None);
        var arenaRead = await arenaService.TryReadDataBytesAsync("World1/sample.txt", CancellationToken.None);
        var classicRead = await classicService.TryReadDataBytesAsync("World1/sample.txt", CancellationToken.None);

        Assert.That(s6Read!.Value.Bytes, Is.EqualTo(s6OverlayBytes));
        Assert.That(arenaRead!.Value.Bytes, Is.EqualTo(arenaOverlayBytes));
        Assert.That(classicRead!.Value.Bytes, Is.EqualTo(baseBytes));
    }

    private static GameMapDefinition CreateMap(IContext context, short number, int discriminator, string name, bool isActive)
    {
        var map = context.CreateNew<GameMapDefinition>();
        map.Number = number;
        map.Discriminator = discriminator;
        map.Name = new LocalizedString(name);
        map.IsActive = isActive;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        return map;
    }

    private static HNMO.Persistence.BasicModel.GameMapDefinition CloneMapWithId(GameMapDefinition source) =>
        new()
        {
            Id = source.GetId(),
            Number = source.Number,
            Discriminator = source.Discriminator,
            Name = source.Name,
            IsActive = source.IsActive,
            TerrainData = source.TerrainData,
        };

    private static ExitGate CreateExitGate(IContext context, GameMapDefinition map, byte x1, byte y1, byte x2, byte y2, bool isSpawnGate)
    {
        var gate = context.CreateNew<ExitGate>();
        gate.Map = map;
        gate.X1 = x1;
        gate.Y1 = y1;
        gate.X2 = x2;
        gate.Y2 = y2;
        gate.Direction = Direction.South;
        gate.IsSpawnGate = isSpawnGate;
        map.ExitGates.Add(gate);
        return gate;
    }

    private BunitContext CreateWorldEditorBunitContext(IDataSource<GameConfiguration> dataSource)
    {
        var serverDir = Path.Combine(this._tempRoot, "weServer");
        var webDir = Path.Combine(this._tempRoot, "weWeb");
        var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        var module = ui.JSInterop.SetupModule("./_content/HNMO.Web.AdminPanel/js/world-editor.js");
        module.Mode = JSRuntimeMode.Loose;
        var editorHandle = module.SetupModule("createWorldEditor", _ => true);
        editorHandle.Mode = JSRuntimeMode.Loose;
        editorHandle.Setup<WorldEditor.ViewportLoadInfo>("setMap", _ => true)
            .SetResult(new WorldEditor.ViewportLoadInfo { Mode = "full-3d-world", ObjectCount = 1 });
        editorHandle.Setup<string>("getTileFlagsBase64", _ => true)
            .SetResult(Convert.ToBase64String(new byte[TerrainFileConverter.TileCount]));
        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ui.Services.AddLogging();
        ui.Services.AddSingleton(dataSource);
        ui.Services.AddSingleton(new WorldEditorDataService(serverDir, webDir));
        ui.Services.AddSingleton(new Mock<IToastService>().Object);
        return ui;
    }

    private static byte[] WriteSingleEntryHpk2(string packPath, string entryPath, byte[] payload)
    {
        var hash = HNMO.Packaging.HpkSha256.Compute(payload);
        var (stored, comp) = HNMO.Packaging.HpkCodec.CompressPayload(payload, entryPath, "application/octet-stream");
        HNMO.Packaging.HpkCodec.WriteHpk2(
            packPath,
            [new HNMO.Packaging.HpkWriteBlobSpec(hash, stored, payload.LongLength, comp, HNMO.Packaging.HpkBlobFlags.None)],
            [new HNMO.Packaging.HpkWriteEntrySpec(entryPath.ToLowerInvariant(), entryPath, 0, 0)]);
        return File.ReadAllBytes(packPath);
    }
}
