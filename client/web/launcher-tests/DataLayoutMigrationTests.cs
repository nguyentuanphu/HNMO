using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HNMO.Packaging;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class DataLayoutMigrationTests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-d1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            RemoveDirectoryWithJunctions(this._root);
        }
    }

    [Test]
    public void TryMigrate_MovesPacksAndLooseFilesVerifiesAndRemovesLegacyFolder()
    {
        var basePack = WriteFile(Path.Combine(this._root, "Data", "packs", "world1.hpk"), "base-world1"u8.ToArray());
        var packBytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("S9_PACK_CONTENT_", 16)));
        var looseBytes = "custom-loose-asset"u8.ToArray();
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), packBytes);
        WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "extra.bmd"), looseBytes);

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.Migrated));
        Assert.That(result.SourceCount, Is.EqualTo(2));
        Assert.That(result.VerifiedCount, Is.EqualTo(2));
        Assert.That(result.SourceBytes, Is.EqualTo(packBytes.LongLength + looseBytes.LongLength));
        Assert.That(result.VerifiedBytes, Is.EqualTo(result.SourceBytes));
        Assert.That(result.ConflictCount, Is.EqualTo(0));
        Assert.That(result.ErrorCount, Is.EqualTo(0));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk")), Is.EqualTo(packBytes));
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "s9", "Custom", "extra.bmd")), Is.EqualTo(looseBytes));
        Assert.That(File.ReadAllBytes(basePack), Is.EqualTo("base-world1"u8.ToArray()));
    }

    [Test]
    public void TryMigrate_IsIdempotentAfterCompletionAndWhenDestAlreadyMatches()
    {
        var notNeeded = DataLayoutMigration.TryMigrate(this._root);
        Assert.That(notNeeded.Status, Is.EqualTo(DataLayoutMigrationStatus.NotNeeded));

        var packBytes = "identical-pack"u8.ToArray();
        var looseBytes = "identical-loose"u8.ToArray();
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), packBytes);
        WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "item.bmd"), looseBytes);
        WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk"), packBytes);
        WriteFile(Path.Combine(this._root, "Data", "s9", "Custom", "item.bmd"), looseBytes);

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.AlreadyMigrated));
        Assert.That(result.VerifiedCount, Is.EqualTo(2));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk")), Is.EqualTo(packBytes));
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "s9", "Custom", "item.bmd")), Is.EqualTo(looseBytes));
    }

    [Test]
    public void TryMigrate_CleansStaleTmpFilesAndCompletesMigration()
    {
        var packBytes = "fresh-s9-pack"u8.ToArray();
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), packBytes);
        var stalePackTmp = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk.tmp-0123456789abcdef0123456789abcdef"), "partial"u8.ToArray());
        var staleLooseTmp = WriteFile(Path.Combine(this._root, "Data", "s9", "Custom", "foo.bmd.tmp-fedcba9876543210fedcba9876543210"), "partial"u8.ToArray());
        var staleTime = DateTime.UtcNow.AddMinutes(-15);
        File.SetLastWriteTimeUtc(stalePackTmp, staleTime);
        File.SetLastWriteTimeUtc(staleLooseTmp, staleTime);

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.Migrated));
        Assert.That(result.CleanedTempFiles, Is.EqualTo(2));
        Assert.That(File.Exists(stalePackTmp), Is.False);
        Assert.That(File.Exists(staleLooseTmp), Is.False);
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk")), Is.EqualTo(packBytes));
    }

    [Test]
    public void TryMigrate_PreservesNonGuidFreshAndLockedTmpFiles()
    {
        var packBytes = "fresh-s9-pack"u8.ToArray();
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), packBytes);

        var userBackup = WriteFile(Path.Combine(this._root, "Data", "s9", "Custom", "foo.tmp-backup"), "user-data"u8.ToArray());
        File.SetLastWriteTimeUtc(userBackup, DateTime.UtcNow.AddHours(-2));

        var freshGuidTmp = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "other.hpk.tmp-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"), "live-write"u8.ToArray());

        var lockedGuidTmp = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "locked.hpk.tmp-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"), "in-use"u8.ToArray());
        File.SetLastWriteTimeUtc(lockedGuidTmp, DateTime.UtcNow.AddMinutes(-20));

        DataLayoutMigrationResult result;
        using (var held = new FileStream(lockedGuidTmp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = DataLayoutMigration.TryMigrate(this._root);
        }

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.Migrated));
        Assert.That(result.CleanedTempFiles, Is.EqualTo(0));
        Assert.That(File.Exists(userBackup), Is.True);
        Assert.That(File.Exists(freshGuidTmp), Is.True);
        Assert.That(File.Exists(lockedGuidTmp), Is.True);
    }

    [Test]
    public void TryMigrate_RefusesConflictWithoutOverwritingOrDeletingLegacySources()
    {
        var oldBytes = "source-version-v1"u8.ToArray();
        var existingBytes = "existing-different-v2"u8.ToArray();
        var okBytes = "non-conflicting-file"u8.ToArray();

        var srcConflict = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), oldBytes);
        var srcOk = WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "ok.bmd"), okBytes);
        var dstConflict = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk"), existingBytes);

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(result.ConflictCount, Is.EqualTo(1));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.True);
        Assert.That(File.ReadAllBytes(srcConflict), Is.EqualTo(oldBytes));
        Assert.That(File.Exists(srcOk), Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "s9", "Custom", "ok.bmd")), Is.EqualTo(okBytes));
        Assert.That(File.ReadAllBytes(dstConflict), Is.EqualTo(existingBytes));
    }

    [Test]
    public void TryMigrate_SkipsWhenPendingJournalOrVerifyMarkerExists()
    {
        var srcFile = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "keep-for-rollback"u8.ToArray());

        var journal = WriteFile(Path.Combine(this._root, "save", "updates", "1.0.8", "journal.jsonl"), "{}\n"u8.ToArray());
        var journalResult = DataLayoutMigration.TryMigrate(this._root);
        Assert.That(journalResult.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedPendingUpdate));
        Assert.That(File.Exists(srcFile), Is.True);
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data", "packs", "s9")), Is.False);

        File.Delete(journal);
        WriteFile(Path.Combine(this._root, "save", "updates", "1.0.8", UpdateApplier.VerifyFileName), "{}"u8.ToArray());
        var verifyResult = DataLayoutMigration.TryMigrate(this._root);
        Assert.That(verifyResult.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedPendingUpdate));
        Assert.That(File.Exists(srcFile), Is.True);
    }

    [Test]
    public void TryMigrate_SkipsRepoCheckoutMarker()
    {
        var srcFile = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "repo-data"u8.ToArray());
        WriteFile(Path.Combine(this._root, "Data_S9.same-as-Data.txt"), "marker\n"u8.ToArray());

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedRepoCheckout));
        Assert.That(File.Exists(srcFile), Is.True);
    }

    [Test]
    public void TryMigrate_SkipsSymlinkOrJunction()
    {
        var externalTarget = Path.Combine(Path.GetTempPath(), $"hnmo-d1-ext-{Guid.NewGuid():N}");
        Directory.CreateDirectory(externalTarget);
        try
        {
            var extFile = WriteFile(Path.Combine(externalTarget, "packs", "world92.hpk"), "outside-root"u8.ToArray());
            var legacyDir = Path.Combine(this._root, "Data_S9");
            if (!TryCreateDirectoryLink(legacyDir, externalTarget))
            {
                Assert.Ignore("Unable to create directory link/junction in this environment.");
            }

            var result = DataLayoutMigration.TryMigrate(this._root);

            Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedLink));
            Assert.That(File.Exists(extFile), Is.True);
            Assert.That(Directory.Exists(Path.Combine(this._root, "Data", "packs", "s9")), Is.False);
        }
        finally
        {
            RemoveDirectoryWithJunctions(externalTarget);
        }
    }

    [Test]
    public async Task OpenSeasonNineFiles_LoadsSingleHostOverlayAndKeepsBaseIsolatedAsync()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var baseStage = Path.Combine(this._root, "stage-base");
        var s9Stage = Path.Combine(this._root, "stage-s9");
        var sharedBytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SHARED_S6_S9_PAYLOAD_", 100)));
        var s6OnlyBytes = "classic-arena-s6-asset"u8.ToArray();
        var s9OnlyBytes = "season9-only-map-asset"u8.ToArray();
        var looseCustomBytes = "migrated-custom-loose-s9"u8.ToArray();

        WriteFile(Path.Combine(baseStage, "World1", "shared.bmd"), sharedBytes);
        WriteFile(Path.Combine(baseStage, "World1", "s6_only.bmd"), s6OnlyBytes);
        WriteFile(Path.Combine(s9Stage, "World1", "shared.bmd"), sharedBytes);
        WriteFile(Path.Combine(s9Stage, "World92", "s9_only.bmd"), s9OnlyBytes);

        var basePacks = Path.Combine(dataDir, "packs");
        var s9Packs = Path.Combine(dataDir, "packs", "s9");
        DataPackArchive.BuildPacks(baseStage, basePacks, allowlistPath: null);
        DataPackArchive.BuildPacks(s9Stage, s9Packs, allowlistPath: null, new HpkPackOptions { BasePacksDirectory = basePacks });
        WriteFile(Path.Combine(dataDir, "s9", "Custom", "extra.bmd"), looseCustomBytes);

        using var baseFiles = new GameFiles(dataDir);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null);

        Assert.That(s9Files, Is.Not.Null);
        Assert.That(baseFiles.ListRelativePaths(), Is.EquivalentTo(new[] { "world1/s6_only.bmd", "world1/shared.bmd" }));
        Assert.That(s9Files!.ListRelativePaths(), Is.EquivalentTo(new[] { "custom/extra.bmd", "world1/shared.bmd", "world92/s9_only.bmd" }));

        var s6Ctx = NewGetContext();
        Assert.That(await baseFiles.TryServeAsync(s6Ctx, "World92/s9_only.bmd").ConfigureAwait(false), Is.False);

        var s6BaseCtx = NewGetContext();
        Assert.That(await baseFiles.TryServeAsync(s6BaseCtx, "World1/s6_only.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(s6BaseCtx), Is.EqualTo(s6OnlyBytes));

        var s9SharedCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(s9SharedCtx, "World1/shared.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(s9SharedCtx), Is.EqualTo(sharedBytes));

        var s9OnlyCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(s9OnlyCtx, "World92/s9_only.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(s9OnlyCtx), Is.EqualTo(s9OnlyBytes));

        var s9LooseCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(s9LooseCtx, "Custom/extra.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(s9LooseCtx), Is.EqualTo(looseCustomBytes));

        // Explicit HNMO:S9DataPath pointing directly at Data/packs/s9 serves pack entries without listing *.hpk files.
        using var explicitPacks = DataLayoutMigration.OpenSeasonNineFiles(dataDir, s9Packs, this._root, baseFiles, logger: null);
        Assert.That(explicitPacks, Is.Not.Null);
        Assert.That(explicitPacks!.ListRelativePaths(), Is.EquivalentTo(new[] { "world1/shared.bmd", "world92/s9_only.bmd" }));
    }

    [Test]
    public void OpenSeasonNineFiles_ReturnsNullWhenOverlayFolderIsEmpty()
    {
        var dataDir = Path.Combine(this._root, "Data");
        Directory.CreateDirectory(Path.Combine(dataDir, "packs", "s9"));
        Directory.CreateDirectory(Path.Combine(dataDir, "s9"));

        using var baseFiles = new GameFiles(dataDir);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null);

        Assert.That(s9Files, Is.Null);
    }

    [Test]
    public async Task OpenSeasonNineFiles_FallsBackToSiblingDataS9WhenNewLayoutAbsentAsync()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var baseBytes = "s6-base-asset"u8.ToArray();
        var s9Bytes = "s9-source-checkout-asset"u8.ToArray();
        WriteFile(Path.Combine(dataDir, "World1", "base.bmd"), baseBytes);
        Directory.CreateDirectory(Path.Combine(dataDir, "packs", "s9"));
        Directory.CreateDirectory(Path.Combine(dataDir, "s9"));
        WriteFile(Path.Combine(this._root, "Data_S9", "World92", "s9_only.bmd"), s9Bytes);
        WriteFile(Path.Combine(this._root, "Data_S9.same-as-Data.txt"), "marker\n"u8.ToArray());

        using var baseFiles = new GameFiles(dataDir);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir + Path.DirectorySeparatorChar, configuredS9Data: null, this._root, baseFiles, logger: null);

        Assert.That(s9Files, Is.Not.Null);
        Assert.That(s9Files!.ListRelativePaths(), Is.EqualTo(new[] { "world92/s9_only.bmd" }));

        var s9Ctx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(s9Ctx, "World92/s9_only.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(s9Ctx), Is.EqualTo(s9Bytes));
        Assert.That(await baseFiles.TryServeAsync(NewGetContext(), "World92/s9_only.bmd").ConfigureAwait(false), Is.False);
    }

    [Test]
    public async Task OpenSeasonNineFiles_PrefersNewLayoutOverLegacyDataS9Async()
    {
        var dataDir = Path.Combine(this._root, "Data");
        var s9Stage = Path.Combine(this._root, "stage-s9");
        var packedBytes = "new-layout-pack-asset"u8.ToArray();
        WriteFile(Path.Combine(dataDir, "World1", "base.bmd"), "base"u8.ToArray());
        WriteFile(Path.Combine(s9Stage, "World92", "shared.bmd"), packedBytes);
        DataPackArchive.BuildPacks(s9Stage, Path.Combine(dataDir, "packs", "s9"), allowlistPath: null);
        WriteFile(Path.Combine(this._root, "Data_S9", "World92", "shared.bmd"), "legacy-stale-asset"u8.ToArray());
        WriteFile(Path.Combine(this._root, "Data_S9", "World92", "legacy_only.bmd"), "legacy-asset"u8.ToArray());

        using var baseFiles = new GameFiles(dataDir);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null);

        Assert.That(s9Files, Is.Not.Null);
        Assert.That(s9Files!.ListRelativePaths(), Is.EquivalentTo(new[] { "world92/legacy_only.bmd", "world92/shared.bmd" }));

        var sharedCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(sharedCtx, "World92/shared.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(sharedCtx), Is.EqualTo(packedBytes));

        var legacyCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(legacyCtx, "World92/legacy_only.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(legacyCtx), Is.EqualTo("legacy-asset"u8.ToArray()));
    }

    [Test]
    public async Task OpenSeasonNineFiles_AfterPartialMigration_LayersMigratedAndUnmigratedS9OverBaseAsync()
    {
        var dataDir = Path.Combine(this._root, "Data");
        WriteFile(Path.Combine(dataDir, "World1", "base_only.bmd"), "s6-base-only"u8.ToArray());
        WriteFile(Path.Combine(dataDir, "World93", "shared_unmigrated.bmd"), "s6-stale-base"u8.ToArray());

        var stage92 = Path.Combine(this._root, "stage-92");
        var stage93 = Path.Combine(this._root, "stage-93");
        WriteFile(Path.Combine(stage92, "World92", "migrated.bmd"), "s9-migrated-pack"u8.ToArray());
        WriteFile(Path.Combine(stage93, "World93", "unmigrated.bmd"), "s9-unmigrated-pack"u8.ToArray());
        WriteFile(Path.Combine(stage93, "World93", "shared_unmigrated.bmd"), "s9-unmigrated-shared"u8.ToArray());
        var legacyPacksDir = Path.Combine(this._root, "Data_S9", "packs");
        DataPackArchive.BuildPacks(stage92, legacyPacksDir, allowlistPath: null);
        var tempOut = Path.Combine(this._root, "stage-93-out");
        DataPackArchive.BuildPacks(stage93, tempOut, allowlistPath: null);
        foreach (var builtPack in Directory.GetFiles(tempOut, "*.hpk"))
        {
            File.Copy(builtPack, Path.Combine(legacyPacksDir, Path.GetFileName(builtPack)), overwrite: true);
        }

        WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "migrated.bmd"), "s9-migrated-loose"u8.ToArray());
        WriteFile(Path.Combine(this._root, "Data_S9", "Z_Unmigrated", "unmigrated.bmd"), "s9-unmigrated-loose"u8.ToArray());

        // Simulate a partial migration state where Custom/migrated.bmd and packs/world92.hpk already moved,
        // while packs/world93.hpk and Z_Unmigrated/unmigrated.bmd remain in Data_S9.
        Directory.CreateDirectory(Path.Combine(dataDir, "packs", "s9"));
        Directory.CreateDirectory(Path.Combine(dataDir, "s9", "Custom"));
        File.Move(Path.Combine(legacyPacksDir, "world92.hpk"), Path.Combine(dataDir, "packs", "s9", "world92.hpk"));
        File.Move(Path.Combine(this._root, "Data_S9", "Custom", "migrated.bmd"), Path.Combine(dataDir, "s9", "Custom", "migrated.bmd"));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.True);
        Assert.That(File.Exists(Path.Combine(dataDir, "packs", "s9", "world92.hpk")), Is.True);
        Assert.That(File.Exists(Path.Combine(dataDir, "s9", "Custom", "migrated.bmd")), Is.True);
        Assert.That(File.Exists(Path.Combine(dataDir, "packs", "s9", "world93.hpk")), Is.False);
        Assert.That(File.Exists(Path.Combine(dataDir, "s9", "Z_Unmigrated", "unmigrated.bmd")), Is.False);

        using var baseFiles = new GameFiles(dataDir);
        using var s9Files = DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null);

        Assert.That(s9Files, Is.Not.Null);
        Assert.That(s9Files!.ListRelativePaths(), Is.EquivalentTo(new[]
        {
            "custom/migrated.bmd",
            "world92/migrated.bmd",
            "world93/shared_unmigrated.bmd",
            "world93/unmigrated.bmd",
            "z_unmigrated/unmigrated.bmd",
        }));

        var migratedPackCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(migratedPackCtx, "World92/migrated.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(migratedPackCtx), Is.EqualTo("s9-migrated-pack"u8.ToArray()));

        var unmigratedPackCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(unmigratedPackCtx, "World93/unmigrated.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(unmigratedPackCtx), Is.EqualTo("s9-unmigrated-pack"u8.ToArray()));

        var migratedLooseCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(migratedLooseCtx, "Custom/migrated.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(migratedLooseCtx), Is.EqualTo("s9-migrated-loose"u8.ToArray()));

        var unmigratedLooseCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(unmigratedLooseCtx, "Z_Unmigrated/unmigrated.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(unmigratedLooseCtx), Is.EqualTo("s9-unmigrated-loose"u8.ToArray()));

        // Shared asset must resolve from un-migrated S9 pack rather than falling through to S6.3 base.
        var sharedCtx = NewGetContext();
        Assert.That(await s9Files.TryServeAsync(sharedCtx, "World93/shared_unmigrated.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(sharedCtx), Is.EqualTo("s9-unmigrated-shared"u8.ToArray()));
    }

    [Test]
    public void OpenSeasonNineFiles_IgnoresEmptyOrLinkedDataS9AndRespectsExplicitConfig()
    {
        var dataDir = Path.Combine(this._root, "Data");
        WriteFile(Path.Combine(dataDir, "World1", "base.bmd"), "base"u8.ToArray());
        using var baseFiles = new GameFiles(dataDir);

        // Packaged/non-checkout host with no S9 layout anywhere.
        Assert.That(DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null), Is.Null);

        // Empty legacy Data_S9 folder must not enable S9.
        Directory.CreateDirectory(Path.Combine(this._root, "Data_S9", "World92"));
        Assert.That(DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null), Is.Null);

        // Explicit missing HNMO:S9DataPath must not fall back to sibling Data_S9.
        WriteFile(Path.Combine(this._root, "Data_S9", "World92", "s9_only.bmd"), "legacy"u8.ToArray());
        Assert.That(DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: "missing-s9", this._root, baseFiles, logger: null), Is.Null);

        // Symlinked/junctioned Data_S9 must not be opened as a fallback.
        Directory.Delete(Path.Combine(this._root, "Data_S9"), recursive: true);
        var externalTarget = Path.Combine(Path.GetTempPath(), $"hnmo-d1-s9link-{Guid.NewGuid():N}");
        Directory.CreateDirectory(externalTarget);
        try
        {
            WriteFile(Path.Combine(externalTarget, "World92", "outside.bmd"), "outside"u8.ToArray());
            if (!TryCreateDirectoryLink(Path.Combine(this._root, "Data_S9"), externalTarget))
            {
                Assert.Ignore("Unable to create directory link/junction in this environment.");
            }

            Assert.That(DataLayoutMigration.OpenSeasonNineFiles(dataDir, configuredS9Data: null, this._root, baseFiles, logger: null), Is.Null);
        }
        finally
        {
            RemoveDirectoryWithJunctions(externalTarget);
        }
    }

    [Test]
    public void TryMigrate_CachesUnchangedConflictsAndSiblingVerifiedFilesToSkipRehash()
    {
        var srcConflict = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "legacy-pack-v1"u8.ToArray());
        var dstConflict = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk"), "shipped-pack-v2"u8.ToArray());
        var samePack = "identical-pack-bytes"u8.ToArray();
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world93.hpk"), samePack);
        WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world93.hpk"), samePack);
        WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "ok.bmd"), "loose-custom"u8.ToArray());
        var cachePath = Path.Combine(this._root, "save", "updates", "data-layout-conflicts.json");

        var hashed = new List<string>();
        (long Length, byte[] Sha256) CountingHash(string path)
        {
            hashed.Add(path);
            var bytes = File.ReadAllBytes(path);
            return (bytes.LongLength, SHA256.HashData(bytes));
        }

        // Run 1: hashes world92 (src+dst) and world93 (src+dst); ok.bmd moves via same-drive rename without hashing.
        var first = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(first.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(first.ConflictCount, Is.EqualTo(1));
        Assert.That(hashed.Count, Is.EqualTo(4));
        Assert.That(File.Exists(cachePath), Is.True);
        Assert.That(File.Exists(Path.Combine(this._root, "Data", "s9", "Custom", "ok.bmd")), Is.True);

        // Run 2: unchanged conflict and unchanged verified siblings skip re-hashing entirely.
        hashed.Clear();
        var second = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(second.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(second.ConflictCount, Is.EqualTo(1));
        Assert.That(hashed.Count, Is.EqualTo(0));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.True);

        // Run 3: changing destination conflicting file re-hashes only that pair (same length, bumped mtime).
        var updatedDstBytes = "shipped-pack-v3"u8.ToArray();
        var updatedTime = DateTime.UtcNow.AddSeconds(5);
        File.WriteAllBytes(dstConflict, updatedDstBytes);
        File.SetLastWriteTimeUtc(dstConflict, updatedTime);
        hashed.Clear();
        var third = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(third.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(hashed.Count, Is.EqualTo(2));

        // Run 4: unchanged again after update skips re-hashing again.
        hashed.Clear();
        var fourth = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(fourth.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(hashed.Count, Is.EqualTo(0));

        // Run 5: resolving conflict triggers fresh deferred verification of skipped files before removing Data_S9 and cache.
        File.WriteAllBytes(srcConflict, updatedDstBytes);
        File.SetLastWriteTimeUtc(srcConflict, updatedTime.AddSeconds(5));
        hashed.Clear();
        var fifth = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(fifth.Status, Is.EqualTo(DataLayoutMigrationStatus.AlreadyMigrated));
        Assert.That(hashed.Count, Is.EqualTo(4));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.False);
        Assert.That(File.Exists(cachePath), Is.False);
    }

    [Test]
    public void TryMigrate_DeferredVerificationCatchesTimestampPreservingEditBeforeDelete()
    {
        var srcConflict = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "legacy-v1"u8.ToArray());
        var dstConflict = WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk"), "shipped-v2"u8.ToArray());
        var srcOk = WriteFile(Path.Combine(this._root, "Data_S9", "Custom", "ok.bmd"), "AAAA-1111"u8.ToArray());
        var dstOk = WriteFile(Path.Combine(this._root, "Data", "s9", "Custom", "ok.bmd"), "AAAA-1111"u8.ToArray());
        var pinnedTime = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(srcOk, pinnedTime);
        File.SetLastWriteTimeUtc(dstOk, pinnedTime);

        var first = DataLayoutMigration.TryMigrate(this._root);
        Assert.That(first.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));

        // Edit srcOk with identical length and exact same mtime, while resolving world92.hpk.
        File.WriteAllBytes(srcOk, "BBBB-2222"u8.ToArray());
        File.SetLastWriteTimeUtc(srcOk, pinnedTime);
        File.WriteAllBytes(srcConflict, "shipped-v2"u8.ToArray());
        File.SetLastWriteTimeUtc(srcConflict, File.GetLastWriteTimeUtc(dstConflict).AddSeconds(5));

        var second = DataLayoutMigration.TryMigrate(this._root);
        Assert.That(second.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(second.ConflictCount, Is.EqualTo(1));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.True);
        Assert.That(File.ReadAllBytes(srcOk), Is.EqualTo("BBBB-2222"u8.ToArray()));
        Assert.That(File.ReadAllBytes(dstOk), Is.EqualTo("AAAA-1111"u8.ToArray()));
    }

    [Test]
    public void TryMigrate_IgnoresCorruptConflictCacheAndRehashesCleanly()
    {
        WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "v1"u8.ToArray());
        WriteFile(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk"), "v2"u8.ToArray());
        WriteFile(Path.Combine(this._root, "save", "updates", "data-layout-conflicts.json"), "{not valid json"u8.ToArray());

        var hashCalls = 0;
        (long Length, byte[] Sha256) CountingHash(string path)
        {
            hashCalls++;
            var bytes = File.ReadAllBytes(path);
            return (bytes.LongLength, SHA256.HashData(bytes));
        }

        var first = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(first.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(hashCalls, Is.EqualTo(2));

        hashCalls = 0;
        var second = DataLayoutMigration.TryMigrateCore(this._root, logger: null, lockWait: TimeSpan.FromSeconds(5), CountingHash);
        Assert.That(second.Status, Is.EqualTo(DataLayoutMigrationStatus.PartialConflict));
        Assert.That(hashCalls, Is.EqualTo(0));
    }

    [Test]
    public void TryMigrate_DeletesReadOnlyLegacyEntriesAfterVerification()
    {
        var packPath = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "readonly-s9-pack"u8.ToArray());
        var looseDir = Path.Combine(this._root, "Data_S9", "Custom");
        var loosePath = WriteFile(Path.Combine(looseDir, "extra.bmd"), "readonly-loose"u8.ToArray());
        File.SetAttributes(packPath, File.GetAttributes(packPath) | FileAttributes.ReadOnly);
        File.SetAttributes(loosePath, File.GetAttributes(loosePath) | FileAttributes.ReadOnly);
        var looseDirInfo = new DirectoryInfo(looseDir);
        looseDirInfo.Attributes |= FileAttributes.ReadOnly;

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.Migrated));
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data_S9")), Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "packs", "s9", "world92.hpk")), Is.EqualTo("readonly-s9-pack"u8.ToArray()));
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "Data", "s9", "Custom", "extra.bmd")), Is.EqualTo("readonly-loose"u8.ToArray()));
    }

    [Test]
    public void TryMigrate_AndGoesThroughLink_RejectDanglingLinksBeforeCreateDirectory()
    {
        var missingTarget = Path.Combine(this._root, "does-not-exist-target");
        var dataDir = Path.Combine(this._root, "Data");
        if (!TryCreateDirectoryLink(dataDir, missingTarget))
        {
            Assert.Ignore("Unable to create dangling directory link/junction in this environment.");
        }

        try
        {
            var dest = Path.Combine(dataDir, "packs", "s9", "world92.hpk");
            Assert.That(UpdatePaths.GoesThroughLink(this._root, dest), Is.True);

            WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "keep-me"u8.ToArray());
            var result = DataLayoutMigration.TryMigrate(this._root);

            Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedLink));
            Assert.That(File.Exists(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk")), Is.True);
            Assert.That(Directory.Exists(missingTarget), Is.False);
        }
        finally
        {
            var info = new DirectoryInfo(dataDir);
            if (info.LinkTarget is not null || (info.Attributes != (FileAttributes)(-1) && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                if (OperatingSystem.IsWindows())
                {
                    Directory.Delete(dataDir, recursive: false);
                }
                else
                {
                    File.Delete(dataDir);
                }
            }
        }
    }

    [Test]
    public void TryMigrate_SkipsWhenStartLockIsHeld()
    {
        var srcFile = WriteFile(Path.Combine(this._root, "Data_S9", "packs", "world92.hpk"), "locked-migration"u8.ToArray());
        using var held = UpdateApplier.HoldStartLock(this._root, TimeSpan.Zero);
        Assert.That(held, Is.Not.Null);

        var result = DataLayoutMigration.TryMigrate(this._root, logger: null, lockWait: TimeSpan.Zero);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.SkippedPendingUpdate));
        Assert.That(File.Exists(srcFile), Is.True);
        Assert.That(Directory.Exists(Path.Combine(this._root, "Data", "packs", "s9")), Is.False);
    }

    [Test]
    public async Task LooseGameFiles_RefusesTopLevelPacksAndS9MatchingListRelativePathsAsync()
    {
        var dataDir = Path.Combine(this._root, "Data");
        WriteFile(Path.Combine(dataDir, "World1", "ok.bmd"), "world1-ok"u8.ToArray());
        WriteFile(Path.Combine(dataDir, "s9", "Custom", "secret.bmd"), "s9-secret"u8.ToArray());
        WriteFile(Path.Combine(dataDir, "packs", "s9", "note.txt"), "pack-secret"u8.ToArray());

        using var baseFiles = new GameFiles(dataDir);
        Assert.That(baseFiles.UsingPacks, Is.False);
        Assert.That(baseFiles.ListRelativePaths(), Is.EqualTo(new[] { "world1/ok.bmd" }));

        var okCtx = NewGetContext();
        Assert.That(await baseFiles.TryServeAsync(okCtx, "World1/ok.bmd").ConfigureAwait(false), Is.True);
        Assert.That(ReadBody(okCtx), Is.EqualTo("world1-ok"u8.ToArray()));

        Assert.That(await baseFiles.TryServeAsync(NewGetContext(), "s9/Custom/secret.bmd").ConfigureAwait(false), Is.False);
        Assert.That(await baseFiles.TryServeAsync(NewGetContext(), "S9/Custom/secret.bmd").ConfigureAwait(false), Is.False);
        Assert.That(await baseFiles.TryServeAsync(NewGetContext(), "packs/s9/note.txt").ConfigureAwait(false), Is.False);
        Assert.That(baseFiles.TryGetSize("s9/Custom/secret.bmd", out _), Is.False);
        Assert.That(baseFiles.TryGetSize("packs/s9/note.txt", out _), Is.False);
    }

    private static DefaultHttpContext NewGetContext()
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = HttpMethods.Get;
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    private static byte[] ReadBody(DefaultHttpContext ctx)
    {
        ctx.Response.Body.Position = 0;
        using var ms = new MemoryStream();
        ctx.Response.Body.CopyTo(ms);
        return ms.ToArray();
    }

    private static string WriteFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A link to a folder; on Windows without the right to make one, a junction, which needs none.</summary>
    internal static bool TryCreateDirectoryLink(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }
        }

        using var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        proc?.WaitForExit(5000);
        return proc is { ExitCode: 0 } && Directory.Exists(linkPath);
    }

    [Test]
    public void TryMigrate_CleansStaleTempFilesEvenWhenLegacyDirectoryIsGone()
    {
        var stalePackTmp = WriteFile(
            Path.Combine(this._root, "Data", "packs", "s9", $"world92.hpk.tmp-{Guid.NewGuid():N}"),
            "stale-pack-temp"u8.ToArray());
        var staleLooseTmp = WriteFile(
            Path.Combine(this._root, "Data", "s9", "Custom", $"ok.bmd.tmp-{Guid.NewGuid():N}"),
            "stale-loose-temp"u8.ToArray());
        var staleTime = DateTime.UtcNow.AddMinutes(-20);
        File.SetLastWriteTimeUtc(stalePackTmp, staleTime);
        File.SetLastWriteTimeUtc(staleLooseTmp, staleTime);

        var result = DataLayoutMigration.TryMigrate(this._root);

        Assert.That(result.Status, Is.EqualTo(DataLayoutMigrationStatus.NotNeeded));
        Assert.That(result.CleanedTempFiles, Is.EqualTo(2));
        Assert.That(File.Exists(stalePackTmp), Is.False);
        Assert.That(File.Exists(staleLooseTmp), Is.False);
    }

    private static void RemoveDirectoryWithJunctions(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        var legacyDir = Path.Combine(path, "Data_S9");
        if (Directory.Exists(legacyDir))
        {
            var info = new DirectoryInfo(legacyDir);
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(legacyDir, recursive: false);
            }
        }

        Directory.Delete(path, recursive: true);
    }
}
