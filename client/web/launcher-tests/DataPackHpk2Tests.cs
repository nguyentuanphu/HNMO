using System.Text;
using HNMO.Packaging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class DataPackHpk2Tests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-hpk2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Test]
    public void RoundTripHpk2_DeduplicatesCasCompressesExcludesEditorJunkAndSupportsM4a()
    {
        var dataDir = Path.Combine(this._root, "Data");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Object1"));
        Directory.CreateDirectory(Path.Combine(dataDir, "World2"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Object7"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Music"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Sound"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Interface"));

        var compressibleWorldBytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("MAP_CELL_PATTERN_0123456789|", 200)));
        var crossPackSharedBytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SHARED_ROCK_TEXTURE_JPEG_PAYLOAD_", 150)));
        var rawM4a = Enumerable.Range(0, 512).Select(i => (byte)((i * 37) & 0xFF)).ToArray();
        var rawOpus = Enumerable.Range(0, 384).Select(i => (byte)((i * 73) & 0xFF)).ToArray();

        // Intra-pack duplicate (World1 + Object1 both live in world1.hpk).
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "terrain_a.bin"), compressibleWorldBytes);
        File.WriteAllBytes(Path.Combine(dataDir, "Object1", "terrain_a_copy.bin"), compressibleWorldBytes);

        // Cross-pack duplicate across world1.hpk and world2.hpk -> factored into cas.hpk.
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "shared_rock.jpg"), crossPackSharedBytes);
        File.WriteAllBytes(Path.Combine(dataDir, "World2", "shared_rock.jpg"), crossPackSharedBytes);

        // Audio assets (.m4a must stay uncompressed with audio/mp4 MIME; .opus skips Zstd).
        File.WriteAllBytes(Path.Combine(dataDir, "Music", "theme.m4a"), rawM4a);
        File.WriteAllBytes(Path.Combine(dataDir, "Sound", "hit.opus"), rawOpus);

        // Editor & OS junk that must be stripped automatically.
        File.WriteAllBytes(Path.Combine(dataDir, "Object7", "au_02.psd"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "EncTerrain1.attbak"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "edit.bak"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "scratch.tmp"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "layer.xcf"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "Thumbs.db"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", ".DS_Store"), [1, 2, 3]);

        // KTX2 pair check: default keeps source; opt-in --strip-ktx2-sources removes non-terrain/UI pair only.
        var ozjStub = new byte[48];
        ozjStub[24] = 0xFF;
        ozjStub[25] = 0xD8;
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "rock_tex.ozj"), ozjStub);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "rock_tex.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "TileGrass01.ozj"), ozjStub);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "TileGrass01.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 9, 8, 7, 6]);
        File.WriteAllBytes(Path.Combine(dataDir, "Interface", "panel.ozj"), ozjStub);
        File.WriteAllBytes(Path.Combine(dataDir, "Interface", "panel.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 5, 4, 3, 2]);

        var packsDefault = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDefault, allowlistPath: null);

        Assert.That(File.Exists(Path.Combine(packsDefault, "cas.hpk")), Is.True, "Cross-pack duplicate must emit cas.hpk.");
        var casParsed = HpkCodec.ReadPack(Path.Combine(packsDefault, "cas.hpk"), verifyBodyHash: true);
        Assert.That(casParsed.Format, Is.EqualTo(HpkFormat.Hpk2));
        Assert.That(casParsed.Entries, Is.Empty);
        Assert.That(casParsed.Blobs, Has.Count.EqualTo(2));

        foreach (var packFile in Directory.GetFiles(packsDefault, "*.hpk"))
        {
            Assert.DoesNotThrow(() => HpkCodec.VerifyPackIntegrity(packFile), packFile);
        }

        using (var archive = DataPackArchive.TryLoad(packsDefault))
        {
            Assert.That(archive, Is.Not.Null);
            Assert.That(archive!.TryGetEntry("object7/au_02.psd", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/encterrain1.attbak", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/edit.bak", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/scratch.tmp", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/layer.xcf", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/thumbs.db", out _), Is.False);
            Assert.That(archive.TryGetEntry("world1/.ds_store", out _), Is.False);

            // Safe default retains raw KTX2 source alongside .ktx2.
            Assert.That(archive.TryGetEntry("world1/rock_tex.ozj", out _), Is.True);
            Assert.That(archive.TryGetEntry("world1/rock_tex.ktx2", out var ktx2Entry), Is.True);
            Assert.That(ktx2Entry.Compression, Is.EqualTo(HpkCompression.None));

            Assert.That(archive.TryGetEntry("world1/terrain_a.bin", out var a1), Is.True);
            Assert.That(a1.Compression, Is.EqualTo(HpkCompression.Zstd));
            Assert.That(a1.CompressedLength, Is.LessThan(a1.Length));
            Assert.That(archive.ReadEntryBytes(a1), Is.EqualTo(compressibleWorldBytes));
            Assert.That(archive.TryGetEntry("object1/terrain_a_copy.bin", out var a2), Is.True);
            Assert.That(archive.ReadEntryBytes(a2), Is.EqualTo(compressibleWorldBytes));

            Assert.That(archive.TryGetEntry("world2/shared_rock.jpg", out var shared2), Is.True);
            Assert.That(archive.ReadEntryBytes(shared2), Is.EqualTo(crossPackSharedBytes));

            Assert.That(archive.TryGetEntry("music/theme.m4a", out var m4aEntry), Is.True);
            Assert.That(m4aEntry.ContentType, Is.EqualTo("audio/mp4"));
            Assert.That(m4aEntry.Compression, Is.EqualTo(HpkCompression.None));
            Assert.That(archive.ReadEntryBytes(m4aEntry), Is.EqualTo(rawM4a));

            Assert.That(archive.TryGetEntry("sound/hit.opus", out var opusEntry), Is.True);
            Assert.That(opusEntry.ContentType, Is.EqualTo("audio/ogg"));
            Assert.That(opusEntry.Compression, Is.EqualTo(HpkCompression.None));
            Assert.That(archive.ReadEntryBytes(opusEntry), Is.EqualTo(rawOpus));
        }

        // Opt-in --strip-ktx2-sources omits non-terrain/non-UI paired .ozj while keeping terrain tile & Interface .ozj.
        var packsStripped = Path.Combine(this._root, "packs_stripped");
        DataPackArchive.BuildPacks(dataDir, packsStripped, allowlistPath: null, new HpkPackOptions { StripKtx2Sources = true });
        using (var stripped = DataPackArchive.TryLoad(packsStripped))
        {
            Assert.That(stripped, Is.Not.Null);
            Assert.That(stripped!.TryGetEntry("world1/rock_tex.ozj", out _), Is.False);
            Assert.That(stripped.TryGetEntry("world1/rock_tex.ktx2", out _), Is.True);
            Assert.That(stripped.TryGetEntry("world1/tilegrass01.ozj", out _), Is.True, "Terrain tile source must never be stripped.");
            Assert.That(stripped.TryGetEntry("interface/panel.ozj", out _), Is.True, "Interface source must never be stripped.");
        }
    }

    [Test]
    public void StripKtx2Sources_PreservesMiniMapOztAndTga()
    {
        Assert.That(
            HpkCodec.ShouldStripKtx2Source("World1/mini_map.ozt", _ => true),
            Is.False,
            "mini_map.ozt has no KTX2 fallback in the browser UI and must never be stripped.");
        Assert.That(
            HpkCodec.ShouldStripKtx2Source("World2/mini_map.tga", _ => true),
            Is.False,
            "mini_map.tga has no KTX2 fallback in the browser UI and must never be stripped.");

        var dataDir = Path.Combine(this._root, "DataMiniMap");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));
        Directory.CreateDirectory(Path.Combine(dataDir, "World2"));

        var oztStub = new byte[48];
        var tgaStub = new byte[44];
        var ozjStub = new byte[48];
        ozjStub[24] = 0xFF;
        ozjStub[25] = 0xD8;

        File.WriteAllBytes(Path.Combine(dataDir, "World1", "mini_map.ozt"), oztStub);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "mini_map.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(dataDir, "World2", "mini_map.tga"), tgaStub);
        File.WriteAllBytes(Path.Combine(dataDir, "World2", "mini_map.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 5, 6, 7, 8]);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "rock_tex.ozj"), ozjStub);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "rock_tex.ktx2"), [0xAB, 0x4B, 0x54, 0x58, 9, 8, 7, 6]);

        var packsDir = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDir, allowlistPath: null, new HpkPackOptions { StripKtx2Sources = true });

        using var archive = DataPackArchive.TryLoad(packsDir);
        Assert.That(archive, Is.Not.Null);
        Assert.That(archive!.TryGetEntry("world1/mini_map.ozt", out _), Is.True, "World1/mini_map.ozt must survive source stripping.");
        Assert.That(archive.TryGetEntry("world2/mini_map.tga", out _), Is.True, "World2/mini_map.tga must survive source stripping.");
        Assert.That(archive.TryGetEntry("world1/rock_tex.ozj", out _), Is.False, "3D BMD texture source should still be stripped when .ktx2 exists.");
    }

    [Test]
    public async Task GameFilesHttp_CachesDecompressedZstdPayloadAcrossNonZstdRequestsAsync()
    {
        var dataDir = Path.Combine(this._root, "DataCache");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));

        var bmdPayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("CACHED_ZSTD_PAYLOAD_PATTERN_0123456789|", 8000)));
        Assert.That(bmdPayload.Length, Is.GreaterThan(256 * 1024));
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "terrain_cached.bmd"), bmdPayload);

        var packsDir = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDir, allowlistPath: null);
        Directory.Delete(Path.Combine(dataDir, "World1"), recursive: true);

        using var gameFiles = new GameFiles(dataDir);

        // Warm-up request from a browser without zstd support.
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.AcceptEncoding = "gzip, deflate";
            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain_cached.bmd"), Is.True);
            Assert.That(body.ToArray(), Is.EqualTo(bmdPayload));
        }

        // Repeated non-zstd and range requests must reuse the cached uncompressed payload rather than re-allocating & re-decompressing 300KB+ every time.
        var beforeAllocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++)
        {
            var ctx = new DefaultHttpContext { Response = { Body = Stream.Null } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.AcceptEncoding = "gzip, deflate";
            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain_cached.bmd"), Is.True);
        }

        for (var i = 0; i < 10; i++)
        {
            var ctx = new DefaultHttpContext { Response = { Body = Stream.Null } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.Range = "bytes=64-191";
            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain_cached.bmd"), Is.True);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
        }

        var allocatedAfterWarmup = GC.GetAllocatedBytesForCurrentThread() - beforeAllocated;
        Assert.That(
            allocatedAfterWarmup,
            Is.LessThan(bmdPayload.Length),
            $"Expected cached non-zstd responses to avoid per-request decompression buffers, but allocated {allocatedAfterWarmup} bytes across 30 requests (payload={bmdPayload.Length} bytes).");
        Assert.That(gameFiles.Packs!.DecompressedCacheMisses, Is.EqualTo(1));
        Assert.That(gameFiles.Packs.DecompressedCacheHits, Is.EqualTo(30));
    }

    [Test]
    public void DecompressedCache_EvictsLeastRecentlyUsedWithinByteLimit()
    {
        var dataDir = Path.Combine(this._root, "DataLru");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));

        var p1 = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("ENTRY_ONE_PATTERN_", 120)));
        var p2 = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("ENTRY_TWO_PATTERN_", 120)));
        var p3 = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("ENTRY_THREE_PATRN_", 120)));
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "one.bmd"), p1);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "two.bmd"), p2);
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "three.bmd"), p3);

        var packsDir = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDir, allowlistPath: null);

        var maxCacheBytes = p1.Length + p2.Length;
        using var archive = DataPackArchive.TryLoad(
            packsDir,
            fallbackCas: null,
            maxDecompressedCacheBytes: maxCacheBytes,
            maxDecompressedEntryBytes: Math.Max(p1.Length, p3.Length));
        Assert.That(archive, Is.Not.Null);
        Assert.That(archive!.TryGetEntry("world1/one.bmd", out var e1), Is.True);
        Assert.That(archive.TryGetEntry("world1/two.bmd", out var e2), Is.True);
        Assert.That(archive.TryGetEntry("world1/three.bmd", out var e3), Is.True);

        Assert.That(archive.ReadCachedDecompressedPayload(e1).ToArray(), Is.EqualTo(p1));
        Assert.That(archive.ReadCachedDecompressedPayload(e2).ToArray(), Is.EqualTo(p2));
        // Touch e1 so e2 becomes least recently used.
        Assert.That(archive.ReadCachedDecompressedPayload(e1).ToArray(), Is.EqualTo(p1));
        Assert.That(archive.DecompressedCacheHits, Is.EqualTo(1));
        Assert.That(archive.DecompressedCacheMisses, Is.EqualTo(2));

        // Reading e3 overflows maxCacheBytes and must evict e2 while keeping e1 hot.
        Assert.That(archive.ReadCachedDecompressedPayload(e3).ToArray(), Is.EqualTo(p3));
        Assert.That(archive.DecompressedCacheBytes, Is.LessThanOrEqualTo(maxCacheBytes));
        Assert.That(archive.DecompressedCacheEntryCount, Is.EqualTo(2));
        Assert.That(archive.ReadCachedDecompressedPayload(e1).ToArray(), Is.EqualTo(p1));
        Assert.That(archive.DecompressedCacheHits, Is.EqualTo(2));
        Assert.That(archive.DecompressedCacheMisses, Is.EqualTo(3));

        // e2 was evicted so re-reading it counts as a miss.
        Assert.That(archive.ReadCachedDecompressedPayload(e2).ToArray(), Is.EqualTo(p2));
        Assert.That(archive.DecompressedCacheMisses, Is.EqualTo(4));
    }

    [Test]
    public void CrossSeasonBasePacks_DeduplicatesDataS9AgainstDataAndFailsClosedIfBaseMissing()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var s9Dir = Path.Combine(this._root, "Data_S9");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Dir, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Dir, "World92"));

        var sharedPayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SHARED_CROSS_SEASON_ASSET_DATA_", 120)));
        var s9UniquePayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SEASON9_ONLY_TERRAIN_HEIGHT_", 80)));

        File.WriteAllBytes(Path.Combine(dataDir, "World1", "shared_base.bmd"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Dir, "World1", "shared_base.bmd"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Dir, "World92", "s9_only.bmd"), s9UniquePayload);

        var basePacks = Path.Combine(dataDir, "packs");
        var s9Packs = Path.Combine(s9Dir, "packs");
        DataPackArchive.BuildPacks(dataDir, basePacks, allowlistPath: null);
        DataPackArchive.BuildPacks(
            s9Dir,
            s9Packs,
            allowlistPath: null,
            new HpkPackOptions { BasePacksDirectory = basePacks });

        var s9World1Parsed = HpkCodec.ReadPack(Path.Combine(s9Packs, "world1.hpk"));
        Assert.That(s9World1Parsed.Entries, Has.Count.EqualTo(1));
        Assert.That(s9World1Parsed.Blobs, Has.Count.EqualTo(1));
        Assert.That(s9World1Parsed.Blobs[0].Flags, Is.EqualTo(HpkBlobFlags.External));
        Assert.That(s9World1Parsed.Blobs[0].Offset, Is.EqualTo(-1));

        // 1. Linked fallbackCas via GameFiles(baseFiles).
        using (var baseFiles = new GameFiles(dataDir))
        using (var s9Files = new GameFiles(s9Dir, logger: null, baseFiles: baseFiles))
        {
            Assert.That(s9Files.TryGetSize("World1/shared_base.bmd", out var sharedSize), Is.True);
            Assert.That(sharedSize, Is.EqualTo(sharedPayload.Length));
            Assert.That(s9Files.TryGetSize("World92/s9_only.bmd", out var uniqueSize), Is.True);
            Assert.That(uniqueSize, Is.EqualTo(s9UniquePayload.Length));
        }

        // 2. Standalone TryLoad resolves sibling ../Data/packs automatically without leaking Data-only paths.
        using (var standaloneS9 = DataPackArchive.TryLoad(s9Packs))
        {
            Assert.That(standaloneS9, Is.Not.Null);
            Assert.That(standaloneS9!.TryGetEntry("world1/shared_base.bmd", out var extEntry), Is.True);
            Assert.That(standaloneS9.ReadEntryBytes(extEntry), Is.EqualTo(sharedPayload));
            Assert.That(standaloneS9.TryGetEntry("world92/s9_only.bmd", out var s9Entry), Is.True);
            Assert.That(standaloneS9.ReadEntryBytes(s9Entry), Is.EqualTo(s9UniquePayload));
        }

        // 3. Fail closed when external base pack is deleted.
        Directory.Delete(basePacks, recursive: true);
        Assert.Throws<InvalidDataException>(() => DataPackArchive.TryLoad(s9Packs));
    }

    [Test]
    public void SingleHostLayout_ResolvesExternalBlobsFromParentDataPacksAndFailsClosed()
    {
        var baseStage = Path.Combine(this._root, "stage-base");
        var s9Stage = Path.Combine(this._root, "stage-s9");
        Directory.CreateDirectory(Path.Combine(baseStage, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Stage, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Stage, "World92"));

        var sharedPayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SINGLE_HOST_CAS_PAYLOAD_", 120)));
        var s9UniquePayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SINGLE_HOST_S9_ONLY_", 80)));
        File.WriteAllBytes(Path.Combine(baseStage, "World1", "shared_base.bmd"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Stage, "World1", "shared_base.bmd"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Stage, "World92", "s9_only.bmd"), s9UniquePayload);

        var dataDir = Path.Combine(this._root, "Data");
        var basePacks = Path.Combine(dataDir, "packs");
        var s9Packs = Path.Combine(basePacks, "s9");
        DataPackArchive.BuildPacks(baseStage, basePacks, allowlistPath: null);
        DataPackArchive.BuildPacks(s9Stage, s9Packs, allowlistPath: null, new HpkPackOptions { BasePacksDirectory = basePacks });

        // Base archive loads top-level *.hpk only and never sees Data/packs/s9/.
        using (var baseFiles = new GameFiles(dataDir))
        {
            Assert.That(baseFiles.TryGetSize("World92/s9_only.bmd", out _), Is.False);
            Assert.That(baseFiles.ListRelativePaths(), Does.Not.Contain("world92/s9_only.bmd"));
        }

        // Standalone TryLoad on Data/packs/s9 resolves external blobs from parent Data/packs.
        using (var standaloneS9 = DataPackArchive.TryLoad(s9Packs))
        {
            Assert.That(standaloneS9, Is.Not.Null);
            Assert.That(standaloneS9!.TryGetEntry("world1/shared_base.bmd", out var extEntry), Is.True);
            Assert.That(standaloneS9.ReadEntryBytes(extEntry), Is.EqualTo(sharedPayload));
            Assert.That(standaloneS9.TryGetEntry("world92/s9_only.bmd", out var s9Entry), Is.True);
            Assert.That(standaloneS9.ReadEntryBytes(s9Entry), Is.EqualTo(s9UniquePayload));
        }

        // Fail closed when parent Data/packs *.hpk files are removed.
        foreach (var file in Directory.GetFiles(basePacks, "*.hpk", SearchOption.TopDirectoryOnly))
        {
            File.Delete(file);
        }

        Assert.Throws<InvalidDataException>(() => DataPackArchive.TryLoad(s9Packs));
    }

    [Test]
    public void BackwardCompatibility_ReadsHpk1AndHpk2Together()
    {
        var dataV1 = Path.Combine(this._root, "DataV1");
        var dataV2 = Path.Combine(this._root, "DataV2");
        var combinedPacks = Path.Combine(this._root, "combined", "packs");
        Directory.CreateDirectory(Path.Combine(dataV1, "World1"));
        Directory.CreateDirectory(Path.Combine(dataV2, "World2"));
        Directory.CreateDirectory(combinedPacks);

        var bytes1 = Encoding.UTF8.GetBytes("LEGACY_HPK1_ENTRY_PAYLOAD");
        var bytes2 = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("MODERN_HPK2_ENTRY_PAYLOAD_", 40)));
        File.WriteAllBytes(Path.Combine(dataV1, "World1", "legacy.bmd"), bytes1);
        File.WriteAllBytes(Path.Combine(dataV2, "World2", "modern.bmd"), bytes2);

        var packs1 = Path.Combine(dataV1, "packs");
        var packs2 = Path.Combine(dataV2, "packs");
        DataPackArchive.BuildPacks(dataV1, packs1, allowlistPath: null, new HpkPackOptions { FormatVersion = 1 });
        DataPackArchive.BuildPacks(dataV2, packs2, allowlistPath: null, new HpkPackOptions { FormatVersion = 2 });

        File.Copy(Path.Combine(packs1, "world1.hpk"), Path.Combine(combinedPacks, "world1.hpk"));
        File.Copy(Path.Combine(packs2, "world2.hpk"), Path.Combine(combinedPacks, "world2.hpk"));

        Assert.That(HpkCodec.ReadPack(Path.Combine(combinedPacks, "world1.hpk")).Format, Is.EqualTo(HpkFormat.Hpk1));
        Assert.That(HpkCodec.ReadPack(Path.Combine(combinedPacks, "world2.hpk")).Format, Is.EqualTo(HpkFormat.Hpk2));

        using var archive = DataPackArchive.TryLoad(combinedPacks);
        Assert.That(archive, Is.Not.Null);
        Assert.That(archive!.TryGetEntry("world1/legacy.bmd", out var e1), Is.True);
        Assert.That(e1.Compression, Is.EqualTo(HpkCompression.None));
        Assert.That(archive.ReadEntryBytes(e1), Is.EqualTo(bytes1));

        Assert.That(archive.TryGetEntry("world2/modern.bmd", out var e2), Is.True);
        Assert.That(e2.Compression, Is.EqualTo(HpkCompression.Zstd));
        Assert.That(archive.ReadEntryBytes(e2), Is.EqualTo(bytes2));
    }

    [Test]
    public void CorruptHpk2_RejectsCorruptZstdTamperedContentAndOversizedHeaderCounts()
    {
        var dataDir = Path.Combine(this._root, "Data");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Sound"));

        var zstdPayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("CORRUPTION_CHECK_ZSTD_", 64)));
        var rawPayload = Enumerable.Range(0, 256).Select(i => (byte)(i & 0xFF)).ToArray();
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "mesh.bmd"), zstdPayload);
        File.WriteAllBytes(Path.Combine(dataDir, "Sound", "click.opus"), rawPayload);

        var packsDir = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDir, allowlistPath: null);

        // Corrupt compressed Zstd payload in world1.hpk -> ReadEntryBytes fails with InvalidDataException.
        var world1Pack = Path.Combine(packsDir, "world1.hpk");
        var world1Bytes = File.ReadAllBytes(world1Pack);
        world1Bytes[^2] ^= 0xFF;
        File.WriteAllBytes(world1Pack, world1Bytes);

        // Tamper uncompressed payload in sound.hpk -> SHA-256 mismatch throws InvalidDataException.
        var soundPack = Path.Combine(packsDir, "sound.hpk");
        var soundBytes = File.ReadAllBytes(soundPack);
        soundBytes[^3] ^= 0xAA;
        File.WriteAllBytes(soundPack, soundBytes);

        using (var archive = DataPackArchive.TryLoad(packsDir))
        {
            Assert.That(archive, Is.Not.Null);
            Assert.That(archive!.TryGetEntry("world1/mesh.bmd", out var meshEntry), Is.True);
            Assert.Throws<InvalidDataException>(() => archive.ReadEntryBytes(meshEntry));

            Assert.That(archive.TryGetEntry("sound/click.opus", out var soundEntry), Is.True);
            Assert.Throws<InvalidDataException>(() => archive.ReadEntryBytes(soundEntry));
        }

        // Body SHA-256 verification fails on both corrupted archives.
        Assert.Throws<InvalidDataException>(() => HpkCodec.ReadPack(world1Pack, verifyBodyHash: true));

        // Corrupt HPK2 header with huge blobCount must reject cleanly without allocating huge arrays.
        var badHeaderPath = Path.Combine(this._root, "bad_header.hpk");
        var badHeader = new byte[64];
        Encoding.ASCII.GetBytes("HPK2").CopyTo(badHeader, 0);
        BitConverter.GetBytes(2u).CopyTo(badHeader, 4);
        BitConverter.GetBytes(0u).CopyTo(badHeader, 8);
        BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(badHeader, 12);
        File.WriteAllBytes(badHeaderPath, badHeader);
        Assert.Throws<InvalidDataException>(() => HpkCodec.ReadPack(badHeaderPath));
    }

    [Test]
    public async Task GameFilesHttp_NegotiatesZstdDecompressesForRangeRequestsAndServesM4a()
    {
        var dataDir = Path.Combine(this._root, "Data");
        Directory.CreateDirectory(Path.Combine(dataDir, "World1"));
        Directory.CreateDirectory(Path.Combine(dataDir, "Music"));

        var bmdPayload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ|", 32)));
        var m4aPayload = Enumerable.Range(0, 200).Select(i => (byte)((i * 13) & 0xFF)).ToArray();
        File.WriteAllBytes(Path.Combine(dataDir, "World1", "terrain.bmd"), bmdPayload);
        File.WriteAllBytes(Path.Combine(dataDir, "Music", "bgm.m4a"), m4aPayload);

        var packsDir = Path.Combine(dataDir, "packs");
        DataPackArchive.BuildPacks(dataDir, packsDir, allowlistPath: null);
        Directory.Delete(Path.Combine(dataDir, "World1"), recursive: true);
        Directory.Delete(Path.Combine(dataDir, "Music"), recursive: true);

        using var gameFiles = new GameFiles(dataDir);

        // 1. Accept-Encoding: zstd -> compressed stream + Content-Encoding: zstd + Vary + -z ETag + no Accept-Ranges.
        string zstdETag;
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.AcceptEncoding = "gzip, deflate, zstd";

            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain.bmd"), Is.True);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ctx.Response.Headers.ContentEncoding.ToString(), Is.EqualTo("zstd"));
            Assert.That(ctx.Response.Headers.Vary.ToString(), Does.Contain("Accept-Encoding"));
            Assert.That(ctx.Response.Headers.AcceptRanges.ToString(), Is.Empty);
            zstdETag = ctx.Response.Headers.ETag.ToString();
            Assert.That(zstdETag, Does.EndWith("-z\""));

            var compressed = body.ToArray();
            Assert.That(compressed.Length, Is.LessThan(bmdPayload.Length));
            var decompressed = HpkCodec.DecompressPayload(compressed, compressed.Length, bmdPayload.Length);
            Assert.That(decompressed, Is.EqualTo(bmdPayload));
        }

        // 2. Non-zstd client -> uncompressed payload + Vary + Accept-Ranges + distinct raw ETag.
        string rawETag;
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.AcceptEncoding = "gzip, zstd;q=0";

            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain.bmd"), Is.True);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ctx.Response.Headers.ContentEncoding.ToString(), Is.Empty);
            Assert.That(ctx.Response.Headers.AcceptRanges.ToString(), Is.EqualTo("bytes"));
            rawETag = ctx.Response.Headers.ETag.ToString();
            Assert.That(rawETag, Is.Not.EqualTo(zstdETag));
            Assert.That(body.ToArray(), Is.EqualTo(bmdPayload));
        }

        // 3. ETag conditional 304 respects representation encoding.
        {
            var ctx304 = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
            ctx304.Request.Method = HttpMethods.Get;
            ctx304.Request.Headers.AcceptEncoding = "zstd";
            ctx304.Request.Headers.IfNoneMatch = zstdETag;
            Assert.That(await gameFiles.TryServeAsync(ctx304, "World1/terrain.bmd"), Is.True);
            Assert.That(ctx304.Response.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));

            var ctx200Mismatch = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
            ctx200Mismatch.Request.Method = HttpMethods.Get;
            ctx200Mismatch.Request.Headers.AcceptEncoding = "zstd";
            ctx200Mismatch.Request.Headers.IfNoneMatch = rawETag;
            Assert.That(await gameFiles.TryServeAsync(ctx200Mismatch, "World1/terrain.bmd"), Is.True);
            Assert.That(ctx200Mismatch.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        }

        // 4. Range request on compressed asset bypasses zstd encoding and serves 206 byte slice.
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.AcceptEncoding = "zstd";
            ctx.Request.Headers.Range = "bytes=10-29";

            Assert.That(await gameFiles.TryServeAsync(ctx, "World1/terrain.bmd"), Is.True);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
            Assert.That(ctx.Response.Headers.ContentEncoding.ToString(), Is.Empty);
            Assert.That(ctx.Response.Headers.ContentRange.ToString(), Is.EqualTo($"bytes 10-29/{bmdPayload.Length}"));
            Assert.That(body.ToArray(), Is.EqualTo(bmdPayload[10..30]));
        }

        // 5. Range request on .m4a serves audio/mp4 with 206 Partial Content.
        {
            var body = new MemoryStream();
            var ctx = new DefaultHttpContext { Response = { Body = body } };
            ctx.Request.Method = HttpMethods.Get;
            ctx.Request.Headers.Range = "bytes=5-14";

            Assert.That(await gameFiles.TryServeAsync(ctx, "Music/bgm.m4a"), Is.True);
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status206PartialContent));
            Assert.That(ctx.Response.ContentType, Is.EqualTo("audio/mp4"));
            Assert.That(body.ToArray(), Is.EqualTo(m4aPayload[5..15]));
        }
    }

    [Test]
    public async Task OpenSeasonNineFiles_SkipsCorruptOrUnreadablePackWithEnViWarningAndKeepsValidPacks()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var baseSourceDir = Path.Combine(this._root, "BaseSource");
        Directory.CreateDirectory(Path.Combine(baseSourceDir, "World1"));
        File.WriteAllBytes(Path.Combine(baseSourceDir, "World1", "base.bmd"), "base-data"u8.ToArray());
        DataPackArchive.BuildPacks(baseSourceDir, Path.Combine(dataDir, "packs"), allowlistPath: null);

        var s9SourceDir = Path.Combine(this._root, "S9Source");
        Directory.CreateDirectory(Path.Combine(s9SourceDir, "World92"));
        var s9Payload = "season9-valid-world92"u8.ToArray();
        File.WriteAllBytes(Path.Combine(s9SourceDir, "World92", "terrain92.bmd"), s9Payload);
        var s9PacksDir = Path.Combine(dataDir, "packs", "s9");
        DataPackArchive.BuildPacks(s9SourceDir, s9PacksDir, allowlistPath: null);

        // Add a corrupt Season 9 pack alongside the valid one.
        var corruptPackPath = Path.Combine(s9PacksDir, "zz_corrupt_s9.hpk");
        File.WriteAllBytes(corruptPackPath, "NOT-AN-HPK-PACK"u8.ToArray());

        var logger = new RecordingLogger();
        using var baseFiles = new GameFiles(dataDir, logger);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, null, this._root, baseFiles, logger);

        Assert.That(s9Files, Is.Not.Null);
        Assert.That(s9Files!.UsingPacks, Is.True);
        Assert.That(s9Files.PackCount, Is.EqualTo(1));

        var body = new MemoryStream();
        var ctx = new DefaultHttpContext { Response = { Body = body } };
        ctx.Request.Method = HttpMethods.Get;
        Assert.That(await s9Files.TryServeAsync(ctx, "World92/terrain92.bmd"), Is.True);
        Assert.That(body.ToArray(), Is.EqualTo(s9Payload));

        Assert.That(
            logger.Messages.Any(m =>
                m.Level == LogLevel.Warning
                && m.Message.Contains("Skipping unreadable or corrupt Season 9 data pack", StringComparison.Ordinal)
                && m.Message.Contains("Bỏ qua gói dữ liệu Season 9 bị lỗi hoặc không đọc được", StringComparison.Ordinal)
                && m.Message.Contains("zz_corrupt_s9.hpk", StringComparison.Ordinal)),
            Is.True,
            $"Expected EN/VI warning for skipped corrupt S9 pack, got: {string.Join(" | ", logger.Messages.Select(m => m.Message))}");

        // When only corrupt S9 packs exist (and no loose S9 files), startup continues with s9Files == null.
        var allCorruptDataDir = Path.Combine(this._root, "AllCorruptData");
        DataPackArchive.BuildPacks(baseSourceDir, Path.Combine(allCorruptDataDir, "packs"), allowlistPath: null);
        var allCorruptS9Packs = Path.Combine(allCorruptDataDir, "packs", "s9");
        Directory.CreateDirectory(allCorruptS9Packs);
        File.WriteAllBytes(Path.Combine(allCorruptS9Packs, "only_corrupt.hpk"), new byte[12]);

        var logger2 = new RecordingLogger();
        using var baseFiles2 = new GameFiles(allCorruptDataDir, logger2);
        using var s9Files2 = DataLayoutMigration.OpenSeasonNineFiles(allCorruptDataDir, null, this._root, baseFiles2, logger2);
        Assert.That(s9Files2, Is.Null);
        Assert.That(
            logger2.Messages.Any(m =>
                m.Level == LogLevel.Warning
                && m.Message.Contains("only_corrupt.hpk", StringComparison.Ordinal)
                && m.Message.Contains("Bỏ qua gói dữ liệu Season 9 bị lỗi hoặc không đọc được", StringComparison.Ordinal)),
            Is.True);
    }

    [Test]
    public void OpenSeasonNineFiles_SkipsUnauthorizedAccessPackWithEnViWarningAndKeepsValidPacks()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var baseSourceDir = Path.Combine(this._root, "BaseSource");
        Directory.CreateDirectory(Path.Combine(baseSourceDir, "World1"));
        File.WriteAllBytes(Path.Combine(baseSourceDir, "World1", "base.bmd"), "base-data"u8.ToArray());
        DataPackArchive.BuildPacks(baseSourceDir, Path.Combine(dataDir, "packs"), allowlistPath: null);

        var s9SourceDir = Path.Combine(this._root, "S9Source");
        Directory.CreateDirectory(Path.Combine(s9SourceDir, "World92"));
        File.WriteAllBytes(Path.Combine(s9SourceDir, "World92", "terrain92.bmd"), "season9-valid-world92"u8.ToArray());
        var s9PacksDir = Path.Combine(dataDir, "packs", "s9");
        DataPackArchive.BuildPacks(s9SourceDir, s9PacksDir, allowlistPath: null);

        // Add a second .hpk whose read permission is denied (UnauthorizedAccessException).
        var deniedPackPath = Path.Combine(s9PacksDir, "zz_denied_s9.hpk");
        File.Copy(Directory.GetFiles(s9PacksDir, "*.hpk").First(), deniedPackPath);

        if (OperatingSystem.IsWindows())
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var denyRule = new System.Security.AccessControl.FileSystemAccessRule(
                identity,
                System.Security.AccessControl.FileSystemRights.ReadData,
                System.Security.AccessControl.AccessControlType.Deny);
            var info = new FileInfo(deniedPackPath);
            var security = info.GetAccessControl();
            security.AddAccessRule(denyRule);
            info.SetAccessControl(security);
            try
            {
                var logger = new RecordingLogger();
                using var baseFiles = new GameFiles(dataDir, logger);
                using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, null, this._root, baseFiles, logger);

                Assert.That(s9Files, Is.Not.Null);
                Assert.That(s9Files!.UsingPacks, Is.True);
                Assert.That(s9Files.PackCount, Is.EqualTo(1));
                Assert.That(
                    logger.Messages.Any(m =>
                        m.Level == LogLevel.Warning
                        && m.Message.Contains("zz_denied_s9.hpk", StringComparison.Ordinal)
                        && m.Message.Contains("Bỏ qua gói dữ liệu Season 9 bị lỗi hoặc không đọc được", StringComparison.Ordinal)),
                    Is.True);
            }
            finally
            {
                security.RemoveAccessRule(denyRule);
                info.SetAccessControl(security);
            }
        }
        else
        {
            File.SetUnixFileMode(deniedPackPath, UnixFileMode.None);
            try
            {
                var logger = new RecordingLogger();
                using var baseFiles = new GameFiles(dataDir, logger);
                using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, null, this._root, baseFiles, logger);

                Assert.That(s9Files, Is.Not.Null);
                Assert.That(s9Files!.UsingPacks, Is.True);
                Assert.That(s9Files.PackCount, Is.EqualTo(1));
            }
            finally
            {
                File.SetUnixFileMode(deniedPackPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            this.Messages.Add((logLevel, formatter(state, exception)));
        }
    }
}
