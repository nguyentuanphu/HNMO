using System.Diagnostics;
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
        Assert.That(File.ReadAllBytes(srcOk), Is.EqualTo(okBytes));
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
                Directory.Delete(dataDir, recursive: false);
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

    private static bool TryCreateDirectoryLink(string linkPath, string targetPath)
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
