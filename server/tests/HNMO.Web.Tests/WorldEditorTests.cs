// <copyright file="WorldEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.TerrainEditor;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        Assert.That(written, Has.Count.EqualTo(2));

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
        Assert.That(objWritten, Has.Count.EqualTo(2));
        Assert.That(File.Exists(Path.Combine(webDir, "World1", "EncTerrain1.obj")), Is.True);

        // 2. Write mini_map.tga + .ozt (4x4 RGBA -> 18 + 64 = 82-byte TGA)
        var rgba = Enumerable.Repeat((byte)0x80, 4 * 4 * 4).ToArray();
        var mapWritten = service.WriteClientMinimap(0, rgba, 4, 4);
        Assert.That(mapWritten, Has.Count.EqualTo(2));
        var tgaBytes = File.ReadAllBytes(Path.Combine(webDir, "World1", "mini_map.tga"));
        Assert.That(tgaBytes.Length, Is.EqualTo(18 + 64));
        Assert.That(tgaBytes[2], Is.EqualTo(2)); // uncompressed TGA
        Assert.That(tgaBytes[16], Is.EqualTo(32)); // 32-bit BGRA

        // 3. Rebuild world1.hpk and read an entry back via TryReadDataBytesAsync
        var (packPath, entryCount) = service.RebuildWorldPack(0);
        Assert.That(File.Exists(packPath), Is.True);
        Assert.That(entryCount, Is.GreaterThanOrEqualTo(2));

        // Verify HPK1 pack can serve packed entry even if loose dir doesn't contain it
        var packOnlyDir = Path.Combine(this._tempRoot, "packOnlyServer");
        Directory.CreateDirectory(Path.Combine(packOnlyDir, "packs"));
        File.Copy(packPath, Path.Combine(packOnlyDir, "packs", "world1.hpk"));
        using var packReader = new WorldEditorDataService(packOnlyDir, Path.Combine(this._tempRoot, "emptyWeb"));
        var readFromPack = await packReader.TryReadDataBytesAsync("World1/EncTerrain1.obj", CancellationToken.None);
        Assert.That(readFromPack, Is.Not.Null);
        Assert.That(readFromPack!.Value.Bytes.Length, Is.EqualTo(34));

        // Verify RebuildWorldPack wrote HPK2 format and excluded editor leftovers.
        var magic = File.ReadAllBytes(packPath)[..4];
        Assert.That(System.Text.Encoding.ASCII.GetString(magic), Is.EqualTo("HPK2"));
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
        var (world1Pack, entryCount) = editor.RebuildWorldPack(0);
        Assert.That(entryCount, Is.EqualTo(1));
        Assert.That(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(world1Pack)[..4]), Is.EqualTo("HPK2"));
        using (var packedOnly = new WorldEditorDataService(serverDir, Path.Combine(this._tempRoot, "emptyWeb")))
        {
            Assert.That(await packedOnly.TryReadDataBytesAsync("World1/edited.psd", CancellationToken.None), Is.Null);
            Assert.That(await packedOnly.TryReadDataBytesAsync("World1/EncTerrain1.attbak", CancellationToken.None), Is.Null);
            var packedTerrain = await packedOnly.TryReadDataBytesAsync("World1/TerrainHeight.OZB", CancellationToken.None);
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
        var (rebuiltS9Pack, rebuiltS9Count) = s9LooseEditor.RebuildWorldPack(0);
        Assert.That(Path.GetFullPath(rebuiltS9Pack), Is.EqualTo(Path.GetFullPath(Path.Combine(singleHostS9PacksDir, "world1.hpk"))));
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
        var writtenAtt = s9Editor.WriteClientAttributes(0, attrs);
        Assert.That(writtenAtt, Has.Count.EqualTo(1));
        Assert.That(Path.GetFullPath(writtenAtt[0]), Is.EqualTo(Path.GetFullPath(Path.Combine(s9LooseDir, "World1", "EncTerrain1.att"))));
        Assert.That(File.Exists(Path.Combine(dataDir, "World1", "EncTerrain1.att")), Is.False);
        Assert.That(File.Exists(Path.Combine(webDir, "World1", "EncTerrain1.att")), Is.False);

        var rawObj = new byte[34];
        rawObj[2] = 1;
        var writtenObj = s9Editor.WriteClientObjects(82, rawObj);
        Assert.That(writtenObj, Has.Count.EqualTo(1));
        Assert.That(Path.GetFullPath(writtenObj[0]), Is.EqualTo(Path.GetFullPath(Path.Combine(s9LooseDir, "World83", "EncTerrain83.obj"))));

        var writtenMinimap = s9Editor.WriteClientMinimap(82, Enumerable.Repeat((byte)0x40, 2 * 2 * 4).ToArray(), 2, 2);
        Assert.That(writtenMinimap, Has.Count.EqualTo(1));
        Assert.That(Path.GetFullPath(writtenMinimap[0]), Is.EqualTo(Path.GetFullPath(Path.Combine(s9LooseDir, "World83", "mini_map.ozt"))));

        var (rebuiltWorld1Pack, world1Count) = s9Editor.RebuildWorldPack(0);
        Assert.That(Path.GetFullPath(rebuiltWorld1Pack), Is.EqualTo(Path.GetFullPath(Path.Combine(s9PacksDir, "world1.hpk"))));
        Assert.That(world1Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(File.ReadAllBytes(baseWorld1PackPath), Is.EqualTo(baseWorld1Bytes));

        var (rebuiltWorld83Pack, world83Count) = s9Editor.RebuildWorldPack(82);
        Assert.That(Path.GetFullPath(rebuiltWorld83Pack), Is.EqualTo(Path.GetFullPath(s9World83PackPath)));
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
